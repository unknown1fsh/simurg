using SsayCare.Client.Shredding;

namespace SsayCare.Client.Tests;

public sealed class FileShredderTests
{
    private static readonly string[] ProtectedRoots = [@"C:\Windows", @"C:\Program Files", @"C:\ProgramData"];
    private readonly FakeShredFileSystem _files = new();

    [Fact]
    public void Three_passes_write_zeros_ones_and_random_then_truncate_rename_and_delete()
    {
        var file = _files.Add(@"C:\Users\u\secret.txt", length: FileShredder.ChunkSize + 10);

        var result = Shred(ShredMethod.ThreePass, @"C:\Users\u\secret.txt").Single();

        result.Outcome.Should().Be(ShredOutcome.Shredded);
        file.Passes.Should().HaveCount(3);
        file.Passes[0].Should().OnlyContain(static b => b == 0x00);
        file.Passes[1].Should().OnlyContain(static b => b == 0xFF);
        file.Passes[2].Should().HaveCount(FileShredder.ChunkSize + 10).And.Contain(static b => b != 0x00 && b != 0xFF);
        file.Log.Should().EndWith(["truncate", "flush", "rename", "delete", "dispose"]);
        file.RenamedTo.Should().MatchRegex("^[0-9a-f]{16}$");
    }

    [Fact]
    public void One_pass_writes_the_whole_file_once()
    {
        var file = _files.Add(@"D:\data\a.bin", length: 100);

        Shred(ShredMethod.OnePass, @"D:\data\a.bin").Single().Outcome.Should().Be(ShredOutcome.Shredded);

        file.Passes.Should().ContainSingle().Which.Should().HaveCount(100);
        file.Log.Count(static l => l == "flush").Should().Be(2, "once after the pass and once after truncating");
    }

    [Theory]
    [InlineData(@"relative\file.txt", ShredRefusal.NotAbsolute)]
    [InlineData(@"\\server\share\file.txt", ShredRefusal.NetworkPath)]
    [InlineData(@"\\?\C:\Users\u\file.txt", ShredRefusal.NetworkPath)]
    [InlineData(@"C:\Windows\System32\drivers\etc\hosts", ShredRefusal.Protected)]
    [InlineData(@"C:\Program Files\App\app.exe", ShredRefusal.Protected)]
    [InlineData(@"C:\Users\u\..\..\ProgramData\x.dat", ShredRefusal.Protected)]
    [InlineData(@"C:\Users\u\missing.txt", ShredRefusal.NotFound)]
    public void Unsafe_or_missing_paths_are_refused_before_opening(string path, ShredRefusal expected)
    {
        _files.Add(@"C:\Windows\System32\drivers\etc\hosts", 10);
        _files.Add(@"C:\Program Files\App\app.exe", 10);
        _files.Add(@"C:\ProgramData\x.dat", 10);

        var result = Shred(ShredMethod.OnePass, path).Single();

        result.Should().Be(new ShredFileResult(path, ShredOutcome.Refused, expected));
        _files.Opened.Should().BeEmpty();
    }

    [Theory]
    [InlineData(FileAttributes.Directory, ShredRefusal.Directory)]
    [InlineData(FileAttributes.ReparsePoint, ShredRefusal.ReparsePoint)]
    [InlineData(FileAttributes.Offline, ShredRefusal.CloudFile)]
    [InlineData((FileAttributes)0x00400000, ShredRefusal.CloudFile)]
    [InlineData((FileAttributes)0x00080000, ShredRefusal.CloudFile)]
    [InlineData(FileAttributes.System, ShredRefusal.Protected)]
    [InlineData(FileAttributes.Compressed, ShredRefusal.NotInPlace)]
    [InlineData(FileAttributes.SparseFile, ShredRefusal.NotInPlace)]
    [InlineData(FileAttributes.ReadOnly, ShredRefusal.ReadOnly)]
    public void Files_that_cannot_be_overwritten_in_place_are_refused_without_being_opened(FileAttributes attributes, ShredRefusal expected)
    {
        _files.Add(@"C:\Users\u\f.txt", 10, attributes);

        Shred(ShredMethod.OnePass, @"C:\Users\u\f.txt").Single().Refusal.Should().Be(expected);
        _files.Opened.Should().BeEmpty("a cloud placeholder must not be downloaded just to be refused");
    }

    [Fact]
    public void The_opened_handle_is_checked_again_so_a_swapped_path_is_not_written()
    {
        var file = _files.Add(@"C:\Users\u\f.txt", 10);
        file.FinalPath = @"C:\Windows\System32\config\SAM";

        Shred(ShredMethod.OnePass, @"C:\Users\u\f.txt").Single().Refusal.Should().Be(ShredRefusal.Protected);
        file.Passes.Should().BeEmpty();
        file.Log.Should().Equal("dispose");
    }

    [Fact]
    public void Hard_linked_files_are_refused_because_other_names_share_the_data()
    {
        var file = _files.Add(@"C:\Users\u\f.txt", 10);
        file.LinkCount = 2;

        Shred(ShredMethod.OnePass, @"C:\Users\u\f.txt").Single().Refusal.Should().Be(ShredRefusal.HardLinked);
        file.Passes.Should().BeEmpty();
    }

