using System.Globalization;
using System.Text;
using SsayCare.Core;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Findings;
using SsayCare.Core.Primitives;
using SsayCare.Core.Safety;
using SsayCare.Ipc.Client;
using SsayCare.Ipc.Protocol;
using SsayCare.Localization;

namespace SsayCare.Cli;

/// <summary>
/// <c>scc</c>: Engine'in komut satırı istemcisi. UI ile aynı IPC sözleşmesini kullanır; kendi başına hiçbir şeyi değiştirmez.
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var parsed = CliArguments.Parse(args);
        if (parsed is null)
        {
            Console.WriteLine(Loc.Get("cli.usage"));
            return ExitCodes.Usage;
        }

        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };

        EngineClient client;
        try
        {
#if DEBUG
            const bool allowDevelopmentEngine = true;
#else
            const bool allowDevelopmentEngine = false;
#endif
            (client, _) = await EngineClient.ConnectAsync(AppInfo.EnginePipeName, EngineServerTrust.Create(allowDevelopmentEngine), TimeSpan.FromSeconds(5), cancel.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(Loc.Get("error.engine.unavailable"));
            return ExitCodes.EngineUnavailable;
        }
        catch (EngineCommandException ex)
        {
            Console.Error.WriteLine(Loc.Get("error." + ex.Code));
            return ExitCodes.EngineUnavailable;
        }

        await using (client.ConfigureAwait(false))
        {
            try
            {
                return await new Commands(client, Console.Out, cancel.Token).RunAsync(parsed).ConfigureAwait(false);
            }
            catch (EngineCommandException ex)
            {
                Console.Error.WriteLine(Loc.Get("error." + ex.Code));
                return ExitCodes.CommandFailed;
            }
            catch (OperationCanceledException)
            {
                Console.Error.WriteLine(Loc.Get("cli.aborted"));
                return ExitCodes.CommandFailed;
            }
        }
    }
}

internal static class ExitCodes
{
    public const int Success = 0;
    public const int Usage = 1;
    public const int EngineUnavailable = 2;
    public const int CommandFailed = 3;
    public const int CompletedWithErrors = 4;
}

internal sealed record CliArguments(string Command, IReadOnlyList<string> Operands, bool DryRun, bool Yes, IReadOnlyList<string> Include, bool Json = false, string? Hint = null)
{
    private static readonly HashSet<string> Known = ["status", "list", "scan", "clean", "history", "rollback", "reports", "report", "drift"];

    public static CliArguments? Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0 || !Known.Contains(args[0]))
        {
            return null;
        }

        var operands = new List<string>();
        var include = new List<string>();
        bool dryRun = false, yes = false, json = false;
        string? hint = null;
        for (var i = 1; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--yes":
                    yes = true;
                    break;
                case "--json":
                    json = true;
                    break;
                case "--include" when i + 1 < args.Count:
                    include.Add(args[++i]);
                    break;
                case "--hint" when i + 1 < args.Count && hint is null:
                    hint = args[++i];
                    break;
                case var flag when flag.StartsWith("--", StringComparison.Ordinal):
                    return null;
                default:
                    operands.Add(args[i]);
                    break;
            }
        }

        var valid = args[0] switch
        {
            "clean" => operands.Count > 0,
            "rollback" or "report" => operands.Count == 1,
            _ => true,
        };
        return valid ? new CliArguments(args[0], operands, dryRun, yes, include, json, hint) : null;
    }
}

internal sealed class Commands(EngineClient client, TextWriter output, CancellationToken ct)
{
    public async Task<int> RunAsync(CliArguments args) => args.Command switch
    {
        "status" => await StatusAsync().ConfigureAwait(false),
        "list" => await ListAsync().ConfigureAwait(false),
        "scan" => await ScanAsync(args).ConfigureAwait(false),
        "clean" => await CleanAsync(args).ConfigureAwait(false),
        "history" => await HistoryAsync().ConfigureAwait(false),
        "rollback" => await RollbackAsync(args.Operands[0]).ConfigureAwait(false),
        "reports" => await ReportsAsync().ConfigureAwait(false),
        "report" => await ReportAsync(args.Operands[0], args.Json).ConfigureAwait(false),
        "drift" => await DriftAsync().ConfigureAwait(false),
        _ => ExitCodes.Usage,
    };

    /// <summary>Yalnızca bildirir; geri çevrilen ayar yeniden uygulanmaz (yeniden uygulamak için: <c>scc clean</c>).</summary>
    private async Task<int> DriftAsync()
    {
        var drift = await client.SendAsync<SettingsDriftResult>(new GetSettingsDriftCommand(), null, ct).ConfigureAwait(false);
        if (drift.Items.Count == 0)
        {
            output.WriteLine(Loc.Format("drift.none", drift.CheckedValues));
            return ExitCodes.Success;
        }

        foreach (var item in drift.Items)
        {
            output.WriteLine(Loc.Format("drift.item", item.Target, item.Expected, item.Current ?? Loc.Get("drift.missing"), item.Action, item.AppliedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));
        }

        return ExitCodes.Success;
    }

