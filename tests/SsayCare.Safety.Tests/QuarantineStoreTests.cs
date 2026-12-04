using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Safety;
using SsayCare.Platform.FileSystem;
using SsayCare.Safety.Paths;
using SsayCare.Safety.Quarantine;
using SsayCare.Testing;

namespace SsayCare.Safety.Tests;

public sealed class QuarantineStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FakeClock _clock = new();
    private readonly QuarantineStore _store;
    private readonly PathAuthorization _authz;
    private readonly string _allowed;

    public QuarantineStoreTests()
    {
        _allowed = _temp.Combine("allowed");
        Directory.CreateDirectory(_allowed);
        var policy = new PathPolicy(new ProtectedLocations([_temp.Combine("store")], [], @"C:\Windows", [@"C:\Windows\Temp"], []));
        _authz = new PathAuthorization(policy, [_allowed]);
        _store = new QuarantineStore(new SecureFileOps(), new QuarantineOptions(_temp.Combine("store"), ".q", TimeSpan.FromDays(7), ApplyAccessControl: false), _clock);
    }

    public void Dispose() => _temp.Dispose();

    private async Task<QuarantineManifest> QuarantineAsync(string file)
    {
        var plan = _store.Plan(ChangesetId.New(), file, _authz);
        plan.Plan.Should().NotBeNull();
        var result = await _store.ExecuteAsync(plan.Plan!, _authz, CancellationToken.None);
        result.Operation.Status.Should().Be(FileOpStatus.Success);
        return result.Manifest!;
    }

    [Fact]
    public async Task Quarantine_moves_file_and_writes_manifest()
    {
        var file = _temp.CreateFile(@"allowed\a.log", "payload");

        var manifest = await QuarantineAsync(file);

        File.Exists(file).Should().BeFalse();
        File.ReadAllText(manifest.QuarantinePath).Should().Be("payload");
        manifest.Sha256.Should().HaveLength(64);
        manifest.Size.Should().Be(7);
        (await _store.FindManifestAsync(manifest.QuarantinePath, CancellationToken.None)).Should().Be(manifest);
    }

    [Fact]
    public void Plan_refuses_paths_outside_policy()
    {
        var file = _temp.CreateFile(@"elsewhere\a.log");

        _store.Plan(ChangesetId.New(), file, _authz).Failure!.Status.Should().Be(FileOpStatus.DeniedByPolicy);
    }

    [Fact]
    public async Task Restore_puts_file_back()
    {
        var file = _temp.CreateFile(@"allowed\sub\a.log", "payload");
        var manifest = await QuarantineAsync(file);

        (await _store.RestoreAsync(manifest, _authz, CancellationToken.None)).Should().Be(QuarantineRestoreStatus.Restored);

        File.ReadAllText(file).Should().Be("payload");
        File.Exists(manifest.QuarantinePath).Should().BeFalse();
    }

    [Fact]
    public async Task Restore_never_overwrites_a_new_file()
    {
        var file = _temp.CreateFile(@"allowed\a.log", "old");
        var manifest = await QuarantineAsync(file);
        File.WriteAllText(file, "new");

        (await _store.RestoreAsync(manifest, _authz, CancellationToken.None)).Should().Be(QuarantineRestoreStatus.OriginalPathOccupied);
        File.ReadAllText(file).Should().Be("new");
    }

    [Fact]
    public async Task Restore_detects_tampering()
    {
        var manifest = await QuarantineAsync(_temp.CreateFile(@"allowed\a.log", "payload"));
        File.WriteAllText(manifest.QuarantinePath, "tampered");

        (await _store.RestoreAsync(manifest, _authz, CancellationToken.None)).Should().Be(QuarantineRestoreStatus.IntegrityMismatch);
    }

    [Fact]
    public async Task Restore_reports_missing_parent()
    {
        var file = _temp.CreateFile(@"allowed\gone\a.log");
        var manifest = await QuarantineAsync(file);
        Directory.Delete(_temp.Combine("allowed", "gone"));

        (await _store.RestoreAsync(manifest, _authz, CancellationToken.None)).Should().Be(QuarantineRestoreStatus.OriginalLocationMissing);
    }

    [Fact]
    public async Task Purge_removes_only_expired_items()
    {
        var old = await QuarantineAsync(_temp.CreateFile(@"allowed\old.log"));
        _clock.Advance(TimeSpan.FromDays(6));
        var fresh = await QuarantineAsync(_temp.CreateFile(@"allowed\fresh.log"));
        _clock.Advance(TimeSpan.FromDays(2));

        var purged = await _store.PurgeExpiredAsync(CancellationToken.None);

        purged.Should().ContainSingle().Which.OriginalPath.Should().Be(old.OriginalPath);
        File.Exists(old.QuarantinePath).Should().BeFalse();
        File.Exists(fresh.QuarantinePath).Should().BeTrue();
    }
}
