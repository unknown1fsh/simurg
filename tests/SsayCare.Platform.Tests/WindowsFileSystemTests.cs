using SsayCare.Platform.FileSystem;
using SsayCare.Testing;

namespace SsayCare.Platform.Tests;

public sealed class WindowsFileSystemTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly WindowsFileSystem _fs = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Lists_one_level_and_reports_reparse_points_without_entering()
    {
        _temp.CreateFile(@"target\secret.txt");
        _temp.CreateFile(@"root\a.tmp");
        Junctions.Create(_temp.Combine("root", "link"), _temp.Combine("target"));

        var entries = _fs.EnumerateEntries(_temp.Combine("root")).ToList();

        entries.Should().HaveCount(2);
        entries.Single(e => e.FullPath.EndsWith("link", StringComparison.Ordinal)).IsReparsePoint.Should().BeTrue();
        _fs.EnumerateEntries(_temp.Combine("root", "link")).Should().BeEmpty();
    }

    [Fact]
    public void Missing_entry_is_null() => _fs.GetEntry(_temp.Combine("nope")).Should().BeNull();

    [Fact]
    public void File_entry_has_length()
    {
        var file = _temp.CreateFile("a.txt", "12345");

        _fs.GetEntry(file)!.Length.Should().Be(5);
    }
}