    private async Task<int> ReportsAsync()
    {
        var catalog = await client.SendAsync<ReportCatalogResult>(new ListReportsCommand(), null, ct).ConfigureAwait(false);
        foreach (var report in catalog.Reports)
        {
            output.WriteLine($"{report.Id,-36} {Loc.Text(report.Title)}  [{Loc.Get("scope." + report.Scope)}]");
        }

        return ExitCodes.Success;
    }

    /// <summary>Salt okuma rapor; <c>--json</c> makine tarafından okunur çıktı verir (betikler için).</summary>
    private async Task<int> ReportAsync(string id, bool json)
    {
        if (!ActionId.IsValid(id))
        {
            output.WriteLine(Loc.Format("cli.unknown-report", id));
            return ExitCodes.Usage;
        }

        var report = (await client.SendAsync<ReportResult>(new GetReportCommand(new ActionId(id)), null, ct).ConfigureAwait(false)).Report;
        if (json)
        {
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(report, IpcJsonContext.Default.Report));
            return ExitCodes.Success;
        }

        output.WriteLine($"{report.Id} · {report.GeneratedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)} · {Loc.Get("report-status." + report.Status)}");
        foreach (var section in report.Sections)
        {
            output.WriteLine();
            output.WriteLine($"## {Loc.Text(section.Title)} [{Loc.Get("report-status." + section.Status)}]");
            foreach (var item in section.Items)
            {
                var detail = item.Detail is null ? string.Empty : " — " + Loc.Text(item.Detail);
                output.WriteLine($"  [{Loc.Get("report-status." + item.Status)}] {Loc.Text(item.Title)}{detail}");
                if (item.Remedy is not null)
                {
                    output.WriteLine($"      → {Loc.Text(item.Remedy)}{(item.RemedyUri is null ? string.Empty : $" ({item.RemedyUri})")}");
                }
            }
        }

