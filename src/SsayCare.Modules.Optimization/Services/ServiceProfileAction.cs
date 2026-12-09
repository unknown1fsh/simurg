using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Findings;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;

namespace SsayCare.Modules.Optimization.Services;

internal sealed class ServiceProfileProvider : IActionProvider
{
    private readonly Func<AnalysisContext, ActionEnvironment, IReadOnlyList<ServiceTarget>> _targets;

    public ServiceProfileProvider(string id, IReadOnlyList<ServiceTarget> targets)
        : this(id, (_, _) => targets)
    {
        var locked = targets.FirstOrDefault(t => ServiceCatalog.Locked.Contains(t.Name));
        if (locked is not null)
        {
            throw new InvalidOperationException($"{id}: locked service '{locked.Name}' cannot be part of a profile.");
        }
    }

    /// <summary>Hedefleri analiz anında bulan eylem (üçüncü taraf servisler).</summary>
    public ServiceProfileProvider(string id, Func<AnalysisContext, ActionEnvironment, IReadOnlyList<ServiceTarget>> targets)
    {
        _targets = targets;
        Descriptor = new ActionDescriptor(
            new ActionId(id),
            ActionCategory.Optimization,
            new LocalizedText(OptimizationText.Title(id)),
            new LocalizedText(OptimizationText.Description(id)),
            RiskLevel.Moderate,
            Reversibility.FullyReversible,
            ActionScope.Machine,
            requiresReboot: false,
            requiresRestorePoint: true,
            OsRequirement.Windows10V22H2OrLater);
    }

    public ActionDescriptor Descriptor { get; }

    public IMaintenanceAction Create(ActionEnvironment environment) => new ServiceProfileAction(Descriptor, environment, _targets);
}

/// <summary>
/// Servis başlangıç tiplerini SCM API ile değiştirir; önce-durum journal'a yazılır, geri alma genel RollbackService'tir.
/// Analiz servis yöneticisinin yalnızca sorgu yöntemlerini kullanır.
/// </summary>
internal sealed class ServiceProfileAction(ActionDescriptor descriptor, ActionEnvironment environment, Func<AnalysisContext, ActionEnvironment, IReadOnlyList<ServiceTarget>> targets) : IMaintenanceAction
{
    private readonly Dictionary<FindingId, (ServiceTarget Target, ServiceStartType Before)> _planned = [];
    private readonly List<ServiceTarget> _applied = [];

    public ActionDescriptor Descriptor { get; } = descriptor;

    public Task<AnalysisResult> AnalyzeAsync(AnalysisContext context, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var services = environment.RequiredControls.Services;
        var findings = new List<Finding>();
        var warnings = new List<AnalysisWarning>();

        foreach (var target in targets(context, environment))
        {
            ct.ThrowIfCancellationRequested();
            if (services.Describe(target.Name) is not { } info || ServiceCatalog.Rank(info.StartType) <= ServiceCatalog.Rank(target.Target))
            {
                continue;
            }

            if (target.Target == ServiceStartType.Disabled && info.ActiveDependents.Count > 0)
            {
                warnings.Add(new AnalysisWarning(new LocalizedText(OptimizationText.ActiveDependents, [target.Name, string.Join(", ", info.ActiveDependents)]), target.Name));
            }

            var id = new FindingId("service:" + target.Name.ToLowerInvariant());
            _planned[id] = (target, info.StartType);
            findings.Add(new Finding(
                id,
                new LocalizedText(OptimizationText.ServiceFinding, [info.DisplayName, OptimizationText.StartType(info.StartType), OptimizationText.StartType(target.Target)]),
                target.Executable is { } exe ? new LocalizedText(OptimizationText.ThirdPartyServiceWhy, [exe]) : new LocalizedText(OptimizationText.ServiceWhy(target.Name)),
                RiskLevel.Moderate,
                new NoGain(),
                [new Evidence(EvidenceKind.Service, target.Name)],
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
            .Select(id => new PreviewItem(id, PreviewOperation.ChangeServiceStartType, $"{_planned[id].Target.Name}: {_planned[id].Before} → {_planned[id].Target.Target}", RiskLevel.Moderate))
            .ToList();
        return Task.FromResult(new PreviewResult(analysis.Id, items, items.Count, Descriptor.RequiresRestorePoint, Descriptor.RequiresReboot));
    }

    public async Task<ApplyResult> ApplyAsync(ApplyPlan plan, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(journal);
        var services = environment.RequiredControls.Services;
        var outcomes = new List<ItemOutcome>();

        foreach (var finding in plan.SelectedFindings.Where(f => _planned.ContainsKey(f.Id)))
        {
            ct.ThrowIfCancellationRequested();
            var (target, before) = _planned[finding.Id];
            if (ServiceCatalog.Locked.Contains(target.Name))
            {
                outcomes.Add(new ItemOutcome(finding.Id, ItemStatus.Failed, target.Name, new LocalizedText(OptimizationText.ServiceLocked)));
                continue;
            }

            if (services.GetStartType(target.Name) != before)
            {
                outcomes.Add(new ItemOutcome(finding.Id, ItemStatus.Skipped, target.Name, new LocalizedText(OptimizationText.ChangedSinceAnalysis)));
                continue;
            }

            await using var change = await journal.PrepareAsync(plan.Changeset, new ServiceStartTypeChanged(target.Name, before, target.Target), ct).ConfigureAwait(false);
            try
            {
                services.SetStartType(target.Name, target.Target);
            }
            catch (UnauthorizedAccessException)
            {
                // TrustedInstaller korumalı servisler: değişiklik hiç yapılmadı, dispose ile NotApplied olur.
                outcomes.Add(new ItemOutcome(finding.Id, ItemStatus.Skipped, target.Name, new LocalizedText(OptimizationText.ServiceProtected)));
                continue;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
            {
                await change.FailAsync(ex.Message, CancellationToken.None).ConfigureAwait(false);
                outcomes.Add(new ItemOutcome(finding.Id, ItemStatus.Failed, target.Name, new LocalizedText(OptimizationText.WriteFailed, [ex.Message])));
                continue;
            }

            await change.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            _applied.Add(target);
            outcomes.Add(new ItemOutcome(finding.Id, ItemStatus.Applied, target.Name));
        }

        return new ApplyResult(plan.Changeset, outcomes);
    }

    public Task<VerifyResult> VerifyAsync(ApplyResult result, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(result);
        var services = environment.RequiredControls.Services;
        var mismatches = _applied
            .Where(t => services.GetStartType(t.Name) != t.Target)
            .Select(static t => new ItemOutcome(new FindingId("verify"), ItemStatus.Failed, t.Name, new LocalizedText(OptimizationText.NotPersisted)))
            .ToList();
        return Task.FromResult(new VerifyResult(result.Changeset, mismatches.Count == 0, mismatches));
    }

    public Task<RollbackResult> RollbackAsync(ChangesetId changeset, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct) =>
        throw new NotSupportedException("Service changes are rolled back by the engine's RollbackService from journal records.");
}
