using SsayCare.Client.Shredding;

namespace SsayCare.Client.Tests;

public sealed class FreeSpaceWiperTests
{
    private readonly FakeWipeEnvironment _environment = new();
    private readonly FakeMedia _media = new();

    [Theory]
    [InlineData("C", WipeRefusal.InvalidVolume)]
    [InlineData(@"C:\Users", WipeRefusal.InvalidVolume)]
    [InlineData(@"\\server\share", WipeRefusal.InvalidVolume)]
    [InlineData(@"Z:\", WipeRefusal.InvalidVolume)]
    [InlineData(@"E:\", WipeRefusal.NotFixed)]
    [InlineData(@"F:\", WipeRefusal.NotNtfs)]
    public void Only_fixed_ntfs_volumes_are_accepted(string root, WipeRefusal expected)
    {
        Wiper().Check(root, out _).Should().Be(expected);
    }

    [Fact]
    public void Ssd_is_refused_and_unknown_media_is_allowed()
    {
        _media.Media = StorageMedia.Ssd;
        Wiper().Check(@"D:\", out var detected).Should().Be(WipeRefusal.Ssd);
        detected.Should().Be(StorageMedia.Ssd);

        _media.Media = StorageMedia.Unknown;
        Wiper().Check(@"D:\", out detected).Should().BeNull();
        detected.Should().Be(StorageMedia.Unknown);
    }

    [Fact]
    public async Task Cipher_runs_from_system32_on_the_temp_folder_of_the_system_volume()
    {
        var result = await Wiper().WipeAsync(@"C:\", null, CancellationToken.None);

        result.Should().Be(new WipeResult(WipeOutcome.Completed, 0));
        _environment.Runs.Should().Equal((@"C:\Windows\System32\cipher.exe", "/w:\"C:\\Users\\u\\AppData\\Local\\Temp\""));
    }

    [Fact]
    public async Task Other_volumes_are_wiped_from_their_root()
    {
        await Wiper().WipeAsync(@"D:", null, CancellationToken.None);

        _environment.Runs.Single().Arguments.Should().Be("/w:\"D:\"");
    }

    [Fact]
    public async Task A_refused_volume_is_never_wiped()
    {
        _media.Media = StorageMedia.Ssd;

        var act = () => Wiper().WipeAsync(@"D:\", null, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
        _environment.Runs.Should().BeEmpty();
    }

    [Fact]
    public async Task Cancelling_removes_the_fill_folder_cipher_left_but_not_one_that_existed_before()
    {
        _environment.CancelRun = true;
        _environment.CreatesOnRun = @"D:\EFSTMPWP";

        (await Wiper().WipeAsync(@"D:\", null, CancellationToken.None)).Outcome.Should().Be(WipeOutcome.Cancelled);
        _environment.Deleted.Should().Equal(@"D:\EFSTMPWP");

        _environment.Deleted.Clear();
        _environment.Directories.Add(@"D:\EFSTMPWP");
        await Wiper().WipeAsync(@"D:\", null, CancellationToken.None);
        _environment.Deleted.Should().BeEmpty();
    }

    [Fact]
    public async Task A_non_zero_exit_code_is_a_failure()
    {
        _environment.ExitCode = 5;

        (await Wiper().WipeAsync(@"D:\", null, CancellationToken.None)).Should().Be(new WipeResult(WipeOutcome.Failed, 5));
    }

    private FreeSpaceWiper Wiper() => new(_environment, _media, @"C:\Windows\System32", @"C:\Users\u\AppData\Local\Temp\");

    private sealed class FakeMedia : IStorageMediaDetector
    {
        public StorageMedia Media { get; set; } = StorageMedia.Hdd;

        public StorageMedia Detect(string volumeRoot) => Media;
    }

    private sealed class FakeWipeEnvironment : IWipeEnvironment
    {
        public List<(string Executable, string Arguments)> Runs { get; } = [];

        public HashSet<string> Directories { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> Deleted { get; } = [];

        public bool CancelRun { get; set; }

        public string? CreatesOnRun { get; set; }

        public int ExitCode { get; set; }

        public VolumeFacts? GetVolume(string root) => char.ToUpperInvariant(root[0]) switch
        {
            'C' or 'D' => new VolumeFacts(true, "NTFS"),
            'E' => new VolumeFacts(false, "NTFS"),
            'F' => new VolumeFacts(true, "exFAT"),
            _ => null,
        };

        public bool DirectoryExists(string path) => Directories.Contains(path);

        public void DeleteDirectory(string path) => Deleted.Add(path);

        public Task<int> RunAsync(string executable, string arguments, IProgress<string>? output, CancellationToken ct)
        {
            Runs.Add((executable, arguments));
            if (CreatesOnRun is { } created)
            {
                Directories.Add(created);
            }

            return CancelRun ? Task.FromCanceled<int>(new CancellationToken(canceled: true)) : Task.FromResult(ExitCode);
        }
    }
}
