using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Findings;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Optimization.Startup;

internal sealed class ScheduledTaskProvider(string id) : IActionProvider
{
    public ActionDescriptor Descriptor { get; } = new(
        new ActionId(id),
        ActionCategory.Optimization,
        new LocalizedText(OptimizationText.Title(id)),
        new LocalizedText(OptimizationText.Description(id)),
        RiskLevel.Low,
        Reversibility.FullyReversible,
        ActionScope.Machine,
        requiresReboot: false,
        requiresRestorePoint: false,
        OsRequirement.Windows10V22H2OrLater);

    public IMaintenanceAction Create(ActionEnvironment environment) => new ScheduledTaskAction(Descriptor, environment);
}

/// <summary>
/// Açılışta ya da oturum açarken çalışan üçüncü taraf görevleri devre dışı bırakır (ADR-0024 §3). Görev silinmez; önceki
/// durum journal'dadır. <c>\Microsoft\</c> altındaki Windows görevleri hiç listelenmez.
/// </summary>
internal sealed class ScheduledTaskAction(ActionDescriptor descriptor, ActionEnvironment environment) : IMaintenanceAction
{
    private readonly Dictionary<FindingId, StartupTask> _planned = [];
    private readonly List<string> _applied = [];

    public ActionDescriptor Descriptor { get; } = descriptor;

    public Task<AnalysisResult> AnalyzeAsync(AnalysisContext context, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var findings = new List<Finding>();
        foreach (var task in environment.RequiredControls.RequiredTasks.ListStartupTasks().Where(static t => t.Enabled && !IsWindowsTask(t.Path)))
        {
            ct.ThrowIfCancellationRequested();
            var id = new FindingId("task:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(task.Path.ToUpperInvariant())))[..16]);
            _planned[id] = task;
            findings.Add(new Finding(
                id,
                new LocalizedText(OptimizationText.TaskFinding, [task.Path.TrimStart('\\')]),
                new LocalizedText(OptimizationText.TaskWhy),
                RiskLevel.Low,
                new NoGain(),
                [new Evidence(EvidenceKind.ScheduledTask, task.Path), .. task.Command is { Length: > 0 } c ? [new Evidence(EvidenceKind.Measurement, c)] : Array.Empty<Evidence>()],
                selectedByDefault: false));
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
            .Select(id => new PreviewItem(id, PreviewOperation.ChangeScheduledTaskState, _planned[id].Path, RiskLevel.Low))
            .ToList();
        return Task.FromResult(new PreviewResult(analysis.Id, items, items.Count, Descriptor.RequiresRestorePoint, Descriptor.RequiresReboot));
    }

    public async Task<ApplyResult> ApplyAsync(ApplyPlan plan, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(journal);
        var tasks = environment.RequiredControls.RequiredTasks;
        var outcomes = new List<ItemOutcome>();
        foreach (var finding in plan.SelectedFindings.Where(f => _planned.ContainsKey(f.Id)))
        {
            ct.ThrowIfCancellationRequested();
            var path = _planned[finding.Id].Path;
            if (tasks.IsEnabled(path) != true)
            {
                outcomes.Add(new ItemOutcome(finding.Id, ItemStatus.Skipped, path, new LocalizedText(OptimizationText.ChangedSinceAnalysis)));
                continue;
            }

            var change = await journal.PrepareAsync(plan.Changeset, new ScheduledTaskStateChanged(path, true, false), ct).ConfigureAwait(false);
            await using (change.ConfigureAwait(false))
            {
                try
                {
                    tasks.SetEnabled(path, false);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or COMException)
                {
                    await change.FailAsync(ex.Message, CancellationToken.None).ConfigureAwait(false);
                    outcomes.Add(new ItemOutcome(finding.Id, ItemStatus.Failed, path, new LocalizedText(OptimizationText.WriteFailed, [ex.Message])));
                    continue;
                }

                await change.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            }

            _applied.Add(path);
            outcomes.Add(new ItemOutcome(finding.Id, ItemStatus.Applied, path));
        }

        return new ApplyResult(plan.Changeset, outcomes);
    }

    public Task<VerifyResult> VerifyAsync(ApplyResult result, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(result);
        var tasks = environment.RequiredControls.RequiredTasks;
        var mismatches = _applied
            .Where(p => tasks.IsEnabled(p) == true)
            .Select(static p => new ItemOutcome(new FindingId("verify"), ItemStatus.Failed, p, new LocalizedText(OptimizationText.NotPersisted)))
            .ToList();
        return Task.FromResult(new VerifyResult(result.Changeset, mismatches.Count == 0, mismatches));
    }

    public Task<RollbackResult> RollbackAsync(ChangesetId changeset, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct) =>
        throw new NotSupportedException("Task changes are rolled back by the engine's RollbackService from journal records.");

    /// <summary>Windows'un ve Simurg'un kendi görevleri.</summary>
    internal static bool IsWindowsTask(string path) =>
        path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"\Simurg\", StringComparison.OrdinalIgnoreCase);
}
