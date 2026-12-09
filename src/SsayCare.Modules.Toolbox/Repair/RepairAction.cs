using System.Globalization;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Findings;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Toolbox.Repair;

/// <summary>Bir onarım eyleminin sabit tanımı (ADR-0020 §1).</summary>
/// <param name="AppliesWhen">Yanlışsa bulgu üretilmez (ör. hazırda bekletme zaten kapalı); verilmezse her zaman.</param>
/// <param name="PerVolume">Sabit NTFS birimi başına bir bulgu (chkdsk); değilse tek bulgu.</param>
internal sealed record RepairDefinition(string Id, RepairTool Tool, RiskLevel Risk, Reversibility Reversibility, bool RequiresReboot, bool PerVolume = false, Func<AnalysisContext, bool>? AppliesWhen = null);

internal sealed class RepairProvider : IActionProvider
{
    private readonly RepairDefinition _definition;

    public RepairProvider(RepairDefinition definition)
    {
        _definition = definition;
        Descriptor = new ActionDescriptor(
            new ActionId(definition.Id),
            ActionCategory.Toolbox,
            new LocalizedText(ToolboxText.Title(definition.Id)),
            new LocalizedText(ToolboxText.Description(definition.Id)),
            definition.Risk,
            definition.Reversibility,
            ActionScope.Machine,
            definition.RequiresReboot,
            requiresRestorePoint: definition.Risk > RiskLevel.Safe,
            OsRequirement.Windows10V22H2OrLater);
    }

    public ActionDescriptor Descriptor { get; }

    public IMaintenanceAction Create(ActionEnvironment environment) => new RepairAction(Descriptor, _definition, environment);
}

/// <summary>
/// Windows'un kendi onarım aracını çalıştırır. Analiz hiçbir şey çalıştırmaz: yalnızca "çalıştır" bulgusu üretir ve
/// bulgu kendiliğinden seçilmez. Araç çıktısı satır satır ilerleme olarak yayınlanır. Yapılandırma kaydı tutulmaz;
/// geri alma yolu (varsa) geri yükleme noktasıdır.
/// </summary>
internal sealed class RepairAction(ActionDescriptor descriptor, RepairDefinition definition, ActionEnvironment environment) : IMaintenanceAction
{
    private readonly Dictionary<FindingId, char?> _planned = [];

    public ActionDescriptor Descriptor { get; } = descriptor;

    public Task<AnalysisResult> AnalyzeAsync(AnalysisContext context, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var findings = new List<Finding>();
        if (definition.AppliesWhen?.Invoke(context) == false)
        {
            // Yapılacak iş yok.
        }
        else if (definition.PerVolume)
        {
            foreach (var volume in environment.RequiredControls.Storage.GetFixedVolumes())
            {
                ct.ThrowIfCancellationRequested();
                var drive = volume.DriveLetter + ":";
                findings.Add(Finding("volume:" + char.ToLowerInvariant(volume.DriveLetter), volume.DriveLetter, [drive]));
            }
        }
        else
        {
            findings.Add(Finding("run", null, []));
        }

        progress?.Report(new ActionProgress(1, 1, null));
        return Task.FromResult(new AnalysisResult(AnalysisId.New(), Descriptor.Id, context.Clock.UtcNow, findings, []));
    }

    public Task<PreviewResult> PreviewAsync(AnalysisResult analysis, IReadOnlySet<FindingId> selection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(selection);
        var items = selection
            .Where(_planned.ContainsKey)
            .Select(id => new PreviewItem(id, PreviewOperation.Other, Subject(_planned[id]), Descriptor.Risk))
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
            var drive = _planned[selected[i].Id];
            var subject = Subject(drive);
            var index = i;
            progress?.Report(new ActionProgress(i, selected.Count, subject));
            var output = new LineProgress(line => progress?.Report(new ActionProgress(index, selected.Count, line)));

            var run = await journal.PrepareAsync(plan.Changeset, new MaintenanceRun(definition.Tool.ToString(), subject), ct).ConfigureAwait(false);
            await using (run.ConfigureAwait(false))
            {
                var result = await environment.RequiredControls.RequiredRepair.RunAsync(definition.Tool, drive, output, ct).ConfigureAwait(false);
                if (result.Succeeded)
                {
                    await run.CommitAsync(CancellationToken.None).ConfigureAwait(false);
                    outcomes.Add(new ItemOutcome(selected[i].Id, ItemStatus.Applied, subject));
                }
                else
                {
                    var code = result.ExitCode.ToString(CultureInfo.InvariantCulture);
                    await run.FailAsync($"exit {code}", CancellationToken.None).ConfigureAwait(false);
                    outcomes.Add(new ItemOutcome(selected[i].Id, ItemStatus.Failed, subject, new LocalizedText(ToolboxText.ToolFailed, [code])));
                }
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
        throw new NotSupportedException("Repair tools record no configuration; use the restore point created before the run.");

    private Finding Finding(string key, char? drive, string[] args)
    {
        var id = new FindingId(key);
        _planned[id] = drive;
        return new Finding(
            id,
            new LocalizedText(ToolboxText.Finding(definition.Id), args),
            new LocalizedText(ToolboxText.Why(definition.Id)),
            Descriptor.Risk,
            new NoGain(),
            [new Evidence(EvidenceKind.Measurement, Subject(drive))],
            selectedByDefault: false);
    }

    private string Subject(char? drive) => drive is { } d ? $"{definition.Tool} {d}:" : definition.Tool.ToString();

    /// <summary>Senkron ilerleme: satırlar sırasını korur (Progress&lt;T&gt; iş parçacığı havuzuna dağıtır).</summary>
    private sealed class LineProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}
