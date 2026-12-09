using System.Globalization;
using System.Text;
using SsayCare.Client;
using SsayCare.Client.Automation;
using SsayCare.Client.Reports;
using SsayCare.Client.Tools;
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
internal static partial class Program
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
        HelloResult hello;
        try
        {
#if DEBUG
            const bool allowDevelopmentEngine = true;
#else
            const bool allowDevelopmentEngine = false;
#endif
            (client, hello) = await EngineClient.ConnectAsync(AppInfo.EnginePipeName, EngineServerTrust.Create(allowDevelopmentEngine), TimeSpan.FromSeconds(5), cancel.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return Fail(parsed, Loc.Get("error.engine.unavailable"), ExitCodes.EngineUnavailable);
        }
        catch (EngineCommandException ex)
        {
            return Fail(parsed, Loc.Get("error." + ex.Code), ExitCodes.EngineUnavailable);
        }

        await using (client.ConfigureAwait(false))
        {
            try
            {
                return await new Commands(client, hello, Console.Out, cancel.Token).RunAsync(parsed).ConfigureAwait(false);
            }
            catch (EngineCommandException ex)
            {
                return Fail(parsed, Loc.Get("error." + ex.Code), ExitCodes.CommandFailed);
            }
            catch (OperationCanceledException)
            {
                Console.Error.WriteLine(Loc.Get("cli.aborted"));
                return ExitCodes.CommandFailed;
            }
        }
    }
}

internal static partial class Program
{
    /// <summary>Zamanlanmış çalıştırmada ekranda kimse yoktur: hata kayıt dosyasına da yazılır.</summary>
    private static int Fail(CliArguments args, string message, int exitCode)
    {
        Console.Error.WriteLine(message);
        if (args.Scheduled)
        {
            new ScheduledRunLog(ScheduledRunLog.DefaultPath).Append(DateTimeOffset.Now, $"exit {exitCode}: {message}");
        }

        return exitCode;
    }
}

/// <summary>Belgelenmiş çıkış kodları (docs/CLI.md).</summary>
internal static class ExitCodes
{
    public const int Success = 0;
    public const int Usage = 1;
    public const int EngineUnavailable = 2;
    public const int CommandFailed = 3;
    public const int CompletedWithErrors = 4;
}

/// <param name="Format">text | json | html; <c>--json</c>, <c>--format json</c> ile aynıdır.</param>
internal sealed record CliArguments(
    string Command,
    IReadOnlyList<string> Operands,
    bool DryRun,
    bool Yes,
    IReadOnlyList<string> Include,
    bool Json = false,
    string? Hint = null,
    string? Profile = null,
    string Format = "text",
    string? Output = null,
    bool Scheduled = false,
    bool Shutdown = false)
{
    private static readonly HashSet<string> Known = ["status", "list", "scan", "clean", "quick-clean", "health", "history", "rollback", "reports", "report", "drift"];

    public static CliArguments? Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0 || !Known.Contains(args[0]))
        {
            return null;
        }

        var operands = new List<string>();
        var include = new List<string>();
        bool dryRun = false, yes = false, json = false, scheduled = false, shutdown = false;
        string? hint = null, profile = null, format = null, output = null;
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
                case "--scheduled":
                    scheduled = true;
                    break;
                case "--shutdown":
                    shutdown = true;
                    break;
                case "--include" when i + 1 < args.Count:
                    include.Add(args[++i]);
                    break;
                case "--hint" when i + 1 < args.Count && hint is null:
                    hint = args[++i];
                    break;
                case "--profile" when i + 1 < args.Count && profile is null:
                    profile = args[++i];
                    break;
                case "--format" when i + 1 < args.Count && format is null:
                    format = args[++i];
                    break;
                case "--output" when i + 1 < args.Count && output is null:
                    output = args[++i];
                    break;
                case var flag when flag.StartsWith("--", StringComparison.Ordinal):
                    return null;
                default:
                    operands.Add(args[i]);
                    break;
            }
        }

        if (json && format is not null and not "json")
        {
            return null;
        }

        format ??= json ? "json" : "text";
        var valid = args[0] switch
        {
            "clean" => (operands.Count > 0) != (profile is not null),
            "rollback" => operands.Count == 1,
            "report" => operands.Count == 1 && format is "text" or "json" or "html",
            "health" => operands.Count == 0 && format is "text" or "json" or "html",
            "quick-clean" => operands.Count == 0,
            _ => true,
        };
        valid &= profile is null || args[0] == "clean";
        valid &= !scheduled || args[0] == "quick-clean";
        valid &= !shutdown || scheduled;
        valid &= output is null || args[0] is "report" or "health";
        valid &= format == "text" || args[0] is "report" or "health";
        return valid ? new CliArguments(args[0], operands, dryRun, yes, include, format == "json", hint, profile, format, output, scheduled, shutdown) : null;
    }
}

