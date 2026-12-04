using Microsoft.Extensions.Logging.Abstractions;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Findings;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Core.Safety;
using SsayCare.Platform.FileSystem;
using SsayCare.Safety.Journal;
using SsayCare.Safety.Paths;
using SsayCare.Safety.Quarantine;
using SsayCare.Safety.RegistryBackup;
using SsayCare.Safety.Rollback;
using SsayCare.Testing;

namespace SsayCare.Modules.Toolbox.Tests;

/// <summary>Gerçek dosya sistemi (geçici dizin), gerçek karantina ve journal; registry bellekte.</summary>
public sealed class LeftoverActionTests : IAsyncLifetime
{
    private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private readonly TempDirectory _temp = new();
    private readonly FakeSystemControls _controls = new();
    private readonly FakeProcessQuery _processes = new();
    private readonly FakeClock _clock = new(DateTimeOffset.UtcNow);
    private SqliteChangeJournal _journal = null!;
    private PathPolicy _policy = null!;
    private QuarantineStore _quarantine = null!;

    private string ProgramFiles => _temp.Combine("pf");

    private string ProgramData => _temp.Combine("pd");

    public async ValueTask InitializeAsync()
    {
        _journal = await SqliteChangeJournal.OpenAsync(_temp.Combine("journal.db"), _clock, CancellationToken.None);
        _policy = new PathPolicy(new ProtectedLocations([_temp.Combine("store")], [], @"C:\Windows", [@"C:\Windows\Temp"], []));
        _quarantine = new QuarantineStore(new SecureFileOps(), new QuarantineOptions(_temp.Combine("store"), ".q", TimeSpan.FromDays(7), false), _clock);
        Directory.CreateDirectory(ProgramFiles);
        Directory.CreateDirectory(ProgramData);
    }

    public ValueTask DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _temp.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public void Leftover_actions_exist_for_the_user_and_the_machine_and_need_a_restore_point()
    {
        var providers = ToolboxModule.Providers.Where(static p => p.Descriptor.Id.Value.StartsWith("toolbox.leftovers.", StringComparison.Ordinal)).ToList();

        providers.Select(static p => p.Descriptor.Scope).Should().BeEquivalentTo([ActionScope.CurrentUser, ActionScope.Machine]);
        providers.Should().OnlyContain(static p => p.Descriptor.Risk == RiskLevel.Moderate && p.Descriptor.RequiresRestorePoint);
    }

    [Fact]
    public async Task Without_a_hint_nothing_is_offered()
    {
        Arrange();

        var analysis = await Create().AnalyzeAsync(Context(hint: null), new Progress<ActionProgress>(), CancellationToken.None);

        analysis.Findings.Should().BeEmpty();
    }

    [Fact]
    public async Task An_exact_match_is_low_risk_and_preselected()
    {
        Arrange();

        var analysis = await Create().AnalyzeAsync(Context(hint: "Contoso App"), new Progress<ActionProgress>(), CancellationToken.None);

        analysis.Findings.Select(static f => f.Evidence[0].Subject).Should().BeEquivalentTo(
            Path.Combine(ProgramFiles, "Contoso App"), @"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Contoso App");
        analysis.Findings.Should().OnlyContain(static f => f.Risk == RiskLevel.Low && f.SelectedByDefault);
    }

