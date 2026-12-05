using System.Diagnostics;
using SsayCare.Client.DiskMap;

namespace SsayCare.Client.Tests;

/// <summary>
/// Performans bütçesi (CLAUDE.md §10.5, ADR-0021 §10): 1 milyon girdili sentetik ağaç. Gerçek diske dokunulmaz; ölçülen,
/// tarayıcının kendi maliyetidir (G/Ç değil).
/// </summary>
public sealed class DiskScanPerformanceTests
{
    private const int Folders = 1000;
    private const int FilesPerFolder = 1000;

    /// <summary>VARSAYIM: CI makinesinde bile tek çekirdekte bu süre geniş bir paydır; amaç gerilemeyi yakalamaktır.</summary>
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    [Fact]
    [Trait("Category", "Performance")]
    public void A_million_entries_are_scanned_within_budget_and_memory_stays_bounded()
    {
        var lister = new SyntheticLister();
        GC.Collect();
        var before = GC.GetTotalMemory(forceFullCollection: true);
        var stopwatch = Stopwatch.StartNew();

        var result = new DiskScanner(lister).Scan(@"S:\", null, CancellationToken.None);

        stopwatch.Stop();
        var retained = GC.GetTotalMemory(forceFullCollection: true) - before;
        GC.KeepAlive(result);

        result.Root.FileCount.Should().Be((long)Folders * FilesPerFolder);
        result.Root.Size.Should().Be(Folders * SyntheticLister.FolderBytes);
        result.LargestFiles.Should().HaveCount(DiskScanner.LargestFileCount);
        result.LargestFiles[0].Size.Should().Be(FilesPerFolder);
        stopwatch.Elapsed.Should().BeLessThan(Budget);

        // Sonuç klasör başına bir düğüm ve en büyük 1000 dosyayı tutar; dosya başına nesne tutmaz.
        retained.Should().BeLessThan(32L * 1024 * 1024, "the result must not hold an object per file");
    }

    private sealed class SyntheticLister : IDirectoryLister
    {
        public const long FolderBytes = (long)FilesPerFolder * (FilesPerFolder + 1) / 2;

        public IReadOnlyList<DiskEntry>? List(string directory)
        {
            if (directory == @"S:\")
            {
                return [.. Enumerable.Range(0, Folders).Select(static i => new DiskEntry("d" + i, true, 0, false))];
            }

            var entries = new DiskEntry[FilesPerFolder];
            for (var i = 0; i < FilesPerFolder; i++)
            {
                entries[i] = new DiskEntry("f" + i, false, i + 1, false);
            }

            return entries;
        }
    }
}
