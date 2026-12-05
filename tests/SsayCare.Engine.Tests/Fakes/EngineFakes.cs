using System.Security.Principal;
using Microsoft.Extensions.Logging.Abstractions;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Findings;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Core.Reports;
using SsayCare.Core.Safety;
using SsayCare.Engine.Commands;
using SsayCare.Engine.Ipc;
using SsayCare.Platform.FileSystem;
using SsayCare.Safety.Paths;
using SsayCare.Safety.Quarantine;
using SsayCare.Safety.RegistryBackup;
using SsayCare.Safety.Rollback;
using SsayCare.Testing;

namespace SsayCare.Engine.Tests.Fakes;

internal sealed class FakeOs(OsInfo os) : IOsInfoProvider
{
    public OsInfo GetOsInfo() => os;
}

internal sealed class FakeRestorePoints : IRestorePointService
{
    public RestorePointOutcome NextOutcome { get; set; } = RestorePointOutcome.Created;

    public int Created { get; private set; }

    public Task<RestorePointStatus> GetStatusAsync(CancellationToken ct) =>
        Task.FromResult(new RestorePointStatus(true, new RestorePointInfo(7, "last", DateTimeOffset.UnixEpoch)));

    public Task<RestorePointResult> CreateAsync(string description, CancellationToken ct)
    {
        if (NextOutcome == RestorePointOutcome.Created)
        {
            Created++;
            return Task.FromResult(new RestorePointResult(RestorePointOutcome.Created, new RestorePointInfo(100 + Created, description, DateTimeOffset.UnixEpoch)));
        }

        return Task.FromResult(new RestorePointResult(NextOutcome, new RestorePointInfo(7, "last", DateTimeOffset.UnixEpoch)));
    }
}

/// <summary>Bulgu başına bir registry değeri yazan örnek eylem (write-ahead sözleşmesine uyar).</summary>
internal sealed class RegistryTweakAction(ActionDescriptor descriptor, InMemoryRegistry registry) : IMaintenanceAction
{
    public static readonly RegistryKeyPath Key = new(RegistryRoot.CurrentUser, @"Software\Fake");

    public ActionDescriptor Descriptor { get; } = descriptor;

    public Task<AnalysisResult> AnalyzeAsync(AnalysisContext context, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        Finding Make(string id) => new(new FindingId(id), new LocalizedText("t"), new LocalizedText("w"), RiskLevel.Safe, new NoGain(), [], true);
        return Task.FromResult(new AnalysisResult(AnalysisId.New(), Descriptor.Id, context.Clock.UtcNow, [Make("a"), Make("b")], []));
    }

    public Task<PreviewResult> PreviewAsync(AnalysisResult analysis, IReadOnlySet<FindingId> selection, CancellationToken ct) =>
        Task.FromResult(new PreviewResult(
            analysis.Id,
            selection.Select(s => new PreviewItem(s, PreviewOperation.SetRegistryValue, Key + "\\" + s, RiskLevel.Safe)).ToList(),
            selection.Count,
            Descriptor.RequiresRestorePoint,
            false));

    public async Task<ApplyResult> ApplyAsync(ApplyPlan plan, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        var items = new List<ItemOutcome>();
        foreach (var finding in plan.SelectedFindings)
        {
            var path = new RegistryValuePath(Key, finding.Id.Value);
            await using var change = await journal.PrepareAsync(plan.Changeset, new RegistryValueSet(path, registry.GetValue(path), RegistryValue.FromDWord(1)), ct);
            registry.SetValue(path, RegistryValue.FromDWord(1));
            await change.CommitAsync(ct);
            items.Add(new ItemOutcome(finding.Id, ItemStatus.Applied, path.ToString()));
        }

        return new ApplyResult(plan.Changeset, items);
    }

    public Task<VerifyResult> VerifyAsync(ApplyResult result, CancellationToken ct) => Task.FromResult(new VerifyResult(result.Changeset, true, []));

    public Task<RollbackResult> RollbackAsync(ChangesetId changeset, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct) =>
        throw new NotSupportedException("Engine uses RollbackService.");
}