    [Fact]
    public void Open_errors_are_mapped_to_in_use_and_access_denied()
    {
        _files.Add(@"C:\Users\u\locked.txt", 10).OpenError = new IOException("locked", unchecked((int)0x80070020));
        _files.Add(@"C:\Users\u\denied.txt", 10).OpenError = new UnauthorizedAccessException();

        var results = Shred(ShredMethod.OnePass, @"C:\Users\u\locked.txt", @"C:\Users\u\denied.txt");

        results.Select(static r => r.Refusal).Should().Equal(ShredRefusal.InUse, ShredRefusal.AccessDenied);
    }

    [Fact]
    public void Cancelling_stops_before_deleting_and_skips_the_remaining_files()
    {
        using var cts = new CancellationTokenSource();
        var first = _files.Add(@"C:\Users\u\a.bin", FileShredder.ChunkSize * 3);
        first.OnWrite = cts.Cancel;
        _files.Add(@"C:\Users\u\b.bin", 10);

        var results = new FileShredder(_files, ProtectedRoots).Shred([@"C:\Users\u\a.bin", @"C:\Users\u\b.bin"], ShredMethod.OnePass, null, cts.Token);

        results.Select(static r => r.Outcome).Should().Equal(ShredOutcome.Cancelled, ShredOutcome.Cancelled);
        first.Log.Should().NotContain("delete");
        _files.Opened.Should().ContainSingle();
    }

    [Fact]
    public void Progress_is_reported_per_pass()
    {
        _files.Add(@"C:\Users\u\a.bin", 10);
        var reports = new List<ShredProgress>();

        new FileShredder(_files, ProtectedRoots).Shred([@"C:\Users\u\a.bin"], ShredMethod.ThreePass, new SyncProgress<ShredProgress>(reports.Add), CancellationToken.None);

        reports.Select(static r => r.Pass).Should().Equal(1, 2, 3);
        reports.Should().OnlyContain(static r => r.PassCount == 3 && r.FileCount == 1);
    }

    [Fact]
    public void The_windows_implementation_shreds_a_file_it_owns()
    {
        // Yalnızca testin kendi oluşturduğu geçici dosyaya dokunur: sistem durumunu değiştirmez.
        var directory = Directory.CreateTempSubdirectory("ssaycare-shred-");
        try
        {
            var path = Path.Combine(directory.FullName, "secret.txt");
            File.WriteAllText(path, "top secret");

            var result = new FileShredder(new WindowsShredFileSystem(), FileShredder.DefaultProtectedRoots())
                .Shred([path], ShredMethod.OnePass, null, CancellationToken.None)
                .Single();

            result.Should().Be(new ShredFileResult(path, ShredOutcome.Shredded));
            directory.EnumerateFileSystemInfos().Should().BeEmpty("the renamed file is deleted when its handle closes");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private IReadOnlyList<ShredFileResult> Shred(ShredMethod method, params string[] paths) =>
        new FileShredder(_files, ProtectedRoots).Shred(paths, method, null, CancellationToken.None);

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}

internal sealed class FakeShredFileSystem : IShredFileSystem
{
    private readonly Dictionary<string, FakeShredFile> _files = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Opened { get; } = [];

    public FakeShredFile Add(string path, long length, FileAttributes attributes = FileAttributes.Normal)
    {
        var file = new FakeShredFile { FinalPath = path, Length = length, Attributes = attributes };
        _files[path] = file;
        return file;
    }

    public FileAttributes? GetAttributes(string path) => _files.TryGetValue(path, out var f) ? f.Attributes : null;

    public IShredTarget Open(string path)
    {
        var file = _files[path];
        if (file.OpenError is { } error)
        {
            throw error;
        }

        Opened.Add(path);
        return file;
    }
}

internal sealed class FakeShredFile : IShredTarget
{
    private byte[]? _current;

    public string FinalPath { get; set; } = string.Empty;

    public FileAttributes Attributes { get; set; }

    public uint LinkCount { get; set; } = 1;

    public long Length { get; set; }

    public Exception? OpenError { get; set; }

    public Action? OnWrite { get; set; }

    public List<byte[]> Passes { get; } = [];

    public List<string> Log { get; } = [];

    public string? RenamedTo { get; private set; }

    public void Write(ReadOnlySpan<byte> data, long offset)
    {
        _current ??= new byte[Length];
        data.CopyTo(_current.AsSpan((int)offset));
        OnWrite?.Invoke();
    }

    public void Flush()
    {
        Log.Add("flush");
        if (_current is not null)
        {
            Passes.Add(_current);
            _current = null;
        }
    }

    public void Truncate() => Log.Add("truncate");

    public void Rename(string newName)
    {
        Log.Add("rename");
        RenamedTo = newName;
    }

    public void DeleteOnClose() => Log.Add("delete");

    public void Dispose() => Log.Add("dispose");
}
