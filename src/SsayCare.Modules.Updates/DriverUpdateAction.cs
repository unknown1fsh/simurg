using System.Globalization;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Findings;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Updates;

internal sealed class DriverUpdateProvider : IActionProvider
{
    public ActionDescriptor Descriptor { get; } = new(
        new ActionId(UpdatesModule.Drivers),
        ActionCategory.Updates,
        new LocalizedText(UpdatesText.Title(UpdatesModule.Drivers)),
        new LocalizedText(UpdatesText.Description(UpdatesModule.Drivers)),
        RiskLevel.Moderate,
        Reversibility.ReversibleViaRestorePoint,
        ActionScope.Machine,
        requiresReboot: true,
        requiresRestorePoint: true,
        OsRequirement.Windows10V22H2OrLater);

    public IMaintenanceAction Create(ActionEnvironment environment) => new DriverUpdateAction(Descriptor, environment);
}

/// <summary>
/// Windows Update'in sunduğu sürücü güncellemeleri (ADR-0020 §3b). Analiz Windows Update'e çevrim içi sorar ama hiçbir şey
/// değiştirmez. Kurulum yalnızca analizde bulunan kimlik + revizyonla yapılır; hiçbiri varsayılan seçili değildir.
/// Geri alma yolu, kurulumdan önce alınan geri yükleme noktası ve Aygıt Yöneticisi'nin "Sürücüyü geri al" düğmesidir.
/// </summary>
internal sealed class DriverUpdateAction(ActionDescriptor descriptor, ActionEnvironment environment) : IMaintenanceAction
{
    private readonly Dictionary<FindingId, AvailableUpdate> _planned = [];

    public ActionDescriptor Descriptor { get; } = descriptor;

    public async Task<AnalysisResult> AnalyzeAsync(AnalysisContext context, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        progress?.Report(new ActionProgress(0, 1, null));
        var updates = await environment.RequiredControls.RequiredUpdates.SearchDriversAsync(ct).ConfigureAwait(false);
        _planned.Clear();
        var findings = new List<Finding>();
        foreach (var update in updates)
        {
            if (!Guid.TryParse(update.UpdateId, out var guid))
            {
                continue;
            }

            var id = new FindingId("driver:" + guid.ToString("D", CultureInfo.InvariantCulture));
            _planned[id] = update;
            findings.Add(new Finding(
                id,
                new LocalizedText(UpdatesText.DriverFinding, [update.Title]),
                Why(update),
                IsFirmware(update) ? RiskLevel.High : Descriptor.Risk,
                new NoGain(),
                [new Evidence(EvidenceKind.Package, update.Title)],
                selectedByDefault: false));
        }

        progress?.Report(new ActionProgress(1, 1, null));
        return new AnalysisResult(AnalysisId.New(), Descriptor.Id, context.Clock.UtcNow, findings, []);
    }

    public Task<PreviewResult> PreviewAsync(AnalysisResult analysis, IReadOnlySet<FindingId> selection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(selection);
        var items = selection
            .Where(_planned.ContainsKey)
            .Select(id => new PreviewItem(id, PreviewOperation.Other, _planned[id].Title, Descriptor.Risk))
            .ToList();
        return Task.FromResult(new PreviewResult(analysis.Id, items, items.Count, Descriptor.RequiresRestorePoint, Descriptor.RequiresReboot));
    }

    public async Task<ApplyResult> ApplyAsync(ApplyPlan plan, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(journal);
        var selected = plan.SelectedFindings.Where(f => _planned.ContainsKey(f.Id)).ToList();
        var outcomes = new List<ItemOutcome>();
        for (var i = 0; i < selected.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var update = _planned[selected[i].Id];
            var index = i;
            progress?.Report(new ActionProgress(i, selected.Count, update.Title));
            var output = new LineProgress(line => progress?.Report(new ActionProgress(index, selected.Count, line)));

            var run = await journal.PrepareAsync(plan.Changeset, new MaintenanceRun("WindowsUpdate.Driver", update.Title), ct).ConfigureAwait(false);
            await using (run.ConfigureAwait(false))
            {
                var result = await environment.RequiredControls.RequiredUpdates
                    .InstallDriverAsync(update.UpdateId, update.Revision, output, ct).ConfigureAwait(false);
                var outcome = Outcome(selected[i].Id, update, result);
                if (outcome.Status == ItemStatus.Applied)
                {
                    await run.CommitAsync(CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    await run.FailAsync($"{result.Result} 0x{result.HResult:X8}", CancellationToken.None).ConfigureAwait(false);
                }

                outcomes.Add(outcome);
            }
        }

        progress?.Report(new ActionProgress(selected.Count, selected.Count, null));
        return new ApplyResult(plan.Changeset, outcomes);
    }

    public Task<VerifyResult> VerifyAsync(ApplyResult result, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(result);
        return Task.FromResult(new VerifyResult(result.Changeset, result.Items.All(static i => i.Status != ItemStatus.Failed), []));
    }

    public Task<RollbackResult> RollbackAsync(ChangesetId changeset, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct) =>
        throw new NotSupportedException("Driver installs are undone with the restore point or Device Manager's roll back driver.");

    internal static ItemOutcome Outcome(FindingId finding, AvailableUpdate update, UpdateInstallResult result)
    {
        var code = "0x" + result.HResult.ToString("X8", CultureInfo.InvariantCulture);
        return result.Result switch
        {
            UpdateOperationResult.Succeeded or UpdateOperationResult.SucceededWithErrors when result.RebootRequired =>
                new ItemOutcome(finding, ItemStatus.Applied, update.Title, new LocalizedText(UpdatesText.ResultReboot)),
            UpdateOperationResult.Succeeded or UpdateOperationResult.SucceededWithErrors =>
                new ItemOutcome(finding, ItemStatus.Applied, update.Title),
            UpdateOperationResult.NotStarted when !update.EulaAccepted =>
                new ItemOutcome(finding, ItemStatus.Skipped, update.Title, new LocalizedText(UpdatesText.ResultEula)),
            UpdateOperationResult.NotStarted =>
                new ItemOutcome(finding, ItemStatus.Skipped, update.Title, new LocalizedText(UpdatesText.ResultGone)),
            _ => new ItemOutcome(finding, ItemStatus.Failed, update.Title, new LocalizedText(UpdatesText.ResultFailed, [code])),
        };
    }

    /// <summary>
    /// Bellenim (BIOS/UEFI, denetleyici) güncellemesi geri yükleme noktasıyla geri alınamaz ve yarıda kesilirse cihazı
    /// açılmaz hâle getirebilir: yüksek risk ve ayrı açıklama.
    /// </summary>
    internal static bool IsFirmware(AvailableUpdate update) =>
        string.Equals(update.DriverClass, "Firmware", StringComparison.OrdinalIgnoreCase);

    private static LocalizedText Why(AvailableUpdate update)
    {
        if (IsFirmware(update))
        {
            return new LocalizedText(UpdatesText.FirmwareWhy, [update.DriverManufacturer ?? "-"]);
        }

        var maker = update.DriverManufacturer ?? "-";
        var kind = update.DriverClass ?? "-";
        return update.DriverDate is { } date
            ? new LocalizedText(UpdatesText.DriverWhy, [maker, kind, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)])
            : new LocalizedText(UpdatesText.DriverWhyUndated, [maker, kind]);
    }

    /// <summary>Senkron ilerleme: satırlar sırasını korur.</summary>
    private sealed class LineProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}
