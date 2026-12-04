using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using SsayCare.App.Services;
using SsayCare.App.ViewModels;
using SsayCare.Client;
using SsayCare.Client.Shredding;
using SsayCare.Core.Actions;
using SsayCare.Core.Primitives;
using SsayCare.Core.Reports;
using SsayCare.Ipc.Protocol;
using SsayCare.Localization;

namespace SsayCare.App.Tests;

public sealed partial class PrivacyAndReportPageTests
{
    [Fact]
    public async Task Report_page_shows_sections_and_opens_only_allowed_settings_links()
    {
        var report = new Report(
            new ActionId("security.status"),
            DateTimeOffset.UtcNow,
            [new ReportSection("antivirus", new LocalizedText("security.section.antivirus"),
            [
                new ReportItem("defender.realtime", new LocalizedText("security.item.defender.realtime"), ReportStatus.Bad, new LocalizedText("security.detail.defender.realtime.off"), new LocalizedText("security.remedy.defender.realtime"), "windowsdefender://threatsettings"),
                new ReportItem("defender.tamper", new LocalizedText("security.item.defender.tamper"), ReportStatus.Good, new LocalizedText("security.detail.defender.tamper.on")),
            ])]);
        var links = new FakeLinks();
        var page = new ReportPageViewModel(new ReportEngine(report), links, "nav.security", "security.status");

        await page.OnShownAsync();

        page.OverallStatus.Should().Be(ReportStatus.Bad);
        var items = page.Sections.Single().Items;
        items.Select(static i => i.HasLink).Should().Equal(true, false);
        items[0].Detail.Should().Be(Loc.Get("security.detail.defender.realtime.off"));
        items[0].OpenLinkCommand.Execute(null);
        links.Opened.Should().Equal("windowsdefender://threatsettings");
        page.ErrorText.Should().BeNull();
    }

    [Fact]
    public async Task Shredding_requires_confirmation_and_mentions_ssd_limits()
    {
        var shredFiles = new FakeShredFiles();
        var dialogs = new Dialogs { Answer = false, Picked = [@"C:\Users\u\a.txt"] };
        var page = new PrivacyToolsViewModel(Tools(shredFiles, StorageMedia.Ssd), dialogs);
        await page.OnShownAsync();
        page.AddFilesCommand.Execute(null);

        await page.ShredCommand.ExecuteAsync(null);

        dialogs.Asked.Should().ContainSingle().Which.Should().Contain(Loc.Get("privacy.shred.ssd-warning"));
        shredFiles.Opened.Should().BeEmpty("declining the confirmation shreds nothing");
        page.Files.Should().ContainSingle();
    }

    [Fact]
    public async Task Shredded_files_leave_the_list_and_refusals_are_explained()
    {
        var shredFiles = new FakeShredFiles();
        var dialogs = new Dialogs { Picked = [@"C:\Users\u\a.txt", @"C:\Users\u\missing.txt"] };
        var page = new PrivacyToolsViewModel(Tools(shredFiles, StorageMedia.Hdd), dialogs);
        await page.OnShownAsync();
        page.AddFilesCommand.Execute(null);

        await page.ShredCommand.ExecuteAsync(null);

        dialogs.Asked.Should().ContainSingle().Which.Should().NotContain(Loc.Get("privacy.shred.ssd-warning"));
        page.Files.Should().Equal(@"C:\Users\u\missing.txt");
        page.Results.Should().ContainSingle().Which.Should().Contain(Loc.Get("privacy.shred.refused.NotFound"));
        page.Output.Should().Be(Loc.Format("privacy.shred.result", 1, 1, 0));
    }

