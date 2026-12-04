using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;
using SsayCare.Core.Inventory;
using SsayCare.Modules.Optimization.Startup;
using SsayCare.Testing;

namespace SsayCare.Modules.Optimization.Tests;

public sealed class RegistryActionTests : IAsyncLifetime
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private OptimizationFixture _f = null!;

    public async ValueTask InitializeAsync() => _f = await OptimizationFixture.CreateAsync();

    public ValueTask DisposeAsync() => _f.DisposeAsync();

    [Fact]
    public void Action_ids_are_unique_and_optimization_category() =>
        OptimizationModule.Providers.Should().OnlyHaveUniqueItems(static p => p.Descriptor.Id)
            .And.OnlyContain(static p => p.Descriptor.Category == ActionCategory.Optimization);

    [Fact]
    public async Task Every_registered_action_analyzes_without_side_effects()
    {
        SeedStartup(@"C:\Apps\tool.exe");
        _f.Controls.Services.Services["MapsBroker"] = ServiceStartType.Automatic;
        _f.Controls.Storage.Volumes.Add(new VolumeHealth('C', MediaKind.Ssd, "Disk", "Healthy", 40, 3, 0, 100));

        foreach (var provider in OptimizationModule.Providers)
        {
            var ops = new RecordingFileOps();
            var services = _f.Controls.Services.WriteCount;
            await ActionContract.AssertAnalyzeIsSideEffectFreeAsync(provider.Create(_f.Environment(ops)), _f.AnalysisContext(), _f.Registry, ops);
            _f.Controls.Services.WriteCount.Should().Be(services, provider.Descriptor.Id.Value);
            _f.Controls.Tools.Optimized.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task Startup_item_is_disabled_through_startup_approved_and_rolled_back_exactly()
    {
        SeedStartup(@"C:\Apps\tool.exe");
        _f.Controls.Signatures.States[@"C:\Apps\tool.exe"] = SignatureState.NotSigned;
        var before = _f.Registry.Snapshot();

        var (analysis, result, changeset) = await _f.AnalyzeAndApplyAsync(_f.Create(OptimizationModule.StartupUser));

        analysis.Findings.Should().ContainSingle().Which.Why.Key.Should().Be(OptimizationText.StartupWhyUnsigned);
        analysis.Findings[0].SelectedByDefault.Should().BeFalse();
        result.Items.Should().ContainSingle().Which.Status.Should().Be(ItemStatus.Applied);
        var approval = _f.Get(RegistryRoot.CurrentUser, Approved, "Tool")!;
        approval.Span.Length.Should().Be(12);
        StartupPlanner.IsDisabled(approval).Should().BeTrue();
        _f.Get(RegistryRoot.CurrentUser, Run, "Tool").Should().NotBeNull("the entry itself is never deleted");

        var rollback = await _f.Rollback().RollbackAsync(changeset, null, CancellationToken.None);

        rollback.Failed.Should().Be(0);
        _f.Registry.Snapshot().Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Already_disabled_startup_items_are_not_offered_and_missing_files_are_explained()
    {
        SeedStartup(@"C:\Apps\gone.exe", exists: false);
        _f.SetString(RegistryRoot.CurrentUser, Run, "Off", @"C:\Apps\off.exe");
        _f.Registry.SetValue(
            new RegistryValuePath(new RegistryKeyPath(RegistryRoot.CurrentUser, Approved), "Off"),
            RegistryValue.FromBinary([3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]));

        var analysis = await _f.Create(OptimizationModule.StartupUser).AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);

        analysis.Findings.Should().ContainSingle().Which.Why.Key.Should().Be(OptimizationText.StartupWhyMissing);
    }

    [Fact]
    public async Task Value_changed_after_analysis_is_skipped_not_overwritten()
    {
        SeedStartup(@"C:\Apps\tool.exe");
        var action = _f.Create(OptimizationModule.StartupUser);
        var analysis = await action.AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);
        var userValue = RegistryValue.FromBinary([2, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1]);
        _f.Registry.SetValue(new RegistryValuePath(new RegistryKeyPath(RegistryRoot.CurrentUser, Approved), "Tool"), userValue);

        var changeset = await _f.Journal.BeginChangesetAsync(new ChangesetInfo(action.Descriptor.Id, analysis.Id, action.Descriptor.Scope, TestOs.Admin.Sid), CancellationToken.None);
        var result = await action.ApplyAsync(ApplyPlan.Create(action.Descriptor, analysis, [analysis.Findings[0].Id], changeset, new ApplyOptions()), _f.Journal, new Progress<ActionProgress>(), CancellationToken.None);

        result.Items.Should().ContainSingle().Which.Status.Should().Be(ItemStatus.Skipped);
        _f.Get(RegistryRoot.CurrentUser, Approved, "Tool").Should().Be(userValue);
    }

    [Fact]
    public async Task Tweaks_offer_only_unapplied_settings_compatible_with_this_windows()
    {
        _f.Registry.SetValue(new RegistryValuePath(new RegistryKeyPath(RegistryRoot.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer"), "DisableSearchBoxSuggestions"), RegistryValue.FromDWord(1));

        var analysis = await _f.Create(OptimizationModule.TweaksUser).AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);
        var ids = analysis.Findings.Select(static f => f.Id.Value).ToList();

        ids.Should().NotContain("tweak:web-search", "it is already applied");
        ids.Should().NotContain("tweak:copilot", "the policy has no effect on 24H2");
        ids.Should().NotContain("tweak:game-mode", "the value is written by Windows only when the user turns it off");
        ids.Should().Contain(["tweak:suggestions", "tweak:classic-context-menu"]);
    }

    [Fact]
    public async Task Windows11_only_tweaks_are_hidden_on_windows10()
    {
        _f.Os = TestOs.Win10Home22H2;

        var analysis = await _f.Create(OptimizationModule.TweaksUser).AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);

        analysis.Findings.Select(static f => f.Id.Value).Should().NotContain("tweak:classic-context-menu");
    }

    [Fact]
    public async Task Classic_context_menu_rollback_removes_the_created_com_override()
    {
        var before = _f.Registry.Snapshot();
        var action = _f.Create(OptimizationModule.TweaksUser);
        var analysis = await action.AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);
        var finding = analysis.Findings.Single(static f => f.Id.Value == "tweak:classic-context-menu").Id;

        var changeset = await _f.Journal.BeginChangesetAsync(new ChangesetInfo(action.Descriptor.Id, analysis.Id, action.Descriptor.Scope, TestOs.Admin.Sid), CancellationToken.None);
        var result = await action.ApplyAsync(ApplyPlan.Create(action.Descriptor, analysis, [finding], changeset, new ApplyOptions()), _f.Journal, new Progress<ActionProgress>(), CancellationToken.None);

        result.Items.Should().ContainSingle().Which.Status.Should().Be(ItemStatus.Applied);
        var key = new RegistryKeyPath(RegistryRoot.CurrentUser, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32");
        _f.Registry.KeyExists(key).Should().BeTrue();
        (await _f.Journal.GetEntriesAsync(changeset, CancellationToken.None)).Select(static e => e.Record).Should().ContainItemsAssignableTo<RegistryKeyCreated>();

        await _f.Rollback().RollbackAsync(changeset, null, CancellationToken.None);

        _f.Registry.KeyExists(key.Parent()).Should().BeFalse();
        _f.Registry.Snapshot().Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Machine_tweaks_write_only_documented_policy_keys_and_roll_back()
    {
        var before = _f.Registry.Snapshot();

        var (analysis, result, changeset) = await _f.AnalyzeAndApplyAsync(_f.Create(OptimizationModule.TweaksMachine));

        analysis.Findings.Select(static f => f.Id.Value).Should().BeEquivalentTo(["tweak:recall", "tweak:widgets"], "consumer features policy applies only to Enterprise/Education");
        result.Items.Should().OnlyContain(static i => i.Status == ItemStatus.Applied);

        await _f.Rollback().RollbackAsync(changeset, null, CancellationToken.None);

        _f.Registry.Snapshot().Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Gpu_scheduling_is_offered_only_when_windows_reports_support()
    {
        var action = _f.Create(OptimizationModule.GpuScheduling);
        (await action.AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None)).Findings.Should().BeEmpty();

        _f.Registry.SetValue(new RegistryValuePath(new RegistryKeyPath(RegistryRoot.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers"), "HwSchMode"), RegistryValue.FromDWord(1));
        var analysis = await _f.Create(OptimizationModule.GpuScheduling).AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);

        analysis.Findings.Should().ContainSingle();
        _f.Create(OptimizationModule.GpuScheduling).Descriptor.RequiresReboot.Should().BeTrue();
    }

    [Fact]
    public async Task Context_menu_lists_third_party_verbs_only_and_disables_with_legacy_disable()
    {
        const string Shell = @"Software\Classes\Directory\Background\shell";
        _f.SetString(RegistryRoot.LocalMachine, Shell + @"\Git_Bash\command", string.Empty, "\"C:\\Program Files\\Git\\git-bash.exe\" \"--cd=%v.\"");
        _f.SetString(RegistryRoot.LocalMachine, Shell + @"\Git_Bash", string.Empty, "Open Git Bash here");
        _f.SetString(RegistryRoot.LocalMachine, Shell + @"\cmd\command", string.Empty, "cmd.exe /s /k pushd \"%V\"");
        _f.SetString(RegistryRoot.LocalMachine, Shell + @"\wintool\command", string.Empty, @"C:\Windows\System32\tool.exe");
        var before = _f.Registry.Snapshot();

        var (analysis, result, changeset) = await _f.AnalyzeAndApplyAsync(_f.Create(OptimizationModule.ContextMenuMachine));

        analysis.Findings.Should().ContainSingle().Which.Title.Args.Should().StartWith("Open Git Bash here");
        result.Items.Should().ContainSingle().Which.Status.Should().Be(ItemStatus.Applied);
        _f.Get(RegistryRoot.LocalMachine, Shell + @"\Git_Bash", "LegacyDisable").Should().NotBeNull();

        await _f.Rollback().RollbackAsync(changeset, null, CancellationToken.None);
        _f.Registry.Snapshot().Should().BeEquivalentTo(before);
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" --tray", @"C:\Program Files\App\app.exe")]
    [InlineData(@"C:\Program Files\App\app.exe --minimized", @"C:\Program Files\App\app.exe")]
    [InlineData(@"%LOCALAPPDATA%\Discord\Update.exe --processStart Discord.exe", @"C:\Users\u\AppData\Local\Discord\Update.exe")]
    [InlineData("rundll32.exe shell32.dll,Control_RunDLL", null)]
    [InlineData("", null)]
    public void Executable_path_is_parsed_without_running_anything(string command, string? expected) =>
        CommandLineParser.ExecutablePath(command, new UserFolders(@"C:\Users\u", @"C:\Users\u\AppData\Local", @"C:\Users\u\AppData\Roaming"), new SystemFolders(@"C:\Windows", @"C:\ProgramData"))
            .Should().Be(expected);

    [Theory]
    [InlineData("G&rok ile aç", "Grok ile aç")]
    [InlineData("Save && Run", "Save & Run")]
    [InlineData("Plain", "Plain")]
    public void Menu_accelerator_marks_are_removed_from_labels(string label, string expected) =>
        ContextMenu.ContextMenuPlanner.StripAccelerator(label).Should().Be(expected);

    private void SeedStartup(string executable, bool exists = true)
    {
        _f.SetString(RegistryRoot.CurrentUser, Run, "Tool", $"\"{executable}\" --background");
        if (exists)
        {
            _f.Files.AddFile(executable, 100);
        }
    }
}

internal static class RegistryKeyPathExtensions
{
    public static RegistryKeyPath Parent(this RegistryKeyPath key) =>
        new(key.Root, key.SubKey[..key.SubKey.LastIndexOf('\\')]);
}
