using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Findings;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Safety.Journal;
using SsayCare.Safety.RegistryBackup;
using SsayCare.Testing;

namespace SsayCare.Modules.Updates.Tests;

public sealed class DriverUpdateActionTests : IAsyncLifetime
{
    private const string Gpu = "11111111-2222-3333-4444-555555555555";
    private const string Net = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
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
    public void Driver_updates_are_a_moderate_machine_action_behind_a_restore_point()
    {
        var descriptor = UpdatesModule.Providers.Single().Descriptor;

        descriptor.Id.Value.Should().Be(UpdatesModule.Drivers);
        descriptor.Should().Match<ActionDescriptor>(static d =>
            d.Scope == ActionScope.Machine && d.Risk == RiskLevel.Moderate && d.RequiresRestorePoint && d.Category == ActionCategory.Updates);
    }

    [Fact]
    public async Task Analysis_lists_offered_drivers_installs_nothing_and_selects_nothing()
    {
        _controls.Updates.Drivers.Add(Driver(Gpu, "Intel - Display - 31.0"));
        _controls.Updates.Drivers.Add(Driver("not-a-guid", "Broken"));

        var analysis = await Create().AnalyzeAsync(Context(), new Progress<ActionProgress>(), CancellationToken.None);

        analysis.Findings.Should().ContainSingle().Which.Should().Match<Finding>(static f => !f.SelectedByDefault && f.Id.Value == "driver:" + Gpu);
        analysis.Findings[0].Why.Args.Should().Equal("Intel", "Display", "2026-10-01");
        _controls.Updates.Installs.Should().BeEmpty();
    }

    [Fact]
    public async Task Only_selected_drivers_are_installed_by_id_and_revision_and_each_run_is_journaled()
    {
        _controls.Updates.Drivers.Add(Driver(Gpu, "GPU", revision: 7));
        _controls.Updates.Drivers.Add(Driver(Net, "NIC"));

        var (result, changeset) = await ApplyAsync(static f => f.Id.Value.EndsWith(Gpu, StringComparison.Ordinal));

        _controls.Updates.Installs.Should().Equal((Gpu, 7));
        result.Items.Should().ContainSingle().Which.Status.Should().Be(ItemStatus.Applied);
        var entries = await _journal.GetEntriesAsync(changeset, CancellationToken.None);
        entries.Should().ContainSingle().Which.Record.Should().Be(new MaintenanceRun("WindowsUpdate.Driver", "GPU"));
    }

    [Fact]
    public async Task Firmware_is_high_risk_because_a_restore_point_cannot_undo_it()
    {
        _controls.Updates.Drivers.Add(Driver(Gpu, "Lenovo - Firmware - 1.39") with { DriverClass = "Firmware", DriverManufacturer = "Lenovo" });

        var analysis = await Create().AnalyzeAsync(Context(), new Progress<ActionProgress>(), CancellationToken.None);

        var finding = analysis.Findings.Single();
        finding.Risk.Should().Be(RiskLevel.High);
        finding.Why.Should().Be(new LocalizedText("updates.drivers.why-firmware", ["Lenovo"]));
    }

    [Theory]
    [InlineData(UpdateOperationResult.Succeeded, true, true, ItemStatus.Applied, "updates.result.reboot")]
    [InlineData(UpdateOperationResult.NotStarted, false, false, ItemStatus.Skipped, "updates.result.eula")]
    [InlineData(UpdateOperationResult.NotStarted, true, false, ItemStatus.Skipped, "updates.result.gone")]
    [InlineData(UpdateOperationResult.Failed, true, false, ItemStatus.Failed, "updates.result.failed")]
    public void Install_results_map_to_honest_outcomes(UpdateOperationResult code, bool eulaAccepted, bool reboot, ItemStatus status, string message)
    {
        var update = Driver(Gpu, "GPU") with { EulaAccepted = eulaAccepted };

        var outcome = DriverUpdateAction.Outcome(new FindingId("driver:x"), update, new UpdateInstallResult(Gpu, code, unchecked((int)0x80240022), reboot));

        outcome.Status.Should().Be(status);
        outcome.Message!.Key.Should().Be(message);
    }

    private static AvailableUpdate Driver(string id, string title, int revision = 1) =>
        new(id, revision, title, "Display", "Intel", new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero), 1000, EulaAccepted: true);

    private IMaintenanceAction Create() =>
        UpdatesModule.Providers.Single().Create(new ActionEnvironment(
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

    private async Task<(ApplyResult Result, ChangesetId Changeset)> ApplyAsync(Func<Finding, bool> select)
    {
        var action = Create();
        var analysis = await action.AnalyzeAsync(Context(), new Progress<ActionProgress>(), CancellationToken.None);
        var changeset = await _journal.BeginChangesetAsync(new ChangesetInfo(action.Descriptor.Id, analysis.Id, action.Descriptor.Scope, TestOs.Admin.Sid), CancellationToken.None);
        var plan = ApplyPlan.Create(action.Descriptor, analysis, analysis.Findings.Where(select).Select(static f => f.Id).ToList(), changeset, new ApplyOptions(AcknowledgeIrreversible: true, ProceedWithoutNewRestorePoint: true));
        var result = await action.ApplyAsync(plan, _journal, new Progress<ActionProgress>(), CancellationToken.None);
        return (result, changeset);
    }
}
