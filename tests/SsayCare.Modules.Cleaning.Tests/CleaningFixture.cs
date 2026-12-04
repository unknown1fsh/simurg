using Microsoft.Extensions.Logging.Abstractions;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Safety;
using SsayCare.Platform.FileSystem;
using SsayCare.Safety.Journal;
using SsayCare.Safety.Paths;
using SsayCare.Safety.Quarantine;
using SsayCare.Safety.RegistryBackup;
using SsayCare.Safety.Rollback;
using SsayCare.Testing;

namespace SsayCare.Modules.Cleaning.Tests;

/// <summary>Gerçek dosya sistemi, gerçek güvenli dosya işlemleri, gerçek journal ve karantina; yalnızca geçici dizinde.</summary>
public sealed class CleaningFixture : IAsyncDisposable
{
    private CleaningFixture(TempDirectory temp, SqliteChangeJournal journal)
    {
        Temp = temp;
        Journal = journal;
        Local = temp.Combine("profile", "AppData", "Local");
        Roaming = temp.Combine("profile", "AppData", "Roaming");
        Directory.CreateDirectory(Local);
        Directory.CreateDirectory(Roaming);
        Policy = new PathPolicy(new ProtectedLocations([temp.Combine("store")], [], @"C:\Windows", [@"C:\Windows\Temp"], []));
        Quarantine = new QuarantineStore(new SecureFileOps(), new QuarantineOptions(temp.Combine("store"), ".q", TimeSpan.FromDays(7), false), Clock);
    }

    public TempDirectory Temp { get; }

    public SqliteChangeJournal Journal { get; }

    public FakeClock Clock { get; } = new(DateTimeOffset.UtcNow);

    public FakeProcessQuery Processes { get; } = new();

    public string Local { get; }

    public string Roaming { get; }

    public PathPolicy Policy { get; }

    public QuarantineStore Quarantine { get; }

    public static async Task<CleaningFixture> CreateAsync()
    {
        var temp = new TempDirectory();
        var journal = await SqliteChangeJournal.OpenAsync(temp.Combine("journal.db"), new FakeClock(), CancellationToken.None);
        return new CleaningFixture(temp, journal);
    }

    public ActionEnvironment Environment(ISecureFileOps? fileOps = null) =>
        new(
            TestOs.StandardUser,
            new UserFolders(Temp.Combine("profile"), Local, Roaming),
            new SystemFolders(@"C:\Windows", @"C:\ProgramData"),
            new WindowsFileSystem(),
            Policy,
            fileOps ?? new SecureFileOps(),
            Quarantine,
            Processes,
            Clock);

    public AnalysisContext AnalysisContext(InMemoryRegistry? registry = null) =>
        new(new WindowsFileSystem(), registry ?? new InMemoryRegistry(), TestOs.Win11Pro24H2, Clock, TestOs.StandardUser);

    public string File(string relativePath, string content = "data", TimeSpan? age = null)
    {
        var path = Temp.CreateFile(relativePath, content);
        System.IO.File.SetLastWriteTimeUtc(path, (Clock.UtcNow - (age ?? TimeSpan.FromDays(10))).UtcDateTime);
        return path;
    }

    /// <summary>Analiz → bulguların tamamı seçili → Apply, Engine dağıtıcısının yaptığı sırayla.</summary>
    public async Task<(AnalysisResult Analysis, ApplyResult Result, ChangesetId Changeset)> AnalyzeAndApplyAsync(IMaintenanceAction action, IReadOnlyCollection<FindingId>? selection = null)
    {
        var analysis = await action.AnalyzeAsync(AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);
        var changeset = await Journal.BeginChangesetAsync(new ChangesetInfo(action.Descriptor.Id, analysis.Id, action.Descriptor.Scope, TestOs.StandardUser.Sid), CancellationToken.None);
        var plan = ApplyPlan.Create(action.Descriptor, analysis, selection ?? analysis.Findings.Select(static f => f.Id).ToList(), changeset, new ApplyOptions());
        var result = await action.ApplyAsync(plan, Journal, new Progress<ActionProgress>(), CancellationToken.None);
        await Journal.CompleteChangesetAsync(changeset, ChangesetOutcome.Completed, CancellationToken.None);
        return (analysis, result, changeset);
    }

    public RollbackService Rollback() =>
        new(Journal, new ChangeReverter(new InMemoryRegistry(), new RegistryWritePolicy(), new RegistryBackupStore(Temp.Combine("cs")), Quarantine, Policy, new FakeServiceManager(), new FakeScheduledTaskManager()), NullLogger<RollbackService>.Instance);

    public ValueTask DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Temp.Dispose();
        return ValueTask.CompletedTask;
    }
}
