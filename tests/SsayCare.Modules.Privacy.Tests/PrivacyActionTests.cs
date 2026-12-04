using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Testing;

namespace SsayCare.Modules.Privacy.Tests;

public sealed class PrivacyActionTests : IAsyncLifetime
{
    private const string Explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer";
    private const string DataCollection = @"SOFTWARE\Policies\Microsoft\Windows\DataCollection";
    private PrivacyFixture _f = null!;

    public async ValueTask InitializeAsync() => _f = await PrivacyFixture.CreateAsync();

    public ValueTask DisposeAsync() => _f.DisposeAsync();

    [Fact]
    public void Action_ids_are_unique_privacy_actions_and_restrictive_policies_need_a_restore_point()
    {
        PrivacyModule.Providers.Should().OnlyHaveUniqueItems(static p => p.Descriptor.Id)
            .And.OnlyContain(static p => p.Descriptor.Category == ActionCategory.Privacy && p.Descriptor.Reversibility == Reversibility.FullyReversible);
        var restrictive = PrivacyModule.Providers.Single(static p => p.Descriptor.Id.Value == PrivacyModule.PoliciesRestrictive).Descriptor;
        restrictive.Risk.Should().Be(RiskLevel.Moderate);
        restrictive.RequiresRestorePoint.Should().BeTrue();
    }

    [Fact]
    public async Task Every_registered_action_analyzes_without_side_effects()
    {
        SeedTraces();
        foreach (var provider in PrivacyModule.Providers)
        {
            var ops = new RecordingFileOps();
            await ActionContract.AssertAnalyzeIsSideEffectFreeAsync(provider.Create(_f.Environment(ops)), _f.AnalysisContext(), _f.Registry, ops);
        }
    }

    [Fact]
    public async Task Registry_traces_are_deleted_value_by_value_and_restored_exactly()
    {
        SeedTraces();
        var before = _f.Registry.Snapshot();

        var (analysis, result, changeset) = await _f.AnalyzeAndApplyAsync(_f.Create(PrivacyModule.RegistryTraces));

        analysis.Findings.Select(static f => f.Id.Value).Should().BeEquivalentTo("trace:run-history", "trace:typed-paths", "trace:office-recent");
        analysis.Findings.Should().OnlyContain(static f => f.SelectedByDefault);
        result.Items.Should().OnlyContain(static i => i.Status == ItemStatus.Applied);
        _f.Get(RegistryRoot.CurrentUser, Explorer + @"\RunMRU", "a").Should().BeNull();
        _f.Get(RegistryRoot.CurrentUser, Explorer + @"\RunMRU", "MRUList").Should().BeNull();
        _f.Registry.KeyExists(new RegistryKeyPath(RegistryRoot.CurrentUser, Explorer + @"\RunMRU")).Should().BeTrue("only values are deleted");
        var entries = await _f.Journal.GetEntriesAsync(changeset, CancellationToken.None);
        entries.Should().HaveCount(5).And.OnlyContain(static e => e.Record is RegistryValueDeleted && e.State == ChangeState.Applied);

        var rollback = await _f.Rollback().RollbackAsync(changeset, null, CancellationToken.None);

        rollback.Failed.Should().Be(0);
        _f.Registry.Snapshot().Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task A_trace_value_changed_after_analysis_is_skipped_not_deleted()
    {
        SeedTraces();
        var action = _f.Create(PrivacyModule.RegistryTraces);
        var analysis = await action.AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);
        _f.SetString(RegistryRoot.CurrentUser, Explorer + @"\RunMRU", "a", "notepad");

        var changeset = await _f.Journal.BeginChangesetAsync(new ChangesetInfo(action.Descriptor.Id, analysis.Id, action.Descriptor.Scope, TestOs.Admin.Sid), CancellationToken.None);
        var plan = ApplyPlan.Create(action.Descriptor, analysis, [new FindingId("trace:run-history")], changeset, new ApplyOptions());
        var result = await action.ApplyAsync(plan, _f.Journal, new Progress<ActionProgress>(), CancellationToken.None);

        result.Items.Should().ContainSingle().Which.Status.Should().Be(ItemStatus.Skipped);
        _f.Get(RegistryRoot.CurrentUser, Explorer + @"\RunMRU", "b").Should().NotBeNull();
    }

    [Fact]
    public async Task Machine_policies_offer_only_unapplied_entries_and_select_only_recommended_ones()
    {
        _f.Registry.SetValue(Hklm(DataCollection, "AllowTelemetry"), RegistryValue.FromDWord(1));

        var analysis = await _f.Create(PrivacyModule.PoliciesMachine).AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);

        analysis.Findings.Select(static f => f.Id.Value).Should().NotContain("policy:telemetry").And.NotContain("policy:location");
        analysis.Findings.Single(static f => f.Id.Value == "policy:activity-history").SelectedByDefault.Should().BeTrue();
        analysis.Findings.Single(static f => f.Id.Value == "policy:error-reporting").SelectedByDefault.Should().BeFalse();
        analysis.Findings[0].Title.Args.Should().HaveCount(2);
        analysis.Findings[0].Title.Args.Where(static a => LocalizedText.TryGetResourceKey(a, out var _)).Should().HaveCount(2);
    }

    [Fact]
    public async Task Applying_policies_creates_keys_and_rollback_removes_them_again()
    {
        var before = _f.Registry.Snapshot();
        var action = _f.Create(PrivacyModule.PoliciesMachine);

        var (analysis, result, changeset) = await _f.AnalyzeAndApplyAsync(action, null);

        result.Items.Should().OnlyContain(static i => i.Status == ItemStatus.Applied);
        _f.Registry.GetValue(Hklm(DataCollection, "AllowTelemetry")).Should().Be(RegistryValue.FromDWord(1));
        (await action.VerifyAsync(result, CancellationToken.None)).Success.Should().BeTrue();

        var rollback = await _f.Rollback().RollbackAsync(changeset, null, CancellationToken.None);

        rollback.Failed.Should().Be(0);
        _f.Registry.Snapshot().Should().BeEquivalentTo(before);
        analysis.Findings.Should().NotBeEmpty();
    }

    [Fact]
    public async Task User_policy_writes_only_to_the_callers_hive()
    {
        var (_, result, _) = await _f.AnalyzeAndApplyAsync(_f.Create(PrivacyModule.PoliciesUser));

        result.Items.Should().ContainSingle().Which.Target.Should().StartWith("HKEY_CURRENT_USER");
    }

    private void SeedTraces()
    {
        _f.SetString(RegistryRoot.CurrentUser, Explorer + @"\RunMRU", "a", "cmd\\1");
        _f.SetString(RegistryRoot.CurrentUser, Explorer + @"\RunMRU", "b", "regedit\\1");
        _f.SetString(RegistryRoot.CurrentUser, Explorer + @"\RunMRU", "MRUList", "ab");
        _f.SetString(RegistryRoot.CurrentUser, Explorer + @"\TypedPaths", "url1", @"C:\Secret");
        _f.SetString(RegistryRoot.CurrentUser, @"Software\Microsoft\Office\16.0\Word\User MRU\ADAL_1\File MRU", "Item 1", "[F00000000][T01][O00000000]*C:\\doc.docx");
        _f.Registry.CreateKey(new RegistryKeyPath(RegistryRoot.CurrentUser, Explorer + @"\WordWheelQuery"));
    }

    private static RegistryValuePath Hklm(string key, string name) => new(new RegistryKeyPath(RegistryRoot.LocalMachine, key), name);
}
