using SsayCare.Client.Duplicates;
using SsayCare.Client.FileSweep;
using SsayCare.Testing;

namespace SsayCare.Client.Tests;

/// <summary>Gerçek dosyalar geçici dizinde; Geri Dönüşüm Kutusu ve kısayol okuyucu sahtedir.</summary>
public sealed class FileSweeperTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FakeBin _bin = new();
    private readonly Dictionary<string, string> _links = new(StringComparer.OrdinalIgnoreCase);

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Protected_folders_cannot_be_chosen_and_are_not_entered()
    {
        _temp.CreateFile(@"scan\protected\big.bin", new string('x', 100));
        var open = _temp.CreateFile(@"scan\open\big.bin", new string('x', 100));
        var sweeper = Sweeper(_temp.Combine("scan", "protected"));

        sweeper.IsAllowedRoot(_temp.Combine("scan", "protected", "sub")).Should().BeFalse();
        sweeper.IsAllowedRoot(_temp.Combine("scan", "protected-not")).Should().BeTrue();
        Scan(sweeper, SweepMode.LargeFiles, minimum: 50).Select(static i => i.Path).Should().Equal(open);
    }

    [Fact]
    public void Junctions_are_not_followed_and_a_tree_with_one_is_not_empty()
    {
        _temp.CreateFile(@"outside\big.bin", new string('x', 100));
        Directory.CreateDirectory(_temp.Combine("scan", "holder"));
        Junctions.Create(_temp.Combine("scan", "holder", "link"), _temp.Combine("outside"));

        Scan(Sweeper(), SweepMode.LargeFiles, minimum: 1).Should().BeEmpty();
        Scan(Sweeper(), SweepMode.EmptyFolders).Should().BeEmpty();
    }

    [Fact]
    public void Only_old_files_of_temporary_types_are_junk()
    {
        var old = _temp.CreateFile(@"scan\old.tmp");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-30));
        _temp.CreateFile(@"scan\new.tmp");
        File.SetLastWriteTimeUtc(_temp.CreateFile(@"scan\backup.bak"), DateTime.UtcNow.AddDays(-30));

        Scan(Sweeper(), SweepMode.JunkFiles).Select(static i => i.Path).Should().Equal(old);
    }

    [Fact]
    public void The_topmost_empty_folder_is_listed_and_hidden_or_dotted_content_is_kept()
    {
        Directory.CreateDirectory(_temp.Combine("scan", "empty", "inner"));
        Directory.CreateDirectory(_temp.Combine("scan", "repo", ".git"));
        File.SetAttributes(_temp.CreateFile(@"scan\hidden-file\desktop.ini"), FileAttributes.Hidden | FileAttributes.System);

        Scan(Sweeper(), SweepMode.EmptyFolders).Select(static i => i.Path).Should().Equal(_temp.Combine("scan", "empty"));
    }

    [Fact]
    public void A_shortcut_is_broken_only_when_its_target_is_provably_missing()
    {
        var target = _temp.CreateFile(@"apps\live.exe");
        var gone = Path.Combine(Path.GetDirectoryName(target)!, "gone.exe");
        var broken = Link("broken", gone);
        Link("live", target);
        Link("network", @"\\server\share\app.exe");
        Link("store", @"C:\Program Files\WindowsApps\x\app.exe");
        Link("windows", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "no-such-file.exe"));
        _temp.CreateFile(@"scan\unreadable.lnk");

        var item = Scan(Sweeper(), SweepMode.BrokenShortcuts).Should().ContainSingle().Subject;

        item.Path.Should().Be(broken);
        item.Detail.Should().Be(gone);

        File.WriteAllText(gone, "back");
        Sweeper().Remove(item, SweepMode.BrokenShortcuts).Should().Be(RemoveOutcome.Changed, "the target came back");
        _bin.Recycled.Should().BeEmpty();
    }

    [Theory]
    [InlineData("port", 2)]
    [InlineData("*.iso", 1)]
    [InlineData("  ", 0)]
    public void Names_match_as_text_or_wildcard(string name, int expected)
    {
        _temp.CreateFile(@"scan\Report.txt");
        _temp.CreateFile(@"scan\portable.iso");

        Sweeper().Scan(new SweepQuery(SweepMode.ByName, [_temp.Combine("scan")], Name: name), null, CancellationToken.None).Should().HaveCount(expected);
    }

    [Fact]
    public void Items_changed_after_the_scan_are_left_alone()
    {
        var file = _temp.CreateFile(@"scan\a.bin", "12345");
        Directory.CreateDirectory(_temp.Combine("scan", "empty"));
        var sweeper = Sweeper();
        var large = Scan(sweeper, SweepMode.LargeFiles, minimum: 1).Single();
        var folder = Scan(sweeper, SweepMode.EmptyFolders).Single();

        _temp.CreateFile(@"scan\empty\new.txt");
        File.AppendAllText(file, "6");

        sweeper.Remove(large, SweepMode.LargeFiles).Should().Be(RemoveOutcome.Changed);
        sweeper.Remove(folder, SweepMode.EmptyFolders).Should().Be(RemoveOutcome.Changed);
        _bin.Recycled.Should().BeEmpty();

        var fresh = Scan(sweeper, SweepMode.LargeFiles, minimum: 6).Single();
        sweeper.Remove(fresh, SweepMode.LargeFiles).Should().Be(RemoveOutcome.Recycled);
        _bin.Recycled.Should().Equal(file);
    }

    [Fact]
    public void A_real_shortcut_is_read_without_changing_it()
    {
        // Windows'un kendi kabuğuyla üretilen kısayol: IShellLink tanımının vtable sırası gerçek nesneyle doğrulanır.
        var target = _temp.CreateFile(@"apps\ölçü ğış.exe");
        var link = _temp.Combine("test.lnk");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic shortcut = shell.CreateShortcut(link);
        shortcut.TargetPath = target;
        shortcut.Save();
        var before = File.ReadAllBytes(link);

        ShellLink.TryGetTarget(link).Should().Be(target);
        ShellLink.TryGetTarget(_temp.CreateFile("not-a-link.lnk")).Should().BeNull();
        File.ReadAllBytes(link).Should().Equal(before);
    }

    private FileSweeper Sweeper(params string[] protectedFolders) =>
        new(protectedFolders, path => _links.GetValueOrDefault(path), _bin, TimeProvider.System);

    private IReadOnlyList<SweepItem> Scan(FileSweeper sweeper, SweepMode mode, long minimum = 0) =>
        sweeper.Scan(new SweepQuery(mode, [_temp.Combine("scan")], minimum), null, CancellationToken.None);

    private string Link(string name, string target)
    {
        var path = _temp.CreateFile($@"scan\{name}.lnk");
        _links[path] = target;
        return path;
    }

    private sealed class FakeBin : IRecycleBin
    {
        public List<string> Recycled { get; } = [];

        public bool Recycle(string path)
        {
            Recycled.Add(path);
            return true;
        }
    }
}
