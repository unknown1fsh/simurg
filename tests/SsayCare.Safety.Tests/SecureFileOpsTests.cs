using SsayCare.Core.Ports;
using SsayCare.Core.Safety;
using SsayCare.Platform.FileSystem;
using SsayCare.Safety.Paths;
using SsayCare.Testing;

namespace SsayCare.Safety.Tests;

public sealed class SecureFileOpsTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly SecureFileOps _ops = new();
    private readonly PathAuthorization _authz;
    private readonly string _allowed;
    private readonly string _outside;

    public SecureFileOpsTests()
    {
        _allowed = _temp.Combine("allowed");
        _outside = _temp.Combine("victim");
        Directory.CreateDirectory(_allowed);
        Directory.CreateDirectory(_outside);
        var policy = new PathPolicy(new ProtectedLocations([], [], @"C:\Windows", [@"C:\Windows\Temp"], []));
        _authz = new PathAuthorization(policy, [_allowed]);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Deletes_regular_file_inside_root()
    {
        var file = _temp.CreateFile(@"allowed\a.tmp");

        _ops.DeleteFile(file, _authz).Status.Should().Be(FileOpStatus.Success);
        File.Exists(file).Should().BeFalse();
    }

    [Fact]
    public void Deletes_read_only_file()
    {
        var file = _temp.CreateFile(@"allowed\ro.tmp");
        File.SetAttributes(file, FileAttributes.ReadOnly);

        _ops.DeleteFile(file, _authz).Status.Should().Be(FileOpStatus.Success);
    }

    [Fact]
    public void File_outside_root_is_untouched()
    {
        var file = _temp.CreateFile(@"victim\keep.txt");

        _ops.DeleteFile(file, _authz).Status.Should().Be(FileOpStatus.DeniedByPolicy);
        File.Exists(file).Should().BeTrue();
    }

    [Fact]
    public void Junction_IsNeverFollowed_when_it_is_an_intermediate_directory()
    {
        // Saldırı: izinli kök içine kurbana işaret eden junction konur; motor "allowed\link\keep.txt"i siler sanır.
        var victim = _temp.CreateFile(@"victim\keep.txt");
        Junctions.Create(Path.Combine(_allowed, "link"), _outside);

        var result = _ops.DeleteFile(Path.Combine(_allowed, "link", "keep.txt"), _authz);

        result.Status.Should().Be(FileOpStatus.DeniedByPolicy);
        File.Exists(victim).Should().BeTrue();
    }

    [Fact]
    public void Junction_itself_is_reported_not_deleted()
    {
        var victim = _temp.CreateFile(@"victim\keep.txt");
        var link = Path.Combine(_allowed, "link");
        Junctions.Create(link, _outside);

        _ops.DeleteEmptyDirectory(link, _authz).Status.Should().Be(FileOpStatus.ReparsePoint);
        _ops.DeleteFile(link, _authz).Status.Should().Be(FileOpStatus.ReparsePoint);

        Directory.Exists(link).Should().BeTrue();
        File.Exists(victim).Should().BeTrue();
    }

    [Fact]
    public void LockedFile_IsSkippedAndReported()
    {
        var file = _temp.CreateFile(@"allowed\locked.tmp");
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);

        _ops.DeleteFile(file, _authz).Status.Should().Be(FileOpStatus.Locked);
        File.Exists(file).Should().BeTrue();
    }

    [Fact]
    public void Missing_file_is_reported() =>
        _ops.DeleteFile(Path.Combine(_allowed, "nope.tmp"), _authz).Status.Should().Be(FileOpStatus.NotFound);

    [Fact]
    public void Directory_passed_as_file_is_rejected()
    {
        Directory.CreateDirectory(Path.Combine(_allowed, "dir"));

        _ops.DeleteFile(Path.Combine(_allowed, "dir"), _authz).Status.Should().Be(FileOpStatus.Failed);
    }

    [Fact]
    public void Empty_directory_is_deleted_non_empty_is_not()
    {
        var empty = Path.Combine(_allowed, "empty");
        Directory.CreateDirectory(empty);
        _temp.CreateFile(@"allowed\full\a.tmp");

        _ops.DeleteEmptyDirectory(empty, _authz).Status.Should().Be(FileOpStatus.Success);
        _ops.DeleteEmptyDirectory(Path.Combine(_allowed, "full"), _authz).Succeeded.Should().BeFalse();
        Directory.Exists(Path.Combine(_allowed, "full")).Should().BeTrue();
    }

    [Fact]
    public void Move_never_overwrites_destination()
    {
        var source = _temp.CreateFile(@"allowed\a.tmp", "source");
        var destination = _temp.CreateFile(@"store\a.bin", "existing");

        _ops.MoveFile(source, destination, _authz).Status.Should().Be(FileOpStatus.DestinationExists);
        File.ReadAllText(destination).Should().Be("existing");
        File.Exists(source).Should().BeTrue();
    }

    [Fact]
    public void Move_succeeds_to_new_destination()
    {
        var source = _temp.CreateFile(@"allowed\a.tmp", "payload");
        Directory.CreateDirectory(_temp.Combine("store"));
        var destination = _temp.Combine("store", "a.bin");

        _ops.MoveFile(source, destination, _authz).Status.Should().Be(FileOpStatus.Success);
        File.ReadAllText(destination).Should().Be("payload");
    }

    [Fact]
    public void MoveOwnedFileInto_restores_into_verified_directory()
    {
        var owned = _temp.CreateFile(@"store\item.bin", "payload");
        Directory.CreateDirectory(Path.Combine(_allowed, "orig"));

        var result = _ops.MoveOwnedFileInto(owned, Path.Combine(_allowed, "orig"), "a.tmp", _authz);

        result.Status.Should().Be(FileOpStatus.Success, because: $"{result.Win32Error} {result.Detail}");
        File.ReadAllText(Path.Combine(_allowed, "orig", "a.tmp")).Should().Be("payload");
    }

    [Fact]
    public void MoveOwnedFileInto_refuses_directory_swapped_for_junction()
    {
        // Saldırı: orijinal üst dizin, korumalı bir dizine işaret eden junction ile değiştirilir.
        var owned = _temp.CreateFile(@"store\item.bin", "payload");
        Junctions.Create(Path.Combine(_allowed, "orig"), _outside);

        var result = _ops.MoveOwnedFileInto(owned, Path.Combine(_allowed, "orig"), "planted.dll", _authz);

        result.Succeeded.Should().BeFalse();
        File.Exists(Path.Combine(_outside, "planted.dll")).Should().BeFalse();
        File.Exists(owned).Should().BeTrue();
    }

    [Fact]
    public void MoveOwnedFileInto_refuses_intermediate_junction()
    {
        var owned = _temp.CreateFile(@"store\item.bin", "payload");
        Directory.CreateDirectory(Path.Combine(_outside, "deep"));
        Junctions.Create(Path.Combine(_allowed, "link"), _outside);

        var result = _ops.MoveOwnedFileInto(owned, Path.Combine(_allowed, "link", "deep"), "planted.dll", _authz);

        result.Status.Should().Be(FileOpStatus.DeniedByPolicy);
        File.Exists(Path.Combine(_outside, "deep", "planted.dll")).Should().BeFalse();
    }

    [Theory]
    [InlineData("..")]
    [InlineData(@"sub\x")]
    [InlineData("x:stream")]
    public void MoveOwnedFileInto_rejects_non_leaf_names(string name)
    {
        var owned = _temp.CreateFile(@"store\item.bin");

        _ops.MoveOwnedFileInto(owned, _allowed, name, _authz).Succeeded.Should().BeFalse();
    }
}

public sealed class DirectoryHandleAssumptionTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// MoveOwnedFileInto'nun dayand��� NTFS davran���: FILE_SHARE_DELETE olmadan a��k bir dizin handle'� varken
    /// o dizin ve �st dizinleri yeniden adland�r�lamaz.
    /// </summary>
    [Fact]
    public void Open_directory_handle_without_share_delete_pins_directory_and_ancestors()
    {
        var deep = _temp.Combine("a", "b");
        Directory.CreateDirectory(deep);

        using var handle = SecureFileOps.OpenDirectoryPinned(deep);
        handle.Should().NotBeNull();

        var renameSelf = () => Directory.Move(deep, _temp.Combine("a", "c"));
        var renameParent = () => Directory.Move(_temp.Combine("a"), _temp.Combine("z"));

        renameSelf.Should().Throw<IOException>();
        renameParent.Should().Throw<IOException>();
    }
}