        return ExitCodes.Success;
    }

    private async Task<int> StatusAsync()
    {
        var engine = await client.SendAsync<EngineStatusResult>(new GetEngineStatusCommand(), null, ct).ConfigureAwait(false);
        var restore = await client.SendAsync<RestorePointStatusResult>(new GetRestorePointStatusCommand(), null, ct).ConfigureAwait(false);
        output.WriteLine($"{Loc.Get("dashboard.engine")}: {Loc.Format("dashboard.engine.connected", engine.EngineVersion)}");
        output.WriteLine($"{Loc.Get("dashboard.restore")}: {(restore.Status.ProtectionEnabled
            ? Loc.Format("dashboard.restore.on", LatestText(restore.Status))
            : Loc.Get("dashboard.restore.off"))}");
        if (engine.InterruptedChangesets > 0)
        {
            output.WriteLine(Loc.Format("dashboard.interrupted", engine.InterruptedChangesets));
        }

        return ExitCodes.Success;
    }

    private static string LatestText(RestorePointStatus status) => status switch
    {
        { LatestKnown: false } => Loc.Get("dashboard.restore.unknown"),
        { Latest: { } latest } => latest.CreatedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
        _ => Loc.Get("dashboard.restore.none"),
    };

    private async Task<int> ListAsync()
    {
        var catalog = await client.SendAsync<CatalogResult>(new GetCatalogCommand(), null, ct).ConfigureAwait(false);
        foreach (var action in catalog.Actions)
        {
            output.WriteLine($"{action.Id,-36} {Loc.Text(action.Title)}  [{Loc.Get("risk." + action.Risk)} · {Loc.Get("scope." + action.Scope)} · {Loc.Get("reversibility." + action.Reversibility)}]");
        }

        return ExitCodes.Success;
    }

    private async Task<int> ScanAsync(CliArguments args)
    {
        foreach (var id in await ResolveActionsAsync(args.Operands).ConfigureAwait(false))
        {
            var analysis = await AnalyzeAsync(id, args.Hint).ConfigureAwait(false);
            PrintAnalysis(analysis);
        }

        return ExitCodes.Success;
    }

    private async Task<int> CleanAsync(CliArguments args)
    {
        var exit = ExitCodes.Success;
        foreach (var id in await ResolveActionsAsync(args.Operands).ConfigureAwait(false))
        {
            var analysis = await AnalyzeAsync(id, args.Hint).ConfigureAwait(false);
            PrintAnalysis(analysis);
            var selection = analysis.Findings
                .Where(f => f.SelectedByDefault || args.Include.Contains(f.Id.Value, StringComparer.Ordinal))
                .Select(static f => f.Id)
                .ToList();
            if (selection.Count == 0)
            {
                output.WriteLine(Loc.Format("cli.no-selection", id));
                continue;
            }

            var preview = (await client.SendAsync<PreviewCommandResult>(new PreviewCommand(analysis.Id, selection), null, ct).ConfigureAwait(false)).Preview;
            output.WriteLine(Loc.Format("cleaning.preview.title", preview.TotalItems));
            if (args.DryRun)
            {
                foreach (var item in preview.Items)
                {
                    output.WriteLine($"  {item.Operation,-15} {item.Target}");
                }

                if (preview.IsTruncated)
                {
                    output.WriteLine(Loc.Format("cleaning.preview.truncated", preview.Items.Count, preview.TotalItems));
                }

                output.WriteLine(Loc.Get("cli.dry-run"));
                continue;
            }

            if (!args.Yes && !Confirm())
            {
                output.WriteLine(Loc.Get("cli.aborted"));
                return ExitCodes.CommandFailed;
            }

            var applied = await ApplyAsync(analysis.Id, selection).ConfigureAwait(false);
            foreach (var item in applied.Result.Items)
            {
                output.WriteLine($"  {item.Finding}: {(item.Message is null ? item.Status.ToString() : Loc.Text(item.Message))}");
            }

            output.WriteLine(Loc.Format("cli.changeset", applied.Result.Changeset, Loc.Format("cli.freed", Loc.Bytes(applied.Result.TotalBytesFreed))));
            if (applied.Result.Items.Any(static i => i.Status == ItemStatus.Failed))
            {
                exit = ExitCodes.CompletedWithErrors;
            }
        }

        return exit;
    }

    private async Task<ApplyCommandResult> ApplyAsync(AnalysisId analysis, IReadOnlyList<FindingId> selection)
    {
        // Dosya temizliği "Irreversible + Safe" olduğundan ek onay bayrağı gerekmez; CLI kullanıcıya zaten sordu.
        try
        {
            return await client.SendAsync<ApplyCommandResult>(new ApplyCommand(analysis, selection, new ApplyOptions(AcknowledgeIrreversible: true)), Progress(), ct).ConfigureAwait(false);
        }
        catch (EngineCommandException ex) when (ex.Code == "restore-point.skipped")
        {
            output.WriteLine(Loc.Get("error.restore-point.skipped"));
            throw;
        }
    }

    private async Task<int> HistoryAsync()
    {
        var list = await client.SendAsync<ChangesetListResult>(new ListChangesetsCommand(25), null, ct).ConfigureAwait(false);
        if (list.Changesets.Count == 0)
        {
            output.WriteLine(Loc.Get("history.empty"));
        }

        foreach (var cs in list.Changesets)
        {
            var outcome = cs.Outcome is { } o ? Loc.Get("outcome." + o) : Loc.Get("outcome.Running");
            output.WriteLine($"{cs.Id}  {cs.StartedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),-18} {cs.Action,-36} {outcome}  {Loc.Format("history.entries", cs.EntryCount)}");
        }

        return ExitCodes.Success;
    }

    private async Task<int> RollbackAsync(string changeset)
    {
        if (!Guid.TryParse(changeset, out var id))
        {
            output.WriteLine(Loc.Get("cli.usage"));
            return ExitCodes.Usage;
        }

        var result = (await client.SendAsync<RollbackCommandResult>(new RollbackCommand(new ChangesetId(id)), Progress(), ct).ConfigureAwait(false)).Result;
        output.WriteLine(Loc.Format("history.rolled-back", result.RolledBack, result.Failed, result.NotReversible));
        return result.Failed > 0 ? ExitCodes.CompletedWithErrors : ExitCodes.Success;
    }

    private async Task<AnalysisResult> AnalyzeAsync(string id, string? hint = null) =>
        (await client.SendAsync<AnalyzeResult>(new AnalyzeCommand(new ActionId(id), new AnalyzeOptions(Hint: hint)), null, ct).ConfigureAwait(false)).Analysis;

    private async Task<IReadOnlyList<string>> ResolveActionsAsync(IReadOnlyList<string> requested)
    {
        if (requested.Count > 0)
        {
            return requested;
        }

        var catalog = await client.SendAsync<CatalogResult>(new GetCatalogCommand(), null, ct).ConfigureAwait(false);
        return catalog.Actions.Select(static a => a.Id.Value).ToList();
    }

    private void PrintAnalysis(AnalysisResult analysis)
    {
        output.WriteLine($"== {analysis.Action}");
        if (analysis.Findings.Count == 0)
        {
            output.WriteLine("  " + Loc.Get("cleaning.nothing-found"));
        }

        foreach (var finding in analysis.Findings)
        {
            var gain = finding.Gain is BytesGain bytes
                ? $"{Loc.Bytes(bytes.Bytes)}{(bytes.Certainty == Certainty.Estimated ? "*" : string.Empty)}"
                : string.Empty;
            output.WriteLine($"  [{(finding.SelectedByDefault ? 'x' : ' ')}] {finding.Id,-34} {Loc.Text(finding.Title),-40} {gain,12}  {Loc.Get("risk." + finding.Risk)}");
        }

        foreach (var warning in analysis.Warnings)
        {
            output.WriteLine("  ! " + Loc.Text(warning.Message));
        }
    }

    private static bool Confirm()
    {
        Console.Write(Loc.Get("cli.confirm") + " ");
        var answer = Console.ReadLine()?.Trim().ToLowerInvariant();
        return answer is "y" or "yes" or "e" or "evet";
    }

    private static Progress<ActionProgress> Progress() =>
        new(p =>
        {
            if (p.Total > 0)
            {
                Console.Error.Write($"\r{p.Completed * 100 / p.Total,3}%");
            }
        });
}
