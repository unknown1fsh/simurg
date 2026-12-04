using Microsoft.Extensions.Logging.Abstractions;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Core.Safety;
using SsayCare.Platform.FileSystem;
using SsayCare.Safety.Journal;
using SsayCare.Safety.Paths;
using SsayCare.Safety.Quarantine;
using SsayCare.Safety.RegistryBackup;
using SsayCare.Safety.Rollback;
using SsayCare.Testing;

namespace SsayCare.Modules.Optimization.Tests;

/// <summary>
/// Bellek içi registry ve sahte sistem denetimleri; gerçek journal ve gerçek RollbackService. Analiz ve uygulama aynı
/// registry durumunu görür (Engine'de ikisi de çağıranın SID'ine çözülen gerçek registry'dir).
/// </summary>
public sealed class OptimizationFixture : IAsyncDisposable
{
    private OptimizationFixture(TempDirectory temp, SqliteChangeJournal journal)
    {
        Temp = temp;
        Journal = journal;
        Local = temp.Combine("profile", "AppData", "Local");
        Roaming = temp.Combine("profile", "AppData", "Roaming");
        Directory.CreateDirectory(Local);
        Directory.CreateDirectory(Roaming);
        Policy = new PathPolicy(new ProtectedLocations([temp.Combine("store")], [], @"C:\Windows", [@"C:\Windows\Temp"], []));
        Quarantine = new QuarantineStore(new SecureFileOps(), new QuarantineOptions(temp.Combine("store"), ".q", TimeSpan.FromDays(7), false), Clock);

        // Gerçek sistemde her zaman var olan üst anahtarlar.
        foreach (var root in new[] { RegistryRoot.CurrentUser, RegistryRoot.LocalMachine })
        {
            Controls.Registry.CreateKey(new RegistryKeyPath(root, @"Software\Microsoft\Windows\CurrentVersion\Explorer"));
            Controls.Registry.CreateKey(new RegistryKeyPath(root, @"Software\Policies\Microsoft\Windows"));
            Controls.Registry.CreateKey(new RegistryKeyPath(root, @"Software\Classes\CLSID"));
        }
    }

    public TempDirectory Temp { get; }

    public SqliteChangeJournal Journal { get; }

    public FakeClock Clock { get; } = new(DateTimeOffset.UtcNow);

    public FakeSystemControls Controls { get; } = new();

    public InMemoryRegistry Registry => Controls.Registry;

    public InMemoryFileSystem Files { get; } = new();

    public OsInfo Os { get; set; } = TestOs.Win11Pro24H2;

    public string Local { get; }

    public string Roaming { get; }

    public PathPolicy Policy { get; }

    public QuarantineStore Quarantine { get; }

    public static async Task<OptimizationFixture> CreateAsync()
    {
        var temp = new TempDirectory();
        var journal = await SqliteChangeJournal.OpenAsync(temp.Combine("journal.db"), new FakeClock(), CancellationToken.None);
        return new OptimizationFixture(temp, journal);
    }

    public ActionEnvironment Environment(RecordingFileOps? fileOps = null) =>
        new(
            TestOs.Admin,
            new UserFolders(Temp.Combine("profile"), Local, Roaming),
            new SystemFolders(@"C:\Windows", @"C:\ProgramData"),
            Files,
            Policy,
            fileOps ?? new RecordingFileOps(),
            Quarantine,
            new FakeProcessQuery(),
            Clock,
            Controls.Build(new RegistryWritePolicy()));

    public AnalysisContext AnalysisContext() => new(Files, Registry, Os, Clock, TestOs.Admin);

    public IMaintenanceAction Create(string id) =>
        OptimizationModule.Providers.Single(p => p.Descriptor.Id.Value == id).Create(Environment());

    public async Task<(AnalysisResult Analysis, ApplyResult Result, ChangesetId Changeset)> AnalyzeAndApplyAsync(IMaintenanceAction action, IReadOnlyCollection<FindingId>? selection = null)
    {
        var analysis = await action.AnalyzeAsync(AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);
        var changeset = await Journal.BeginChangesetAsync(new ChangesetInfo(action.Descriptor.Id, analysis.Id, action.Descriptor.Scope, TestOs.Admin.Sid), CancellationToken.None);
        var plan = ApplyPlan.Create(action.Descriptor, analysis, selection ?? analysis.Findings.Select(static f => f.Id).ToList(), changeset, new ApplyOptions(AcknowledgeIrreversible: true));
        var result = await action.ApplyAsync(plan, Journal, new Progress<ActionProgress>(), CancellationToken.None);
        await Journal.CompleteChangesetAsync(changeset, ChangesetOutcome.Completed, CancellationToken.None);
        return (analysis, result, changeset);
    }

    public RollbackService Rollback() =>
        new(Journal, new ChangeReverter(Registry, new RegistryWritePolicy(), new RegistryBackupStore(Temp.Combine("cs")), Quarantine, Policy, Controls.Services, new FakeScheduledTaskManager()), NullLogger<RollbackService>.Instance);

    public void SetString(RegistryRoot root, string key, string name, string value) =>
        Registry.SetValue(new RegistryValuePath(new RegistryKeyPath(root, key), name), RegistryValue.FromString(value));

    public RegistryValue? Get(RegistryRoot root, string key, string name) =>
        Registry.GetValue(new RegistryValuePath(new RegistryKeyPath(root, key), name));

    public ValueTask DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Temp.Dispose();
        return ValueTask.CompletedTask;
    }
}
