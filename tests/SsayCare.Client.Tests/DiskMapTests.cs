using SsayCare.Client.DiskMap;

namespace SsayCare.Client.Tests;

public sealed class DiskMapTests
{
    [Fact]
    public void Sizes_roll_up_links_are_not_followed_and_unreadable_folders_are_counted()
    {
        var lister = new FakeLister
        {
            [@"C:\"] = [Dir("Users"), Dir("Data"), Dir("Link", reparse: true), File("pagefile.sys", 100)],
            [@"C:\Users"] = [Dir("u"), File("a.txt", 5)],
            [@"C:\Users\u"] = [File("big.iso", 1000), File("b.txt", 7)],
            [@"C:\Data"] = null,
        };

        var result = new DiskScanner(lister).Scan(@"C:\", null, CancellationToken.None);

        result.Root.Size.Should().Be(1112);
        result.Root.FileCount.Should().Be(4);
        result.Root.Children.Select(static c => c.Name).Should().Equal("Users", "Data");
        result.Root.Children[0].Size.Should().Be(1012);
        result.Inaccessible.Should().Be(1);
        result.SkippedLinks.Should().Be(1);
        result.LargestFiles.Select(static f => f.Size).Should().Equal(1000, 100, 7, 5);
        lister.Listed.Should().NotContain(@"C:\Link");
    }

    [Fact]
    public void Only_the_largest_files_are_kept()
    {
        var files = Enumerable.Range(1, DiskScanner.LargestFileCount + 500).Select(static i => File("f" + i, i)).ToList();
        var lister = new FakeLister { [@"D:\"] = [Dir("x")], [@"D:\x"] = files };

        var result = new DiskScanner(lister).Scan(@"D:\", null, CancellationToken.None);

        result.LargestFiles.Should().HaveCount(DiskScanner.LargestFileCount);
        result.LargestFiles[^1].Size.Should().Be(501);
    }

    [Fact]
    public void Treemap_tiles_fill_the_bounds_proportionally_without_overlap()
    {
        var bounds = new TreemapRect(0, 0, 600, 400);
        (string, long)[] items = [("a", 6), ("b", 6), ("c", 4), ("d", 3), ("e", 2), ("f", 2), ("g", 1), ("zero", 0)];

        var tiles = Treemap.Layout(items, bounds);

        tiles.Should().HaveCount(7);
        tiles.Sum(static t => t.Bounds.Area).Should().BeApproximately(bounds.Area, 0.001);
        foreach (var tile in tiles)
        {
            tile.Bounds.Area.Should().BeApproximately(bounds.Area * tile.Size / 24.0, 0.001);
            tile.Bounds.X.Should().BeGreaterThanOrEqualTo(-0.001);
            (tile.Bounds.X + tile.Bounds.Width).Should().BeLessThanOrEqualTo(600.001);
            (tile.Bounds.Y + tile.Bounds.Height).Should().BeLessThanOrEqualTo(400.001);
        }

        for (var i = 0; i < tiles.Count; i++)
        {
            for (var j = i + 1; j < tiles.Count; j++)
            {
                Overlap(tiles[i].Bounds, tiles[j].Bounds).Should().BeLessThan(0.001, $"{tiles[i].Item} and {tiles[j].Item} must not overlap");
            }
        }
    }

    private static double Overlap(TreemapRect a, TreemapRect b) =>
        Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y));

    private static DiskEntry Dir(string name, bool reparse = false) => new(name, true, 0, reparse);

    private static DiskEntry File(string name, long size) => new(name, false, size, false);

    private sealed class FakeLister : Dictionary<string, IReadOnlyList<DiskEntry>?>, IDirectoryLister
    {
        public FakeLister()
            : base(StringComparer.OrdinalIgnoreCase)
        {
        }

        public System.Collections.Concurrent.ConcurrentBag<string> Listed { get; } = [];

        public IReadOnlyList<DiskEntry>? List(string directory)
        {
            Listed.Add(directory);
            return TryGetValue(directory, out var entries) ? entries : [];
        }
    }
}
