using System.IO;
using System.Net;
using System.Net.Http;
using SsayCare.App.Services;
using SsayCare.App.ViewModels;
using SsayCare.Client.Duplicates;
using SsayCare.Client.Settings;
using SsayCare.Client.Updates;
using SsayCare.Client.VirusTotal;
using SsayCare.Testing;

namespace SsayCare.App.Tests;

public sealed class ToolboxPageTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("Microsoft Visual C++ 2015 (x64)", "Microsoft Visual C 2015 x64")]
    [InlineData("Notepad++", "Notepad")]
    [InlineData("Türkçe Uygulama 1.2", "Türkçe Uygulama 1.2")]
    [InlineData("®™ (c)", "c")]
    [InlineData("®™", null)]
    public void Program_names_become_hints_the_engine_accepts(string name, string? expected) =>
        UninstallerViewModel.HintFor(name).Should().Be(expected);

    [Fact]
    public async Task A_group_with_every_copy_selected_is_skipped_and_nothing_moves_without_consent()
    {
        var root = _temp.Combine("dups");
        Directory.CreateDirectory(root);
        foreach (var name in new[] { "a.bin", "b.bin", "c.txt", "d.txt" })
        {
            File.WriteAllBytes(Path.Combine(root, name), name.EndsWith(".bin", StringComparison.Ordinal) ? new byte[2 * 1024 * 1024] : Enumerable.Repeat((byte)7, 1024 * 1024 + 1).ToArray());
        }

        var bin = new FakeBin();
        var dialogs = new Dialogs { Folder = root, Answer = false };
        var finder = new DuplicateFinder(new WindowsDuplicateFileSystem());
        var vm = new DuplicatesViewModel(finder, new DuplicateRemover(finder, bin), dialogs);

        vm.AddFolderCommand.Execute(null);
        await vm.ScanCommand.ExecuteAsync(null);
        vm.ErrorText.Should().BeNull();
        vm.Groups.Should().HaveCount(2);
        vm.Groups.SelectMany(static g => g.Files).Should().OnlyContain(static f => !f.IsSelected, "nothing is preselected");

        foreach (var file in vm.Groups[0].Files)
        {
            file.IsSelected = true;
        }

        vm.Groups[1].Files[1].IsSelected = true;
        await vm.RemoveCommand.ExecuteAsync(null);

        vm.Results.Should().ContainSingle();
        dialogs.Asked.Should().ContainSingle();
        bin.Recycled.Should().BeEmpty();

        dialogs.Answer = true;
        await vm.RemoveCommand.ExecuteAsync(null);
        bin.Recycled.Should().ContainSingle();
        vm.Groups.Should().ContainSingle("the group left with one file is no longer a duplicate group");
    }

    [Fact]
    public void Excluded_winget_packages_are_remembered()
    {
        using var settings = new SettingsStore(_temp.Combine("settings.json"));
        var vm = new WingetViewModel(new WingetUpdater(new NoRunner(), _temp.Combine("missing-winget.exe")), settings, new Dialogs());
        var package = new WingetPackageViewModel(new WingetUpgrade("Example", "Example.App", "1.0", "2.0", "winget"));
        vm.Packages.Add(package);

        vm.ExcludeCommand.Execute(package);

        settings.Current.WingetExclusions.Should().Equal("Example.App");
        vm.Packages.Should().BeEmpty();
        vm.ExclusionSummary.Should().Contain("Example.App");
        vm.ClearExclusionsCommand.Execute(null);
        settings.Current.WingetExclusions.Should().BeEmpty();
    }

    [Fact]
    public async Task VirusTotal_is_asked_only_after_consent_and_consent_is_asked_once()
    {
        var file = _temp.CreateFile("f.txt", "hello");
        using var handler = new Handler();
        using var http = new HttpClient(handler, disposeHandler: false);
        var vault = new DpapiApiKeyVault(_temp.Combine("vt.key"));
        var dialogs = new Dialogs { Files = [file], Answer = false };
        var vm = new FileCheckViewModel(new VirusTotalClient(http, TimeProvider.System), vault, dialogs);

        vm.KeyInput = "nope";
        vm.SaveKeyCommand.Execute(null);
        vm.ErrorText.Should().NotBeNull();
        vm.HasKey.Should().BeFalse();

        vm.KeyInput = new string('b', 64);
        vm.SaveKeyCommand.Execute(null);
        vm.HasKey.Should().BeTrue();
        vm.KeyInput.Should().BeNull("the key is not kept in memory after saving");

        await vm.PickFileCommand.ExecuteAsync(null);
        vm.Sha256.Should().Be("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824");

        await vm.LookupCommand.ExecuteAsync(null);
        handler.Calls.Should().Be(0);

        dialogs.Answer = true;
        await vm.LookupCommand.ExecuteAsync(null);
        await vm.LookupCommand.ExecuteAsync(null);
        handler.Calls.Should().Be(2);
        dialogs.Asked.Should().HaveCount(2);
        vm.Verdict.Should().NotBeNullOrEmpty();
    }

    private sealed class Dialogs : IDialogService
    {
        public bool Answer { get; set; } = true;

        public string? Folder { get; init; }

        public IReadOnlyList<string> Files { get; init; } = [];

        public List<string> Asked { get; } = [];

        public bool Confirm(string message)
        {
            Asked.Add(message);
            return Answer;
        }

        public IReadOnlyList<string> PickFiles() => Files;

        public string? PickFolder() => Folder;
    }

    private sealed class FakeBin : IRecycleBin
    {
        public List<string> Recycled { get; } = [];

        public bool Recycle(string path)
        {
            Recycled.Add(path);
            File.Delete(path);
            return true;
        }
    }

    private sealed class NoRunner : SsayCare.Client.Repair.ICommandRunner
    {
        public Task<int> RunAsync(string executable, IReadOnlyList<string> arguments, IProgress<string>? output, CancellationToken ct, System.Text.Encoding? outputEncoding = null) =>
            throw new InvalidOperationException("winget must not run in this test.");
    }

    private sealed class Handler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