internal sealed class Commands(EngineClient client, HelloResult hello, TextWriter output, CancellationToken ct)
{
    public async Task<int> RunAsync(CliArguments args) => args.Command switch
    {
        "status" => await StatusAsync().ConfigureAwait(false),
        "list" => await ListAsync().ConfigureAwait(false),
        "scan" => await ScanAsync(args).ConfigureAwait(false),
        "clean" when args.Profile is not null => await CleanProfileAsync(args).ConfigureAwait(false),
        "clean" => await CleanAsync(args).ConfigureAwait(false),
        "quick-clean" => await QuickCleanAsync(args).ConfigureAwait(false),
        "health" => await HealthAsync(args).ConfigureAwait(false),
        "history" => await HistoryAsync().ConfigureAwait(false),
        "rollback" => await RollbackAsync(args.Operands[0]).ConfigureAwait(false),
        "reports" => await ReportsAsync().ConfigureAwait(false),
        "report" => await ReportAsync(args).ConfigureAwait(false),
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

    /// <summary>Salt okuma rapor; <c>--format json</c> betikler için, <c>html</c> paylaşılabilir tek dosya içindir.</summary>
    private async Task<int> ReportAsync(CliArguments args)
    {
        var id = args.Operands[0];
        if (!ActionId.IsValid(id))
        {
            output.WriteLine(Loc.Format("cli.unknown-report", id));
            return ExitCodes.Usage;
        }

        var report = (await client.SendAsync<ReportResult>(new GetReportCommand(new ActionId(id)), null, ct).ConfigureAwait(false)).Report;
        switch (args.Format)
        {
            case "json":
                return Write(System.Text.Json.JsonSerializer.Serialize(report, IpcJsonContext.Default.Report), args.Output);
            case "html":
                return Write(HtmlReport.Render(report), args.Output);
        }

        if (args.Output is not null)
        {
            using var writer = new StringWriter(CultureInfo.CurrentCulture);
            new Commands(client, hello, writer, ct).PrintReport(report);
            return Write(writer.ToString(), args.Output);
        }

        PrintReport(report);
        return ExitCodes.Success;
    }

    private void PrintReport(Core.Reports.Report report)
    {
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
    }

    /// <summary>Hızlı Temizlik: Engine yalnızca Safe, kullanıcı kapsamlı eylemlerin varsayılan bulgularını uygular.</summary>
    private async Task<int> QuickCleanAsync(CliArguments args)
    {
        var result = await client.SendAsync<QuickCleanResult>(new QuickCleanCommand(), args.Scheduled ? null : Progress(), ct).ConfigureAwait(false);
        var failed = result.Items.Sum(static i => i.FailedItems);
        foreach (var item in result.Items)
        {
            output.WriteLine($"  {item.Action,-36} {Loc.Bytes(item.BytesFreed),12}{(item.FailedItems > 0 ? $"  ({item.FailedItems} !)" : string.Empty)}");
        }

        output.WriteLine(Loc.Format("cli.freed", Loc.Bytes(result.BytesFreed)));
        var exit = failed > 0 ? ExitCodes.CompletedWithErrors : ExitCodes.Success;
        if (args.Scheduled)
        {
            new ScheduledRunLog(ScheduledRunLog.DefaultPath).Append(DateTimeOffset.Now, $"exit {exit}: quick-clean freed {result.BytesFreed} bytes, {failed} failed items");
        }

        if (args.Shutdown)
        {
            // Windows uyarı gösterir; kullanıcı Simurg'dan ya da "shutdown /a" ile iptal edebilir.
            await PowerTimer.ForThisPc()
                .StartAsync(PowerTimerAction.ShutDown, PowerTimer.AfterCleaningMinutes, Loc.Format("tools.power.after-cleaning", PowerTimer.AfterCleaningMinutes), ct)
                .ConfigureAwait(false);
        }

        return exit;
    }

    /// <summary>Profil: yalnızca varsayılan Safe/Low bulgular; gerisi "gözden geçir" olarak listelenir (ADR-0021 §5).</summary>
    private async Task<int> CleanProfileAsync(CliArguments args)
    {
        var profile = new ProfileStore(ProfileStore.DefaultPath).Find(args.Profile!);
        if (profile is null)
        {
            output.WriteLine(Loc.Format("cli.unknown-profile", args.Profile!));
            return ExitCodes.Usage;
        }

        var name = profile.Name ?? Loc.Get(profile.NameKey);
        if (args.DryRun)
        {
            var catalog = (await client.SendAsync<CatalogResult>(new GetCatalogCommand(), null, ct).ConfigureAwait(false)).Actions.ToDictionary(static d => d.Id);
            foreach (var id in profile.Actions)
            {
                var plan = !catalog.TryGetValue(id, out var d) ? ProfileItemOutcome.Unsupported
                    : d.Scope == ActionScope.Machine && !hello.IsAdministrator ? ProfileItemOutcome.NeedsAdministrator
                    : ProfileRunner.CanApplyUnattended(d) ? ProfileItemOutcome.Applied
                    : ProfileItemOutcome.NeedsReview;
                output.WriteLine($"  {id,-36} {Loc.Get("cli.profile-plan." + plan)}");
            }

            output.WriteLine(Loc.Get("cli.dry-run"));
            return ExitCodes.Success;
        }

        if (!args.Yes && !Confirm(Loc.Format("cli.profile-confirm", name, profile.Actions.Count)))
        {
            output.WriteLine(Loc.Get("cli.aborted"));
            return ExitCodes.CommandFailed;
        }

        var result = await new ProfileRunner(new CliGateway(client, hello)).RunAsync(profile, Progress(), ct).ConfigureAwait(false);
        foreach (var item in result.Items)
        {
            output.WriteLine("  " + Loc.Format("automation.outcome." + item.Outcome, item.Action.Value, Loc.Bytes(item.BytesFreed), item.Findings ?? 0, item.ErrorCode ?? string.Empty));
        }

        output.WriteLine(Loc.Format("automation.run-done", name, Loc.Bytes(result.BytesFreed)));
        return result.HasFailures ? ExitCodes.CompletedWithErrors : ExitCodes.Success;
    }

    /// <summary>PC Kontrolü: yalnızca okur ve analiz eder; hiçbir şey uygulanmaz.</summary>
    private async Task<int> HealthAsync(CliArguments args)
    {
        var result = await client.SendAsync<HealthResult>(new GetHealthCommand(), null, ct).ConfigureAwait(false);
        switch (args.Format)
        {
            case "json":
                return Write(System.Text.Json.JsonSerializer.Serialize<IpcResult>(result, IpcJsonContext.Default.IpcResult), args.Output);
            case "html":
                return Write(HtmlReport.Render(result.Score), args.Output);
        }

        using var text = new StringWriter(CultureInfo.CurrentCulture);
        text.WriteLine($"{Loc.Get("dashboard.health")}: {result.Score.Value}/100");
        foreach (var d in result.Score.Deductions)
        {
            text.WriteLine("  " + Loc.Format("dashboard.health.deduction", d.Points, Loc.Text(d.Title), d.Source));
        }

        foreach (var u in result.Score.Unknown)
        {
            text.WriteLine("  " + Loc.Format("dashboard.health.unknown", Loc.Text(u)));
        }

        return Write(text.ToString().TrimEnd(), args.Output);
    }

    private int Write(string content, string? path)
    {
        if (path is null)
        {
            output.WriteLine(content);
            return ExitCodes.Success;
        }

        var full = Path.GetFullPath(path);
        File.WriteAllText(full, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        output.WriteLine(Loc.Format("cli.written", full));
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

            if (!args.Yes && !Confirm(Loc.Get("cli.confirm")))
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

    private static bool Confirm(string question)
    {
        Console.Write(question + " ");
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

/// <summary>Profil çalıştırıcının CLI'daki köprüsü: tek, açık bağlantı; yeniden bağlanma yok.</summary>
internal sealed class CliGateway(EngineClient client, HelloResult hello) : IEngineGateway
{
    public EngineConnectionState State => EngineConnectionState.Connected;

    public HelloResult? Session => hello;

    public event EventHandler? StateChanged
    {
        add { }
        remove { }
    }

    public Task<TResult> SendAsync<TResult>(IpcCommand command, IProgress<ActionProgress>? progress, CancellationToken ct)
        where TResult : IpcResult => client.SendAsync<TResult>(command, progress, ct);
}
