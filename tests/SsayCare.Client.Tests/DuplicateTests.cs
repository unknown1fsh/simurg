using System.Runtime.InteropServices;
using SsayCare.Client.Duplicates;
using SsayCare.Testing;

namespace SsayCare.Client.Tests;

/// <summary>Gerçek dosyalar geçici dizinde; Geri Dönüşüm Kutusu sahtedir (geliştirme makinesinin kutusuna dokunulmaz).</summary>
public sealed class DuplicateTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly WindowsDuplicateFileSystem _fs = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Equal_content_is_grouped_and_near_misses_are_not()
    {
        var big = Bytes(300_000, seed: 1);
        var sameEdges = (byte[])big.Clone();
        sameEdges[150_000] ^= 0xFF; // yalnızca ortası farklı: kenar karması eşleşir, tam karma ayırır
        Write("a/big1.bin", big);
        Write("b/big2.bin", big);
        Write("b/middle-differs.bin", sameEdges);
        Write("a/small1.txt", "hello"u8.ToArray());
        Write("b/small2.txt", "hello"u8.ToArray());
        Write("b/other.txt", "world"u8.ToArray());
        Write("b/empty1.txt", []);
        Write("b/empty2.txt", []);

        var result = new DuplicateFinder(_fs).Find([_temp.Path], minimumSize: 1, null, CancellationToken.None);

        result.Groups.Should().HaveCount(2);
        result.Groups[0].Paths.Select(Path.GetFileName).Should().BeEquivalentTo("big1.bin", "big2.bin");
        result.Groups[0].Reclaimable.Should().Be(300_000);
        result.Groups[1].Paths.Select(Path.GetFileName).Should().BeEquivalentTo("small1.txt", "small2.txt");
    }

    [Fact]
    public void Hard_links_of_one_file_are_not_duplicates()
    {
        var original = Write("a/data.bin", Bytes(1000, seed: 2));
        Directory.CreateDirectory(_temp.Combine("b"));
        CreateHardLinkW(_temp.Combine("b", "link.bin"), original, IntPtr.Zero).Should().BeTrue();

        var result = new DuplicateFinder(_fs).Find([_temp.Path], 1, null, CancellationToken.None);

        result.Groups.Should().BeEmpty();
    }

    [Fact]
    public void The_group_hash_matches_a_fresh_full_hash_for_small_and_large_files()
    {
        foreach (var size in new[] { 10, 64 * 1024, 100_000, 200_000 })
        {
            var a = Write($"s{size}/a.bin", Bytes(size, seed: size));
            Write($"s{size}/b.bin", Bytes(size, seed: size));

            var group = new DuplicateFinder(_fs).Find([Path.GetDirectoryName(a)!], 1, null, CancellationToken.None).Groups.Single();

            group.Hash.Should().Be(new DuplicateFinder(_fs).FullHash(a), $"size {size}");
        }
    }

    [Fact]
    public void At_least_one_copy_is_always_kept()
    {
        var group = Group(out _, out _);
        var remover = new DuplicateRemover(new DuplicateFinder(_fs), new FakeRecycleBin());

        var all = () => remover.Remove(group, group.Paths.ToList());
        var outside = () => remover.Remove(group, [_temp.Combine("elsewhere.bin")]);

        all.Should().Throw<InvalidOperationException>();
        outside.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Files_changed_after_the_scan_are_left_alone()
    {
        var group = Group(out var keep, out var remove);
        var bin = new FakeRecycleBin();
        var remover = new DuplicateRemover(new DuplicateFinder(_fs), bin);

        File.WriteAllBytes(remove, Bytes(5000, seed: 9));
        remover.Remove(group, [remove]).Should().Equal(new RemoveResult(remove, RemoveOutcome.Changed));

        File.WriteAllBytes(remove, File.ReadAllBytes(keep));
        File.WriteAllBytes(keep, Bytes(5000, seed: 9));
        remover.Remove(group, [remove]).Should().Equal(new RemoveResult(remove, RemoveOutcome.Changed));

        bin.Recycled.Should().BeEmpty();
    }

    [Fact]
    public void Verified_copies_go_to_the_recycle_bin()
    {
        var group = Group(out _, out var remove);
        var bin = new FakeRecycleBin();

        var results = new DuplicateRemover(new DuplicateFinder(_fs), bin).Remove(group, [remove]);

        results.Should().Equal(new RemoveResult(remove, RemoveOutcome.Recycled));
        bin.Recycled.Should().Equal(remove);
    }

    private DuplicateGroup Group(out string keep, out string remove)
    {
        keep = Write("g/keep.bin", Bytes(5000, seed: 3));
        remove = Write("g/remove.bin", Bytes(5000, seed: 3));
        return new DuplicateFinder(_fs).Find([_temp.Combine("g")], 1, null, CancellationToken.None).Groups.Single();
    }

    private string Write(string relative, byte[] content)
    {
        var path = _temp.Combine(relative.Split('/'));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static byte[] Bytes(int size, int seed)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

#pragma warning disable SYSLIB1054 // testte unsafe derleme açmamak için DllImport
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string newFile, string existingFile, IntPtr security);
#pragma warning restore SYSLIB1054

    private sealed class FakeRecycleBin : IRecycleBin
    {
        public List<string> Recycled { get; } = [];

        public bool Recycle(string path)
        {
            Recycled.Add(path);
            File.Delete(path);
            return true;
        }
    }
}
