using System.Globalization;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Findings;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Optimization.Disk;

internal sealed class DiskOptimizeProvider : IActionProvider
{
    public DiskOptimizeProvider(string id)
    {
        // Yapılandırma değişmez; geri alınacak durum yoktur. Dürüst sınıflandırma: geri alınamaz ama Safe.
        Descriptor = new ActionDescriptor(
            new ActionId(id),
            ActionCategory.Optimization,
            new LocalizedText(OptimizationText.Title(id)),
            new LocalizedText(OptimizationText.Description(id)),
            RiskLevel.Safe,
            Reversibility.Irreversible,
            ActionScope.Machine,
            requiresReboot: false,
            requiresRestorePoint: false,
            OsRequirement.Windows10V22H2OrLater);
    }

    public ActionDescriptor Descriptor { get; }

    public IMaintenanceAction Create(ActionEnvironment environment) => new DiskOptimizeAction(Descriptor, environment);
}

/// <summary>
/// Birim optimizasyonu Windows'un kendi motoruyla (<c>defrag X: /O</c>): HDD'de birleştirme, SSD'de ReTrim. Medya tipi
/// bilinmeyen ya da sağlığı bozuk birim bulgu olmaz; bozuk HDD'yi birleştirmek diski zorlar (ADR-0018).
/// </summary>
internal sealed class DiskOptimizeAction(ActionDescriptor descriptor, ActionEnvironment environment) : IMaintenanceAction
{
    private const string Operation = "defrag /O";
    private readonly Dictionary<FindingId, VolumeHealth> _planned = [];

    public ActionDescriptor Descriptor { get; } = descriptor;

    public Task<AnalysisResult> AnalyzeAsync(AnalysisContext context, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var findings = new List<Finding>();
        var warnings = new List<AnalysisWarning>();

        foreach (var volume in environment.RequiredControls.Storage.GetFixedVolumes())
        {
            ct.ThrowIfCancellationRequested();
            var drive = volume.DriveLetter + ":";
            if (volume.Media == MediaKind.Unknown)
            {
                warnings.Add(new AnalysisWarning(new LocalizedText(OptimizationText.DiskUnknownMedia, [drive]), drive));
                continue;
            }

            if (volume.HealthStatus is { } health && !health.Equals("Healthy", StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add(new AnalysisWarning(new LocalizedText(OptimizationText.DiskUnhealthy, [drive, health]), drive));
                continue;
            }

            var id = new FindingId("disk:" + char.ToLowerInvariant(volume.DriveLetter));
            _planned[id] = volume;
            findings.Add(new Finding(
                id,
                new LocalizedText(OptimizationText.DiskFinding, [drive, volume.DiskName ?? "?"]),
                new LocalizedText(volume.Media == MediaKind.Ssd ? OptimizationText.DiskWhySsd : OptimizationText.DiskWhyHdd),
                RiskLevel.Safe,
                new NoGain(),
                [new Evidence(EvidenceKind.Measurement, drive, new LocalizedText(OptimizationText.DiskHealth, HealthArgs(volume)))],
                selectedByDefault: false));
        }

        progress?.Report(new ActionProgress(1, 1, null));
        return Task.FromResult(new AnalysisResult(AnalysisId.New(), Descriptor.Id, context.Clock.UtcNow, findings, warnings));
    }

    public Task<PreviewResult> PreviewAsync(AnalysisResult analysis, IReadOnlySet<FindingId> selection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(selection);
        var items = selection
            .Where(_planned.ContainsKey)
            .Select(id => new PreviewItem(id, PreviewOperation.Other, $"{Operation} {_planned[id].DriveLetter}: ({_planned[id].Media})", RiskLevel.Safe))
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
            var volume = _planned[selected[i].Id];
            var drive = volume.DriveLetter + ":";
            progress?.Report(new ActionProgress(i, selected.Count, drive));

            await using var run = await journal.PrepareAsync(plan.Changeset, new MaintenanceRun(Operation, drive), ct).ConfigureAwait(false);
            var result = await environment.RequiredControls.Tools.OptimizeVolumeAsync(volume.DriveLetter, ct).ConfigureAwait(false);
            if (result.Succeeded)
            {
                await run.CommitAsync(CancellationToken.None).ConfigureAwait(false);
                outcomes.Add(new ItemOutcome(selected[i].Id, ItemStatus.Applied, drive));
            }
            else
            {
                var code = result.ExitCode.ToString(CultureInfo.InvariantCulture);
                await run.FailAsync($"exit {code}", CancellationToken.None).ConfigureAwait(false);
                outcomes.Add(new ItemOutcome(selected[i].Id, ItemStatus.Failed, drive, new LocalizedText(OptimizationText.ToolFailed, [code])));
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
        throw new NotSupportedException("Volume optimization changes no configuration; there is nothing to roll back.");

    /// <summary>Argümanlar: medya, sağlık, sıcaklık, aşınma, okuma hataları. Bilinmeyenler "—".</summary>
    private static string[] HealthArgs(VolumeHealth volume) =>
    [
        volume.Media.ToString(),
        volume.HealthStatus ?? "—",
        volume.TemperatureCelsius?.ToString(CultureInfo.InvariantCulture) ?? "—",
        volume.WearPercent?.ToString(CultureInfo.InvariantCulture) ?? "—",
        volume.ReadErrorsTotal?.ToString(CultureInfo.InvariantCulture) ?? "—",
    ];
}