    [Fact]
    public async Task A_partial_match_is_shown_but_not_selected()
    {
        Arrange();

        var analysis = await Create().AnalyzeAsync(Context(hint: "Woodgrove Bank Suite"), new Progress<ActionProgress>(), CancellationToken.None);

        analysis.Findings.Should().ContainSingle().Which.Should().Match<Finding>(static f =>
            f.Risk == RiskLevel.Moderate && !f.SelectedByDefault && f.Evidence[0].Subject.EndsWith("Woodgrove", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Fabrikam Tool")]
    [InlineData("Northwind")]
    [InlineData("Common Files")]
    [InlineData("Microsoft Thing")]
    public async Task A_hint_cannot_reach_something_in_use_or_protected(string hint)
    {
        Arrange();

        var analysis = await Create().AnalyzeAsync(Context(hint), new Progress<ActionProgress>(), CancellationToken.None);

        analysis.Findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Removed_leftovers_come_back_with_rollback()
    {
        Arrange();
        var action = Create();
        var analysis = await action.AnalyzeAsync(Context(hint: "Contoso App"), new Progress<ActionProgress>(), CancellationToken.None);
        var changeset = await _journal.BeginChangesetAsync(new ChangesetInfo(action.Descriptor.Id, analysis.Id, action.Descriptor.Scope, TestOs.Admin.Sid), CancellationToken.None);
        var plan = ApplyPlan.Create(
            action.Descriptor, analysis, analysis.Findings.Where(static f => f.SelectedByDefault).Select(static f => f.Id).ToList(), changeset,
            new ApplyOptions(AcknowledgeIrreversible: true, ProceedWithoutNewRestorePoint: true));

        var result = await action.ApplyAsync(plan, _journal, new Progress<ActionProgress>(), CancellationToken.None);
        await _journal.CompleteChangesetAsync(changeset, ChangesetOutcome.Completed, CancellationToken.None);

        result.Items.Should().HaveCount(2).And.OnlyContain(static i => i.Status == ItemStatus.Applied);
        File.Exists(Path.Combine(ProgramFiles, "Contoso App", "sub", "x.dat")).Should().BeFalse();
        _controls.Registry.KeyExists(ContosoKey).Should().BeFalse();
        File.Exists(Path.Combine(ProgramData, "Woodgrove", "w.dat")).Should().BeTrue();

        var reverter = new ChangeReverter(_controls.Registry, new RegistryWritePolicy(), new RegistryBackupStore(_temp.Combine("cs")), _quarantine, _policy, new FakeServiceManager(), new FakeScheduledTaskManager());
        var rollback = await new RollbackService(_journal, reverter, NullLogger<RollbackService>.Instance).RollbackAsync(changeset, null, CancellationToken.None);

        rollback.Failed.Should().Be(0);
        File.ReadAllText(Path.Combine(ProgramFiles, "Contoso App", "sub", "x.dat")).Should().Be("x");
        _controls.Registry.GetValue(new RegistryValuePath(ContosoKey, "Path")).Should().Be(RegistryValue.FromString("c"));
    }

    private static RegistryKeyPath ContosoKey => new(RegistryRoot.LocalMachine, @"SOFTWARE\Contoso\Contoso App");

    private void Arrange()
    {
        _temp.CreateFile(@"pf\Contoso App\app.dat", "a");
        _temp.CreateFile(@"pf\Contoso App\sub\x.dat", "x");
        _temp.CreateFile(@"pf\Fabrikam Tool\tool.exe", "t");
        _temp.CreateFile(@"pf\Common Files\shared.dll", "s");
        _temp.CreateFile(@"pf\Northwind\n.exe", "n");
        _temp.CreateFile(@"pd\Woodgrove\w.dat", "w");
        _processes.ExecutablePaths.Add(Path.Combine(ProgramFiles, "Northwind", "n.exe"));

        var fabrikam = new RegistryKeyPath(RegistryRoot.LocalMachine, Uninstall + @"\FabrikamTool");
        _controls.Registry.SetValue(new RegistryValuePath(fabrikam, "DisplayName"), RegistryValue.FromString("Fabrikam Tool"));
        _controls.Registry.SetValue(new RegistryValuePath(fabrikam, "Publisher"), RegistryValue.FromString("Fabrikam"));
        _controls.Registry.SetValue(new RegistryValuePath(fabrikam, "InstallLocation"), RegistryValue.FromString(Path.Combine(ProgramFiles, "Fabrikam Tool")));
        _controls.Registry.SetValue(new RegistryValuePath(fabrikam, "UninstallString"), RegistryValue.FromString(Path.Combine(ProgramFiles, "Fabrikam Tool", "uninstall.exe")));
        _controls.Registry.SetValue(new RegistryValuePath(ContosoKey, "Path"), RegistryValue.FromString("c"));
        _controls.Registry.SetValue(new RegistryValuePath(new RegistryKeyPath(RegistryRoot.LocalMachine, @"SOFTWARE\Fabrikam\Tool"), "x"), RegistryValue.FromDWord(1));
        _controls.Registry.SetValue(new RegistryValuePath(new RegistryKeyPath(RegistryRoot.LocalMachine, @"SOFTWARE\Microsoft\Thing"), "x"), RegistryValue.FromDWord(1));
    }

    private IMaintenanceAction Create() =>
        ToolboxModule.Providers.Single(static p => p.Descriptor.Id.Value == ToolboxModule.LeftoversMachine).Create(new ActionEnvironment(
            TestOs.Admin,
            new UserFolders(_temp.Combine("profile"), _temp.Combine("profile", "Local"), _temp.Combine("profile", "Roaming")),
            new SystemFolders(@"C:\Windows", ProgramData, ProgramFiles),
            new WindowsFileSystem(),
            _policy,
            new SecureFileOps(),
            _quarantine,
            _processes,
            _clock,
            _controls.Build(new RegistryWritePolicy()) with { KeyBackup = new RegistryKeyBackup(_controls.Registry, new RegistryBackupStore(_temp.Combine("cs"))) }));

    private AnalysisContext Context(string? hint) =>
        new(new WindowsFileSystem(), _controls.Registry, TestOs.Win11Pro24H2, _clock, TestOs.Admin) { Hint = hint is null ? null : new AnalysisHint(hint) };
}
