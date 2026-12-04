using Microsoft.Extensions.Logging.Abstractions;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Ports;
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

namespace SsayCare.Safety.Tests;

/// <summary>"Apply → Rollback → sistem Apply öncesine eşit" sözleşmesi, güvenlik katmanı bileşenleriyle uçtan uca.</summary>
public sealed class RollbackServiceTests : IDisposable
{
    private static readonly RegistryKeyPath Key = new(RegistryRoot.CurrentUser, @"Software\Vendor\App");

    private readonly TempDirectory _temp = new();
    private readonly FakeClock _clock = new();
    private readonly InMemoryRegistry _registry = new();
    private readonly FakeServiceManager _services = new();
    private readonly FakeScheduledTaskManager _tasks = new();
    private readonly PathPolicy _policy;
    private readonly QuarantineStore _quarantine;
    private readonly RegistryBackupStore _backups;
    private readonly string _allowed;

    public RollbackServiceTests()
    {
        _allowed = _temp.Combine("allowed");
        Directory.CreateDirectory(_allowed);
        _policy = new PathPolicy(new ProtectedLocations([_temp.Combine("store")], [], @"C:\Windows", [@"C:\Windows\Temp"], []));
        _quarantine = new QuarantineStore(new SecureFileOps(), new QuarantineOptions(_temp.Combine("store"), ".q", TimeSpan.FromDays(7), false), _clock);
        _backups = new RegistryBackupStore(_temp.Combine("changesets"));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    [Fact]
    public async Task Apply_then_rollback_restores_initial_state()
    {
        _registry.SetValue(new RegistryValuePath(Key, "keep"), RegistryValue.FromDWord(1));
        _registry.SetValue(new RegistryValuePath(Key, "remove"), RegistryValue.FromString("x"));
        _registry.SetValue(new RegistryValuePath(Key.Child("Tree").Child("Leaf"), "v"), RegistryValue.FromBinary([1, 2]));
        _services.Services["SysMain"] = ServiceStartType.Automatic;
        _tasks.Tasks[@"\Vendor\Updater"] = true;
        var file = _temp.CreateFile(@"allowed\cache\a.bin", "payload");
        var registryBefore = _registry.Snapshot();

        var journal = await SqliteChangeJournal.OpenAsync(_temp.Combine("journal.db"), _clock, CancellationToken.None);
        var cs = await journal.BeginChangesetAsync(new ChangesetInfo(new ActionId("test.sample.action"), AnalysisId.New(), ActionScope.CurrentUser, "S-1-5-21-1"), CancellationToken.None);

        // --- Apply: her değişiklik önce journal'a (write-ahead) ---
        await Apply(journal, cs, new RegistryValueSet(new RegistryValuePath(Key, "keep"), RegistryValue.FromDWord(1), RegistryValue.FromDWord(0)),
            () => _registry.SetValue(new RegistryValuePath(Key, "keep"), RegistryValue.FromDWord(0)));
        await Apply(journal, cs, new RegistryValueSet(new RegistryValuePath(Key, "added"), null, RegistryValue.FromDWord(9)),
            () => _registry.SetValue(new RegistryValuePath(Key, "added"), RegistryValue.FromDWord(9)));
        await Apply(journal, cs, new RegistryValueDeleted(new RegistryValuePath(Key, "remove"), RegistryValue.FromString("x")),
            () => _registry.DeleteValue(new RegistryValuePath(Key, "remove")));

        var snapshot = RegistrySnapshotter.Capture(_registry, Key.Child("Tree"));
        var (snapshotFile, regFile) = await _backups.SaveAsync(cs, snapshot, CancellationToken.None);
        await Apply(journal, cs, new RegistryKeyDeleted(Key.Child("Tree"), snapshotFile, regFile), () => _registry.DeleteKeyTree(Key.Child("Tree")));

        await Apply(journal, cs, new ServiceStartTypeChanged("SysMain", ServiceStartType.Automatic, ServiceStartType.Manual),
            () => _services.SetStartType("SysMain", ServiceStartType.Manual));
        await Apply(journal, cs, new ScheduledTaskStateChanged(@"\Vendor\Updater", true, false), () => _tasks.SetEnabled(@"\Vendor\Updater", false));

        var authz = new PathAuthorization(_policy, [_allowed]);
        var plan = _quarantine.Plan(cs, file, authz).Plan!;
        await using (var change = await journal.PrepareAsync(cs, new FileQuarantined(plan.OriginalPath, plan.QuarantinePath, plan.Size), CancellationToken.None))
        {
            (await _quarantine.ExecuteAsync(plan, authz, CancellationToken.None)).Operation.Succeeded.Should().BeTrue();
            await change.CommitAsync(CancellationToken.None);
        }

        await journal.CompleteChangesetAsync(cs, ChangesetOutcome.Completed, CancellationToken.None);
        _registry.Snapshot().Should().NotBeEquivalentTo(registryBefore);
        File.Exists(file).Should().BeFalse();

        // --- Rollback ---
        var reverter = new ChangeReverter(_registry, new RegistryWritePolicy(), _backups, _quarantine, _policy, _services, _tasks);
        var result = await new RollbackService(journal, reverter, NullLogger<RollbackService>.Instance).RollbackAsync(cs, null, CancellationToken.None);

        result.Failed.Should().Be(0, because: string.Join("; ", result.Errors));
        result.RolledBack.Should().Be(7);
        _registry.Snapshot().Should().BeEquivalentTo(registryBefore);
        _services.Services["SysMain"].Should().Be(ServiceStartType.Automatic);
        _tasks.Tasks[@"\Vendor\Updater"].Should().BeTrue();
        File.ReadAllText(file).Should().Be("payload");
        (await journal.GetChangesetAsync(cs, CancellationToken.None))!.Outcome.Should().Be(ChangesetOutcome.RolledBack);
        (await journal.GetEntriesAsync(cs, CancellationToken.None)).Should().OnlyContain(e => e.State == ChangeState.RolledBack);
    }

    [Fact]
    public async Task Irreversible_and_failed_steps_yield_partial_rollback()
    {
        var journal = await SqliteChangeJournal.OpenAsync(_temp.Combine("journal.db"), _clock, CancellationToken.None);
        var cs = await journal.BeginChangesetAsync(new ChangesetInfo(new ActionId("test.sample.action"), AnalysisId.New(), ActionScope.Machine, "S-1-5-18"), CancellationToken.None);
        await Apply(journal, cs, new FileDeleted(@"C:\t\a.tmp", 1), () => { });
        await Apply(journal, cs, new RegistryValueSet(
            new RegistryValuePath(new RegistryKeyPath(RegistryRoot.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows Defender"), "x"), null, RegistryValue.FromDWord(1)), () => { });
        await journal.CompleteChangesetAsync(cs, ChangesetOutcome.Completed, CancellationToken.None);

        var reverter = new ChangeReverter(_registry, new RegistryWritePolicy(), _backups, _quarantine, _policy, _services, _tasks);
        var result = await new RollbackService(journal, reverter, NullLogger<RollbackService>.Instance).RollbackAsync(cs, null, CancellationToken.None);

        result.NotReversible.Should().Be(1);
        result.Failed.Should().Be(1, because: "geri almada da registry yazma politikası uygulanır");
        (await journal.GetChangesetAsync(cs, CancellationToken.None))!.Outcome.Should().Be(ChangesetOutcome.PartiallyRolledBack);
    }

    private static async Task Apply(IChangeJournal journal, ChangesetId cs, ChangeRecord record, Action change)
    {
        await using var prepared = await journal.PrepareAsync(cs, record, CancellationToken.None);
        change();
        await prepared.CommitAsync(CancellationToken.None);
    }
}
