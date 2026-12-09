using NSubstitute;
using SsayCare.App.Services;
using SsayCare.App.ViewModels;
using SsayCare.Client.Duplicates;
using SsayCare.Client.FileSweep;
using SsayCare.Client.Monitoring;
using SsayCare.Client.Repair;
using SsayCare.Client.Tools;
using SsayCare.Testing;

namespace SsayCare.App.Tests;

public sealed class SystemToolPageTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly IDialogService _dialogs = Substitute.For<IDialogService>();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task The_file_finder_preselects_nothing_and_asks_before_removing()
    {
        _temp.CreateFile(@"scan\disk.iso");
        _dialogs.PickFolder().Returns(_temp.Combine("scan"));
        var bin = Substitute.For<IRecycleBin>();
        bin.Recycle(Arg.Any<string>()).Returns(true);
        var vm = new FileSweepViewModel(new FileSweeper([], static _ => null, bin, TimeProvider.System), [], _dialogs) { Mode = SweepMode.ByName };

        vm.ScanCommand.CanExecute(null).Should().BeFalse("no folder and no name yet");
        vm.AddFolderCommand.Execute(null);
        vm.Name = "*.iso";
        await vm.ScanCommand.ExecuteAsync(null);
        var item = vm.Items.Should().ContainSingle().Subject;
        item.IsSelected.Should().BeFalse();

        item.IsSelected = true;
        _dialogs.Confirm(Arg.Any<string>()).Returns(false);
        await vm.RemoveCommand.ExecuteAsync(null);
        bin.DidNotReceiveWithAnyArgs().Recycle(default!);

        _dialogs.Confirm(Arg.Any<string>()).Returns(true);
        await vm.RemoveCommand.ExecuteAsync(null);
        bin.Received(1).Recycle(item.Path);
        vm.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task The_power_timer_needs_confirmation()
    {
        var runner = Substitute.For<ICommandRunner>();
        var vm = new SystemToolsViewModel(new PowerTimer(runner, @"C:\Windows\System32"), Substitute.For<IShellTools>(), _dialogs);

        await vm.StartPowerTimerCommand.ExecuteAsync(null);
        runner.ReceivedCalls().Should().BeEmpty();

        _dialogs.Confirm(Arg.Any<string>()).Returns(true);
        await vm.StartPowerTimerCommand.ExecuteAsync(null);
        runner.ReceivedCalls().Should().ContainSingle();
    }

    [Fact]
    public async Task A_windowless_process_is_ended_only_after_a_second_confirmation()
    {
        var closer = Substitute.For<IProcessCloser>();
        closer.Close(7, "app", false).Returns(CloseOutcome.NoWindow);
        closer.Close(7, "app", true).Returns(CloseOutcome.Ended);
        var vm = new MonitoringViewModel(static () => throw new NotSupportedException(), static () => [], Substitute.For<IUiTimer>(), closer, _dialogs);
        var row = new ProcessRow(7, "app", "–", "–");

        _dialogs.Confirm(Arg.Any<string>()).Returns(true, false);
        await vm.CloseProcessCommand.ExecuteAsync(row);
        closer.DidNotReceive().Close(7, "app", true);

        _dialogs.Confirm(Arg.Any<string>()).Returns(true);
        await vm.CloseProcessCommand.ExecuteAsync(row);
        closer.Received(1).Close(7, "app", true);
    }

    [Fact]
    public async Task The_product_key_is_shown_on_request_and_never_copied()
    {
        string? copied = null;
        var vm = new SystemDetailsViewModel(static () => [new SystemDetail("name", "Windows 11 Pro")], static () => "AAAAA-KEY", text => copied = text, _dialogs);

        await vm.OnShownAsync();
        vm.ProductKey.Should().BeNull();
        vm.ShowProductKeyCommand.Execute(null);
        vm.ProductKey.Should().Be("AAAAA-KEY");
        vm.CopyCommand.Execute(null);

        copied.Should().Contain("Windows 11 Pro").And.NotContain("AAAAA-KEY");
        vm.OnHidden();
        vm.ProductKey.Should().BeNull();
    }
}
