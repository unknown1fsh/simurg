using Microsoft.Extensions.Logging.Abstractions;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Safety.Journal;
using SsayCare.Safety.RegistryBackup;
using SsayCare.Safety.Rollback;
using SsayCare.Testing;

namespace SsayCare.Modules.Toolbox.Tests;

public sealed class RegistryOrphanActionTests : IAsyncLifetime
{
    private const string AppPaths = @"Software\Microsoft\Windows\CurrentVersion\App Paths";
    private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string MuiCache = @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache";

    private readonly TempDirectory _temp = new();
    private readonly FakeSystemControls _controls = new();
    private readonly InMemoryFileSystem _files = new();
    private readonly FakeClock _clock = new(DateTimeOffset.UtcNow);
    private SqliteChangeJournal _journal = null!;

    public async ValueTask InitializeAsync()
    {
        _journal = await SqliteChangeJournal.OpenAsync(_temp.Combine("journal.db"), _clock, CancellationToken.None);
        _files.AddFile(@"C:\Program Files\Live\live.exe", 1);
    }

    public ValueTask DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _temp.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Only_entries_whose_file_is_certainly_missing_are_offered_and_none_is_preselected()
    {
        Set(RegistryRoot.LocalMachine, AppPaths + @"\gone.exe", string.Empty, @"C:\Program Files\Gone\gone.exe");
        Set(RegistryRoot.LocalMachine, AppPaths + @"\live.exe", string.Empty, @"""C:\Program Files\Live\live.exe""");
        Set(RegistryRoot.LocalMachine, AppPaths + @"\usb.exe", string.Empty, @"E:\Portable\usb.exe");
        Set(RegistryRoot.LocalMachine, AppPaths + @"\system.exe", string.Empty, @"C:\Windows\System32\missing.exe");
        Set(RegistryRoot.LocalMachine, AppPaths + @"\unknown.exe", string.Empty, @"%SOMEWHERE%\unknown.exe");
        Set(RegistryRoot.LocalMachine, AppPaths + @"\relative.exe", string.Empty, "relative.exe");

        var analysis = await AnalyzeAsync(Create(ToolboxModule.RegistryMachine));

        var finding = analysis.Findings.Should().ContainSingle().Subject;
        finding.SelectedByDefault.Should().BeFalse();
        finding.Evidence.Select(static e => e.Subject).Should().Contain(@"C:\Program Files\Gone\gone.exe");
    }