    [Fact]
    public async Task Ssd_drives_cannot_be_wiped()
    {
        var page = new PrivacyToolsViewModel(Tools(new FakeShredFiles(), StorageMedia.Ssd), new Dialogs());

        await page.OnShownAsync();

        page.Drives.Should().ContainSingle().Which.CanWipe.Should().BeFalse();
        page.WipeCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public void Every_xaml_text_key_is_translated()
    {
        var root = Path.Combine(RepoRoot(), "src", "SsayCare.App", "Views");
        var keys = Directory.EnumerateFiles(root, "*.xaml")
            .SelectMany(static f => LocPattern().Matches(File.ReadAllText(f)).Select(static m => m.Groups[1].Value))
            .Distinct()
            .ToList();

        keys.Should().NotBeEmpty();
        keys.Where(static k => !Loc.Has(k, CultureInfo.InvariantCulture) || !Loc.Has(k, new CultureInfo("tr"))).Should().BeEmpty();
    }

    private static PrivacyTools Tools(FakeShredFiles files, StorageMedia media)
    {
        var detector = new FixedMedia(media);
        return new PrivacyTools(
            new FileShredder(files, [@"C:\Windows"]),
            new FreeSpaceWiper(new NtfsOnly(), detector, @"C:\Windows\System32", @"C:\Temp\"),
            detector,
            static () => [@"D:\"],
            static () => new ClipboardCleanResult(true, true));
    }

    [GeneratedRegex(@"\{l:Loc ([a-z0-9.\-]+)\}")]
    private static partial Regex LocPattern();

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SsayCare.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }

    private sealed class ReportEngine(Report report) : IEngineGateway
    {
        public EngineConnectionState State => EngineConnectionState.Connected;

        public HelloResult? Session => null;

        public event EventHandler? StateChanged
        {
            add { }
            remove { }
        }

        public Task<TResult> SendAsync<TResult>(IpcCommand command, IProgress<ActionProgress>? progress, CancellationToken ct)
            where TResult : IpcResult =>
            command is GetReportCommand get && get.Report == report.Id
                ? Task.FromResult((TResult)(IpcResult)new ReportResult(report))
                : throw new NotSupportedException(command.GetType().Name);
    }

    private sealed class FakeLinks : ISettingsLinkLauncher
    {
        public List<string> Opened { get; } = [];

        public bool Open(string uri)
        {
            Opened.Add(uri);
            return true;
        }
    }

    private sealed class Dialogs : IDialogService
    {
        public bool Answer { get; init; } = true;

        public IReadOnlyList<string> Picked { get; init; } = [];

        public List<string> Asked { get; } = [];

        public bool Confirm(string message)
        {
            Asked.Add(message);
            return Answer;
        }

        public IReadOnlyList<string> PickFiles() => Picked;
    }

    private sealed class FixedMedia(StorageMedia media) : IStorageMediaDetector
    {
        public StorageMedia Detect(string volumeRoot) => media;
    }

    private sealed class NtfsOnly : IWipeEnvironment
    {
        public VolumeFacts? GetVolume(string root) => new(true, "NTFS");

        public bool DirectoryExists(string path) => false;

        public void DeleteDirectory(string path)
        {
        }

        public Task<int> RunAsync(string executable, string arguments, IProgress<string>? output, CancellationToken ct) => Task.FromResult(0);
    }

    private sealed class FakeShredFiles : IShredFileSystem
    {
        public List<string> Opened { get; } = [];

        public FileAttributes? GetAttributes(string path) => path.Contains("missing", StringComparison.Ordinal) ? null : FileAttributes.Normal;

        public IShredTarget Open(string path)
        {
            Opened.Add(path);
            return new Target(path);
        }

        private sealed class Target(string path) : IShredTarget
        {
            public string FinalPath => path;

            public FileAttributes Attributes => FileAttributes.Normal;

            public uint LinkCount => 1;

            public long Length => 4;

            public void Write(ReadOnlySpan<byte> data, long offset)
            {
            }

            public void Flush()
            {
            }

            public void Truncate()
            {
            }

            public void Rename(string newName)
            {
            }

            public void DeleteOnClose()
            {
            }

            public void Dispose()
            {
            }
        }
    }
}
