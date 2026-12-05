using System.IO;
using SsayCare.App.Services;
using SsayCare.App.ViewModels;
using SsayCare.Client.Tools;
using SsayCare.Client.Uninstall;

namespace SsayCare.App.Tests;

public sealed class UtilityPageTests
{
    private static readonly AppPackage Calculator = new("Calc_1.0_x64__8wekyb3d8bbwe", "Calc_8wekyb3d8bbwe", "Calculator", "Microsoft", "1.0.0.0", false);
    private static readonly AppPackage Shell = new("Shell_1.0_neutral__cw5n1h2txyewy", "Shell_cw5n1h2txyewy", "Shell Experience", "Microsoft", "1.0.0.0", true);

    [Fact]
    public async Task System_apps_cannot_be_removed_and_removal_asks_first()
    {
        var packages = new FakePackages();
        var dialogs = new Dialogs(confirm: true);
        var vm = new StoreAppsViewModel(packages, dialogs);
        await vm.OnShownAsync();

        vm.SelectedApp = vm.Apps.Single(a => a.Package == Shell);
        vm.RemoveCommand.CanExecute(null).Should().BeFalse();

        vm.SelectedApp = vm.Apps.Single(a => a.Package == Calculator);
        await vm.RemoveCommand.ExecuteAsync(null);

        dialogs.Asked.Should().Be(1);
        packages.Removed.Should().Equal(Calculator);
        vm.Apps.Should().ContainSingle();
    }

    [Fact]
    public async Task A_declined_removal_removes_nothing()
    {
        var packages = new FakePackages();
        var vm = new StoreAppsViewModel(packages, new Dialogs(confirm: false));
        await vm.OnShownAsync();
        vm.SelectedApp = vm.Apps.Single(a => a.Package == Calculator);

        await vm.RemoveCommand.ExecuteAsync(null);

        packages.Removed.Should().BeEmpty();
    }

    [Fact]
    public async Task Lock_results_name_the_process_and_never_close_it()
    {
        var vm = new UtilitiesViewModel(
            _ => [new LockingProcess(42, "Editor", null, LockingAppType.MainWindow)],
            new SandboxLauncher(Path.GetTempPath()),
            new Dialogs(confirm: true, files: [@"C:\file.txt"]));

        await vm.FindLocksCommand.ExecuteAsync(null);

        vm.ErrorText.Should().BeNull();
        vm.Lockers.Should().ContainSingle().Which.Should().Contain("Editor").And.Contain("42");
        vm.SandboxAvailable.Should().BeFalse();
    }

    private sealed class FakePackages : IAppPackages
    {
        public List<AppPackage> Removed { get; } = [];

        public IReadOnlyList<AppPackage> List() => [Calculator, Shell];

        public Task<string?> RemoveAsync(AppPackage package, CancellationToken ct)
        {
            Removed.Add(package);
            return Task.FromResult<string?>(null);
        }
    }

    private sealed class Dialogs(bool confirm, IReadOnlyList<string>? files = null) : IDialogService
    {
        public int Asked { get; private set; }

        public bool Confirm(string message)
        {
            Asked++;
            return confirm;
        }

        public IReadOnlyList<string> PickFiles() => files ?? [];
    }
}