    [Fact]
    public async Task A_folder_that_cannot_be_listed_is_not_proof_of_a_missing_file()
    {
        _files.AddDirectory(@"C:\Locked");
        Set(RegistryRoot.LocalMachine, AppPaths + @"\x.exe", string.Empty, @"C:\Locked\x.exe");

        (await AnalyzeAsync(Create(ToolboxModule.RegistryMachine))).Findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Uninstall_entries_are_kept_for_msi_products_and_when_the_install_folder_exists()
    {
        AddProgram("Gone", @"C:\Program Files\Gone\uninstall.exe", @"C:\Program Files\Gone");
        AddProgram("StillThere", @"C:\Program Files\Live\uninstall.exe", @"C:\Program Files\Live\");
        AddProgram("Msi", @"C:\Program Files\Gone\uninstall.exe", null);
        _controls.Registry.SetValue(new RegistryValuePath(Key(RegistryRoot.LocalMachine, Uninstall + @"\Msi"), "WindowsInstaller"), RegistryValue.FromDWord(1));

        var analysis = await AnalyzeAsync(Create(ToolboxModule.RegistryMachine));

        analysis.Findings.Should().ContainSingle().Which.Title.Args.Should().Equal("Gone");
    }

    [Fact]
    public async Task Removed_keys_and_values_come_back_with_rollback()
    {
        Set(RegistryRoot.CurrentUser, AppPaths + @"\gone.exe", string.Empty, @"C:\Program Files\Gone\gone.exe");
        Set(RegistryRoot.CurrentUser, @"Software\Classes\Applications\gone.exe\shell\open\command", string.Empty, @"""C:\Program Files\Gone\gone.exe"" ""%1""");
        Set(RegistryRoot.CurrentUser, MuiCache, @"C:\Program Files\Gone\gone.exe.FriendlyAppName", "Gone");
        Set(RegistryRoot.CurrentUser, MuiCache, @"C:\Program Files\Live\live.exe.FriendlyAppName", "Live");
        var before = _controls.Registry.Snapshot();
        var action = Create(ToolboxModule.RegistryUser);

        var (result, changeset) = await ApplyAsync(action, await AnalyzeAsync(action));

        result.Items.Should().HaveCount(3).And.OnlyContain(static i => i.Status == ItemStatus.Applied);
        _controls.Registry.KeyExists(Key(RegistryRoot.CurrentUser, AppPaths + @"\gone.exe")).Should().BeFalse();
        _controls.Registry.GetValueNames(Key(RegistryRoot.CurrentUser, MuiCache)).Should().ContainSingle();

        var reverter = new ChangeReverter(_controls.Registry, new RegistryWritePolicy(), new RegistryBackupStore(_temp.Combine("cs")), null!, null!, new FakeServiceManager(), new FakeScheduledTaskManager());
        var rollback = await new RollbackService(_journal, reverter, NullLogger<RollbackService>.Instance).RollbackAsync(changeset, null, CancellationToken.None);

        rollback.Failed.Should().Be(0);
        _controls.Registry.Snapshot().Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task An_entry_whose_program_came_back_after_the_analysis_is_skipped()
    {
        Set(RegistryRoot.LocalMachine, AppPaths + @"\gone.exe", string.Empty, @"C:\Program Files\Gone\gone.exe");
        var action = Create(ToolboxModule.RegistryMachine);
        var analysis = await AnalyzeAsync(action);
        _files.AddFile(@"C:\Program Files\Gone\gone.exe", 1);

        var (result, _) = await ApplyAsync(action, analysis);

        result.Items.Should().ContainSingle().Which.Status.Should().Be(ItemStatus.Skipped);
        _controls.Registry.KeyExists(Key(RegistryRoot.LocalMachine, AppPaths + @"\gone.exe")).Should().BeTrue();
    }

    private static RegistryKeyPath Key(RegistryRoot root, string path) => new(root, path);

    private void Set(RegistryRoot root, string key, string name, string value) =>
        _controls.Registry.SetValue(new RegistryValuePath(Key(root, key), name), RegistryValue.FromString(value));

    private void AddProgram(string name, string uninstall, string? location)
    {
        Set(RegistryRoot.LocalMachine, Uninstall + "\\" + name, "DisplayName", name);
        Set(RegistryRoot.LocalMachine, Uninstall + "\\" + name, "UninstallString", uninstall);
        if (location is not null)
        {
            Set(RegistryRoot.LocalMachine, Uninstall + "\\" + name, "InstallLocation", location);
        }
    }

    private IMaintenanceAction Create(string id) =>
        ToolboxModule.Providers.Single(p => p.Descriptor.Id.Value == id).Create(new ActionEnvironment(
            TestOs.Admin,
            new UserFolders(@"C:\Users\u", @"C:\Users\u\AppData\Local", @"C:\Users\u\AppData\Roaming"),
            new SystemFolders(@"C:\Windows", @"C:\ProgramData"),
            _files,
            null!,
            new RecordingFileOps(),
            null!,
            new FakeProcessQuery(),
            _clock,
            _controls.Build(new RegistryWritePolicy()) with { KeyBackup = new RegistryKeyBackup(_controls.Registry, new RegistryBackupStore(_temp.Combine("cs"))) }));

    private Task<AnalysisResult> AnalyzeAsync(IMaintenanceAction action) =>
        action.AnalyzeAsync(new AnalysisContext(_files, _controls.Registry, TestOs.Win11Pro24H2, _clock, TestOs.Admin), new Progress<ActionProgress>(), CancellationToken.None);

    private async Task<(ApplyResult Result, ChangesetId Changeset)> ApplyAsync(IMaintenanceAction action, AnalysisResult analysis)
    {
        var changeset = await _journal.BeginChangesetAsync(new ChangesetInfo(action.Descriptor.Id, analysis.Id, action.Descriptor.Scope, TestOs.Admin.Sid), CancellationToken.None);
        var plan = ApplyPlan.Create(action.Descriptor, analysis, analysis.Findings.Select(static f => f.Id).ToList(), changeset, new ApplyOptions(AcknowledgeIrreversible: true, ProceedWithoutNewRestorePoint: true));
        var result = await action.ApplyAsync(plan, _journal, new Progress<ActionProgress>(), CancellationToken.None);
        await _journal.CompleteChangesetAsync(changeset, ChangesetOutcome.Completed, CancellationToken.None);
        return (result, changeset);
    }
}
