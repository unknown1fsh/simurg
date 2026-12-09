using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Safety.Journal;
using SsayCare.Safety.RegistryBackup;
using SsayCare.Testing;

namespace SsayCare.Modules.Toolbox.Tests;

public sealed class RepairActionTests : IAsyncLifetime
{
    private readonly TempDirectory _temp = new();
    private readonly FakeSystemControls _controls = new();
    private readonly FakeClock _clock = new(DateTimeOffset.UtcNow);
    private SqliteChangeJournal _journal = null!;

    public async ValueTask InitializeAsync() =>
        _journal = await SqliteChangeJournal.OpenAsync(_temp.Combine("journal.db"), _clock, CancellationToken.None);

    public ValueTask DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _temp.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public void Every_repair_is_a_machine_action_and_risky_ones_need_a_restore_point()
    {
        ToolboxModule.Providers.Where(static p => p.Descriptor.Id.Value.StartsWith("toolbox.repair.", StringComparison.Ordinal))
            .Should().HaveCount(7).And.OnlyContain(static p => p.Descriptor.Scope == ActionScope.Machine && p.Descriptor.Category == ActionCategory.Toolbox);
        ToolboxModule.Providers.Where(static p => p.Descriptor.Risk > RiskLevel.Safe).Should().OnlyContain(static p => p.Descriptor.RequiresRestorePoint);
        Descriptor(ToolboxModule.NetworkReset).RequiresReboot.Should().BeTrue();
        Descriptor(ToolboxModule.WindowsUpdateReset).Risk.Should().Be(RiskLevel.Moderate);
    }

    [Fact]
    public async Task Analysis_runs_nothing_and_selects_nothing()
    {
        var action = Create(ToolboxModule.Sfc);

        var analysis = await action.AnalyzeAsync(Context(), new Progress<ActionProgress>(), CancellationToken.None);

        analysis.Findings.Should().ContainSingle().Which.SelectedByDefault.Should().BeFalse();
        _controls.Repair.Runs.Should().BeEmpty();
    }

    [Fact]
    public async Task Applying_runs_the_tool_streams_its_output_and_journals_the_run()
    {
        var lines = new List<string?>();
        var (result, changeset) = await ApplyAsync(ToolboxModule.Dism, new SyncProgress(p => lines.Add(p.CurrentItem)));

        _controls.Repair.Runs.Should().Equal((RepairTool.ComponentStoreRepair, (char?)null));
        result.Items.Should().ContainSingle().Which.Status.Should().Be(ItemStatus.Applied);
        lines.Should().Contain(["line 1", "line 2"]);
        var entries = await _journal.GetEntriesAsync(changeset, CancellationToken.None);
        entries.Should().ContainSingle().Which.Record.Should().Be(new MaintenanceRun(nameof(RepairTool.ComponentStoreRepair), nameof(RepairTool.ComponentStoreRepair)));
    }

    [Fact]
    public async Task Disk_tools_offer_one_finding_per_fixed_volume()
    {
        _controls.Storage.Volumes.Add(new VolumeHealth('C', MediaKind.Ssd, "SSD", "Healthy", null, null, null, 500));
        _controls.Storage.Volumes.Add(new VolumeHealth('D', MediaKind.Hdd, "HDD", "Healthy", null, null, null, 500));

        var (result, _) = await ApplyAsync(ToolboxModule.ChkdskScan);

        result.Items.Should().HaveCount(2);
        _controls.Repair.Runs.Should().Equal((RepairTool.DiskScan, 'C'), (RepairTool.DiskScan, 'D'));
    }

    [Fact]
    public async Task A_failing_tool_is_reported_with_its_exit_code()
    {
        _controls.Repair.ExitCode = 87;

        var (result, _) = await ApplyAsync(ToolboxModule.PrintQueue);

        var item = result.Items.Single();
        item.Status.Should().Be(ItemStatus.Failed);
        item.Message!.Args.Should().Equal("87");
    }

    [Theory]
    [InlineData(1u, 1, 0)]
    [InlineData(0u, 0, 1)]
    public async Task Hibernation_offers_only_the_opposite_of_the_current_state(uint enabled, int off, int on)
    {
        _controls.Registry.SetValue(
            new RegistryValuePath(new RegistryKeyPath(RegistryRoot.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power"), "HibernateEnabled"),
            RegistryValue.FromDWord(enabled));

        (await Create(ToolboxModule.HibernationOff).AnalyzeAsync(Context(), new Progress<ActionProgress>(), CancellationToken.None)).Findings.Should().HaveCount(off);
        (await Create(ToolboxModule.HibernationOn).AnalyzeAsync(Context(), new Progress<ActionProgress>(), CancellationToken.None)).Findings.Should().HaveCount(on);
    }

    private static ActionDescriptor Descriptor(string id) => ToolboxModule.Providers.Single(p => p.Descriptor.Id.Value == id).Descriptor;

    private IMaintenanceAction Create(string id) =>
        ToolboxModule.Providers.Single(p => p.Descriptor.Id.Value == id).Create(new ActionEnvironment(
            TestOs.Admin,
            new UserFolders(@"C:\Users\u", @"C:\Users\u\AppData\Local", @"C:\Users\u\AppData\Roaming"),
            new SystemFolders(@"C:\Windows", @"C:\ProgramData"),
            new InMemoryFileSystem(),
            null!,
            new RecordingFileOps(),
            null!,
            new FakeProcessQuery(),
            _clock,
            _controls.Build(new RegistryWritePolicy())));

    private AnalysisContext Context() => new(new InMemoryFileSystem(), _controls.Registry, TestOs.Win11Pro24H2, _clock, TestOs.Admin);

    private async Task<(ApplyResult Result, ChangesetId Changeset)> ApplyAsync(string id, IProgress<ActionProgress>? progress = null)
    {
        var action = Create(id);
        var analysis = await action.AnalyzeAsync(Context(), new Progress<ActionProgress>(), CancellationToken.None);
        var changeset = await _journal.BeginChangesetAsync(new ChangesetInfo(action.Descriptor.Id, analysis.Id, action.Descriptor.Scope, TestOs.Admin.Sid), CancellationToken.None);
        var plan = ApplyPlan.Create(action.Descriptor, analysis, analysis.Findings.Select(static f => f.Id).ToList(), changeset, new ApplyOptions(AcknowledgeIrreversible: true, ProceedWithoutNewRestorePoint: true));
        var result = await action.ApplyAsync(plan, _journal, progress ?? new Progress<ActionProgress>(), CancellationToken.None);
        return (result, changeset);
    }

    private sealed class SyncProgress(Action<ActionProgress> report) : IProgress<ActionProgress>
    {
        public void Report(ActionProgress value) => report(value);
    }
}