internal sealed class FakeScopedFactory(IChangeJournal journal, InMemoryRegistry registry, IClock clock, string tempRoot) : ICallerScopedFactory
{
    public AnalysisContext CreateAnalysisContext(CallerContext caller) =>
        new(new InMemoryFileSystem(), registry, TestOs.Win11Pro24H2, clock, caller.Identity);

    public ActionEnvironment CreateEnvironment(CallerContext caller, ActionScope scope) =>
        new(
            caller.Identity,
            new UserFolders(Path.Combine(tempRoot, "profile"), Path.Combine(tempRoot, "profile", "local"), Path.Combine(tempRoot, "profile", "roaming")),
            new SystemFolders(@"C:\Windows", @"C:\ProgramData"),
            new InMemoryFileSystem(),
            Policy(),
            new RecordingFileOps(),
            Quarantine(),
            new FakeProcessQuery(),
            clock);

    public FakeSecurityProbe Security { get; } = new();

    public ReportEnvironment CreateReportEnvironment(CallerContext caller) =>
        new(
            CreateAnalysisContext(caller),
            new UserFolders(Path.Combine(tempRoot, "profile"), Path.Combine(tempRoot, "profile", "local"), Path.Combine(tempRoot, "profile", "roaming")),
            new SystemFolders(@"C:\Windows", @"C:\ProgramData"),
            new SystemProbes(new FakeSignatureVerifier(), Security));

    public RollbackService CreateRollbackService(CallerContext caller)
    {
        var reverter = new ChangeReverter(registry, new RegistryWritePolicy(), new RegistryBackupStore(Path.Combine(tempRoot, "cs")), Quarantine(), Policy(), new FakeServiceManager(), new FakeScheduledTaskManager());
        return new RollbackService(journal, reverter, NullLogger<RollbackService>.Instance);
    }

    private static PathPolicy Policy() => new(new ProtectedLocations([], [], @"C:\Windows", [@"C:\Windows\Temp"], []));

    private QuarantineStore Quarantine() =>
        new(new SecureFileOps(), new QuarantineOptions(Path.Combine(tempRoot, "q"), ".q", TimeSpan.FromDays(7), false), clock);
}

/// <summary>Testlerde hazır bir eylem örneğini katalog sağlayıcısına sarar.</summary>
internal sealed class SingletonProvider(IMaintenanceAction action) : IActionProvider
{
    public ActionDescriptor Descriptor => action.Descriptor;

    public IMaintenanceAction Create(ActionEnvironment environment) => action;
}

internal static class Callers
{
    /// <summary>Gerçek token (CurrentUser kapsamı taklit edilebilsin diye), sahte kimlik bilgisiyle.</summary>
    public static CallerContext Create(string sid, bool admin) =>
        new(new CallerIdentity(sid, $"TEST\\{sid}", admin), WindowsIdentity.GetCurrent(), Environment.ProcessId, Environment.ProcessPath);
}

internal sealed class FakeMetricsProbe : IMetricsProbe
{
    public long? SystemDriveFreeBytes() => 50L * 1024 * 1024 * 1024;

    public int? LastBootMs() => 21_000;

    public int? ProcessCount() => 120;

    public long? CommittedBytes() => 8L * 1024 * 1024 * 1024;
}

internal sealed class InMemoryMetricsStore : IMetricsStore
{
    public List<(string Sid, MetricSample Sample)> Samples { get; } = [];

    public Task RecordAsync(string sid, MetricSample sample, CancellationToken ct)
    {
        Samples.Add((sid, sample));
        return Task.CompletedTask;
    }

    public Task<MetricSample?> LatestAsync(string sid, CancellationToken ct) =>
        Task.FromResult(Samples.Where(s => s.Sid == sid).Select(static s => s.Sample).OrderBy(static s => s.At).LastOrDefault());

    public Task<IReadOnlyList<MetricSample>> ListAsync(string sid, DateTimeOffset from, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<MetricSample>>(Samples.Where(s => s.Sid == sid && s.Sample.At >= from).Select(static s => s.Sample).ToList());

    public Task<int> PruneAsync(DateTimeOffset before, CancellationToken ct) => Task.FromResult(Samples.RemoveAll(s => s.Sample.At < before));
}
