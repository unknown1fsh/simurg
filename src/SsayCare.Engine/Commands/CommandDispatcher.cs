using System.Reflection;
using SsayCare.Core;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Exceptions;
using SsayCare.Core.Findings;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Reports;
using SsayCare.Core.Safety;
using SsayCare.Engine.Execution;
using SsayCare.Engine.Ipc;
using SsayCare.Ipc.Protocol;

namespace SsayCare.Engine.Commands;

/// <summary>
/// Komut whitelist'inin tek uygulayıcısı. Karar, yetkilendirme ve risk değerlendirmesi burada (Engine'de) yapılır.
/// </summary>
internal sealed class CommandDispatcher(
    IActionCatalog catalog,
    AnalysisCache analyses,
    IChangeJournal journal,
    IRestorePointService restorePoints,
    IOsInfoProvider os,
    ICallerScopedFactory scoped,
    QuickCleanPolicy quickClean,
    IReportCatalog reports,
    SettingsDriftDetector drift,
    HealthService health)
{
    private static readonly string EngineVersion = typeof(CommandDispatcher).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";

    public async Task<IpcResult> DispatchAsync(CallerContext caller, IpcCommand command, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(command);
        return command switch
        {
            HelloCommand => new HelloResult(AppInfo.IpcProtocolVersion, EngineVersion, caller.Identity.UserName, caller.Identity.IsAdministrator),
            GetEngineStatusCommand => new EngineStatusResult(EngineVersion, catalog.Providers.Count, (await VisibleAsync(caller, journal.FindInterruptedAsync(ct)).ConfigureAwait(false)).Count),
            GetRestorePointStatusCommand => new RestorePointStatusResult(await restorePoints.GetStatusAsync(ct).ConfigureAwait(false)),
            ListChangesetsCommand list => new ChangesetListResult(await VisibleAsync(caller, journal.ListChangesetsAsync(Math.Clamp(list.Limit, 1, 500), ct)).ConfigureAwait(false)),
            ListInterruptedCommand => new ChangesetListResult(await VisibleAsync(caller, journal.FindInterruptedAsync(ct)).ConfigureAwait(false)),
            AnalyzeCommand analyze => await AnalyzeAsync(caller, analyze, progress, ct).ConfigureAwait(false),
            PreviewCommand preview => await PreviewAsync(caller, preview, ct).ConfigureAwait(false),
            ApplyCommand apply => await ApplyAsync(caller, apply, progress, ct).ConfigureAwait(false),
            RollbackCommand rollback => await RollbackAsync(caller, rollback, progress, ct).ConfigureAwait(false),
            GetCatalogCommand => Catalog(),
            QuickCleanCommand => await QuickCleanAsync(caller, progress, ct).ConfigureAwait(false),
            ListReportsCommand => new ReportCatalogResult(reports.Providers.Select(static p => p.Descriptor).OrderBy(static d => d.Id.Value, StringComparer.Ordinal).ToList()),
            GetReportCommand report => await ReportAsync(caller, report, ct).ConfigureAwait(false),
            GetSettingsDriftCommand => await drift.DetectAsync(caller, ct).ConfigureAwait(false),
            GetHealthCommand => await HealthAsync(caller, ct).ConfigureAwait(false),
            GetMetricsHistoryCommand history => new MetricsHistoryResult(await health.HistoryAsync(caller, history.Days, ct).ConfigureAwait(false)),
            _ => throw new ActionNotFoundException(command.GetType().Name),
        };
    }

    private async Task<IpcResult> AnalyzeAsync(CallerContext caller, AnalyzeCommand command, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        var provider = catalog.Find(command.Action) ?? throw new ActionNotFoundException(command.Action.ToString());
        var descriptor = provider.Descriptor;
        Authorize(descriptor, caller);

        var compatibility = descriptor.Compatibility.Evaluate(os.GetOsInfo());
        if (compatibility != CompatibilityStatus.Supported)
        {
            throw new UnauthorizedActionException(descriptor.Id.ToString(), $"not supported on this system ({compatibility})");
        }

        // Her analiz kendi eylem örneğini alır; aynı örnek (ve topladığı dosya listesi) yalnızca bu analizin Apply'ında kullanılır.
        var action = provider.Create(scoped.CreateEnvironment(caller, descriptor.Scope));
        if (command.Options.Hint is { } hint && !AnalysisHint.IsValid(hint))
        {
            throw new InvalidCommandOptionException("hint", "only 1-128 letters, digits, spaces and .-_ are allowed");
        }

        var context = scoped.CreateAnalysisContext(caller);
        if (command.Options.Hint is { } validHint)
        {
            context = new AnalysisContext(context.FileSystem, context.Registry, context.Os, context.Clock, context.Caller) { Hint = new AnalysisHint(validHint) };
        }

        var result = await ScopeExecutor.RunAnalysisAsync(descriptor.Scope, caller, () => action.AnalyzeAsync(context, progress, ct)).ConfigureAwait(false);
        if (result.Action != action.Descriptor.Id)
        {
            throw new InvalidOperationException($"Action '{action.Descriptor.Id}' returned an analysis for '{result.Action}'.");
        }

        analyses.Store(caller.Identity.Sid, action, result);
        return new AnalyzeResult(result);
    }

    private async Task<IpcResult> PreviewAsync(CallerContext caller, PreviewCommand command, CancellationToken ct)
    {
        var entry = analyses.Get(command.Analysis, caller.Identity.Sid) ?? throw new AnalysisExpiredException(command.Analysis.ToString());
        var plan = ApplyPlan.Create(entry.Action.Descriptor, entry.Result, command.Selection.ToList(), default, new ApplyOptions(AcknowledgeIrreversible: true));
        return new PreviewCommandResult(await entry.Action.PreviewAsync(entry.Result, plan.Selection, ct).ConfigureAwait(false));
    }

    private async Task<IpcResult> ApplyAsync(CallerContext caller, ApplyCommand command, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        var entry = analyses.Get(command.Analysis, caller.Identity.Sid) ?? throw new AnalysisExpiredException(command.Analysis.ToString());
        var descriptor = entry.Action.Descriptor;
        Authorize(descriptor, caller);

        // Plan, changeset açılmadan önce doğrulanır: geçersiz istek journal'da boş changeset bırakmaz.
        _ = ApplyPlan.Create(descriptor, entry.Result, command.Selection.ToList(), default, command.Options);
        if (analyses.Take(command.Analysis, caller.Identity.Sid) is null)
        {
            throw new AnalysisExpiredException(command.Analysis.ToString());
        }

        RestorePointResult? restorePoint = null;
        if (descriptor.RequiresRestorePoint)
        {
            restorePoint = await restorePoints.CreateAsync($"{AppInfo.ProductName}: {descriptor.Id}", ct).ConfigureAwait(false);
            switch (restorePoint.Outcome)
            {
                case RestorePointOutcome.Created:
                    break;
                case RestorePointOutcome.SkippedFrequencyLimit when command.Options.ProceedWithoutNewRestorePoint:
                    break;
                case RestorePointOutcome.SkippedFrequencyLimit:
                    throw new RestorePointRequiredException(restorePoint.Point?.CreatedAt);
                default:
                    throw new RestorePointException($"Restore point could not be created: {restorePoint.Outcome} {restorePoint.Error}");
            }
        }

        var changeset = await journal.BeginChangesetAsync(
            new ChangesetInfo(descriptor.Id, entry.Result.Id, descriptor.Scope, caller.Identity.Sid), ct).ConfigureAwait(false);

        if (restorePoint is { Outcome: RestorePointOutcome.Created, Point: { } point })
        {
            await using var info = await journal.PrepareAsync(changeset, new RestorePointCreated(point.SequenceNumber, point.Description), ct).ConfigureAwait(false);
            await info.CommitAsync(ct).ConfigureAwait(false);
        }

        var plan = ApplyPlan.Create(descriptor, entry.Result, command.Selection.ToList(), changeset, command.Options);
        try
        {
            var result = await entry.Action.ApplyAsync(plan, journal, progress, ct).ConfigureAwait(false);
            var outcome = result.Items.Any(static i => i.Status == ItemStatus.Failed) ? ChangesetOutcome.CompletedWithErrors : ChangesetOutcome.Completed;
            await journal.CompleteChangesetAsync(changeset, outcome, CancellationToken.None).ConfigureAwait(false);
            return new ApplyCommandResult(result, restorePoint);
        }
        catch (OperationCanceledException)
        {
            await journal.CompleteChangesetAsync(changeset, ChangesetOutcome.Cancelled, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch
        {
            await journal.CompleteChangesetAsync(changeset, ChangesetOutcome.Failed, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<IpcResult> RollbackAsync(CallerContext caller, RollbackCommand command, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        var summary = await journal.GetChangesetAsync(command.Changeset, ct).ConfigureAwait(false)
                      ?? throw new JournalException($"Changeset {command.Changeset} does not exist.");

        var isOwner = string.Equals(summary.InitiatedBySid, caller.Identity.Sid, StringComparison.OrdinalIgnoreCase);
        if ((!isOwner || summary.Scope == ActionScope.Machine) && !caller.Identity.IsAdministrator)
        {
            throw new UnauthorizedActionException(summary.Action.ToString(), "rollback requires the owner (or an administrator for machine-wide changes)");
        }

        var service = scoped.CreateRollbackService(caller);
        var result = await service.RollbackAsync(command.Changeset, progress, ct).ConfigureAwait(false);
        return new RollbackCommandResult(result);
    }

    /// <summary>
    /// Raporlar salt okumadır: yazma yetenekli bağımlılık almaz, changeset açmaz. Makine kapsamlı rapor yönetici yetkisi
    /// istemez; içeriği standart kullanıcının Windows araçlarıyla da görebildiği bilgidir (ADR-0019).
    /// </summary>
    private async Task<IpcResult> ReportAsync(CallerContext caller, GetReportCommand command, CancellationToken ct)
    {
        var provider = reports.Find(command.Report) ?? throw new ActionNotFoundException(command.Report.ToString());
        var environment = scoped.CreateReportEnvironment(caller);
        var report = await ScopeExecutor.RunAnalysisAsync(provider.Descriptor.Scope, caller, () => provider.GenerateAsync(environment, ct)).ConfigureAwait(false);
        if (report.Id != provider.Descriptor.Id)
        {
            throw new InvalidOperationException($"Report '{provider.Descriptor.Id}' returned '{report.Id}'.");
        }

        return new ReportResult(report);
    }

    private async Task<IpcResult> QuickCleanAsync(CallerContext caller, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        var items = new List<QuickCleanItem>();
        foreach (var id in quickClean.Actions)
        {
            if (catalog.Find(id) is not { } provider || !IsQuickCleanEligible(provider.Descriptor, caller))
            {
                continue;
            }

            var analysis = ((AnalyzeResult)await AnalyzeAsync(caller, new AnalyzeCommand(id, new AnalyzeOptions()), progress, ct).ConfigureAwait(false)).Analysis;
            var selection = analysis.Findings.Where(static f => f.Risk == RiskLevel.Safe && f.SelectedByDefault).Select(static f => f.Id).ToList();
            if (selection.Count == 0)
            {
                analyses.Take(analysis.Id, caller.Identity.Sid);
                items.Add(new QuickCleanItem(id, null, 0, 0, analysis.Warnings));
                continue;
            }

            // Onay, kullanıcının "Hızlı Temizlik" tıklamasıdır; kapsam yukarıda Safe ile sınırlandı (CLAUDE.md §7).
            var applied = (ApplyCommandResult)await ApplyAsync(caller, new ApplyCommand(analysis.Id, selection, new ApplyOptions(AcknowledgeIrreversible: true)), progress, ct).ConfigureAwait(false);
            items.Add(new QuickCleanItem(
                id,
                applied.Result.Changeset,
                applied.Result.TotalBytesFreed,
                applied.Result.Items.Count(static i => i.Status == ItemStatus.Failed),
                analysis.Warnings));
        }

        return new QuickCleanResult(items, items.Sum(static i => i.BytesFreed));
    }

    private async Task<IpcResult> HealthAsync(CallerContext caller, CancellationToken ct)
    {
        var interrupted = (await VisibleAsync(caller, journal.FindInterruptedAsync(ct)).ConfigureAwait(false)).Count;
        var (score, sample) = await health.ComputeAsync(caller, interrupted, await SafeReclaimableAsync(caller, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
        return new HealthResult(score, sample);
    }

    /// <summary>
    /// Hızlı temizliğin boşaltacağı alan: aynı uygunluk koşulları, yalnızca analiz. Analizler önbellekten hemen çıkarılır;
    /// skor hesabı hiçbir zaman Apply'a dönüşemez. Bir eylem analiz edilemezse toplam bilinmiyor sayılır.
    /// </summary>
    private async Task<long?> SafeReclaimableAsync(CallerContext caller, CancellationToken ct)
    {
        long total = 0;
        foreach (var id in quickClean.Actions)
        {
            if (catalog.Find(id) is not { } provider || !IsQuickCleanEligible(provider.Descriptor, caller))
            {
                continue;
            }

            try
            {
                var analysis = ((AnalyzeResult)await AnalyzeAsync(caller, new AnalyzeCommand(id, new AnalyzeOptions()), new Progress<ActionProgress>(), ct).ConfigureAwait(false)).Analysis;
                analyses.Take(analysis.Id, caller.Identity.Sid);
                total += analysis.Findings
                    .Where(static f => f.Risk == RiskLevel.Safe && f.SelectedByDefault)
                    .Sum(static f => f.Gain is BytesGain bytes ? bytes.Bytes : 0);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return null;
            }
        }

        return total;
    }

    private bool IsQuickCleanEligible(ActionDescriptor descriptor, CallerContext caller) =>
        descriptor.Risk == RiskLevel.Safe
        && !descriptor.RequiresRestorePoint
        && !descriptor.RequiresReboot
        && (descriptor.Scope == ActionScope.CurrentUser || caller.Identity.IsAdministrator)
        && descriptor.Compatibility.Evaluate(os.GetOsInfo()) == CompatibilityStatus.Supported;

    private CatalogResult Catalog()
    {
        var current = os.GetOsInfo();
        return new CatalogResult(catalog.Providers
            .Select(static p => p.Descriptor)
            .Where(d => d.Compatibility.Evaluate(current) == CompatibilityStatus.Supported)
            .OrderBy(static d => d.Category)
            .ThenBy(static d => d.Id.Value, StringComparer.Ordinal)
            .ToList());
    }

    private static void Authorize(ActionDescriptor descriptor, CallerContext caller)
    {
        if (descriptor.Scope == ActionScope.Machine && !caller.Identity.IsAdministrator)
        {
            throw new UnauthorizedActionException(descriptor.Id.ToString(), "machine-wide actions require an administrator account");
        }
    }

    private static async Task<IReadOnlyList<ChangesetSummary>> VisibleAsync(CallerContext caller, Task<IReadOnlyList<ChangesetSummary>> query)
    {
        var all = await query.ConfigureAwait(false);
        return caller.Identity.IsAdministrator
            ? all
            : all.Where(s => string.Equals(s.InitiatedBySid, caller.Identity.Sid, StringComparison.OrdinalIgnoreCase)).ToList();
    }
}
