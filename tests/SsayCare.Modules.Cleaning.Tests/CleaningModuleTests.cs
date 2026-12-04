using SsayCare.Core.Actions;
using SsayCare.Core.Primitives;
using SsayCare.Testing;

namespace SsayCare.Modules.Cleaning.Tests;

public sealed class CleaningModuleTests : IAsyncLifetime
{
    private CleaningFixture _f = null!;

    public async ValueTask InitializeAsync() => _f = await CleaningFixture.CreateAsync();

    public ValueTask DisposeAsync() => _f.DisposeAsync();

    [Fact]
    public void Action_ids_are_unique() =>
        CleaningModule.Providers.Select(static p => p.Descriptor.Id).Should().OnlyHaveUniqueItems();

    [Fact]
    public void Quick_clean_contains_only_safe_user_scope_actions()
    {
        var quick = CleaningModule.Providers.Where(p => CleaningModule.QuickClean.Contains(p.Descriptor.Id.Value)).ToList();

        quick.Should().HaveCount(CleaningModule.QuickClean.Count);
        quick.Should().OnlyContain(p => p.Descriptor.Risk == RiskLevel.Safe && p.Descriptor.Scope == ActionScope.CurrentUser);
    }

    [Fact]
    public void Prefetch_is_never_a_cleaning_target()
    {
        var env = _f.Environment();
        var all = new[] { SystemTargets.UserTemp(env), SystemTargets.WindowsTemp(env), SystemTargets.ThumbnailCache(env), SystemTargets.ShaderCache(env), SystemTargets.MemoryDumps(env) }
            .SelectMany(static t => t)
            .SelectMany(static t => t.Roots);

        all.Should().NotContain(r => r.Contains("Prefetch", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Her eylem, gerçek dosya sistemi üzerinde (temizlenecek bir şey olmasa da) yan etkisiz analiz yapar.</summary>
    [Fact]
    public async Task Every_registered_action_analyzes_without_side_effects()
    {
        _f.File(@"profile\AppData\Local\Temp\old.tmp");
        _f.File(@"profile\AppData\Local\Google\Chrome\User Data\Default\Preferences");
        _f.File(@"profile\AppData\Local\Google\Chrome\User Data\Default\Cache\Cache_Data\data_0");
        _f.File(@"profile\AppData\Local\Google\Chrome\User Data\Default\History");

        foreach (var provider in CleaningModule.Providers.Where(static p => p.Descriptor.Scope == ActionScope.CurrentUser))
        {
            var registry = new InMemoryRegistry();
            var ops = new RecordingFileOps();
            await ActionContract.AssertAnalyzeIsSideEffectFreeAsync(provider.Create(_f.Environment(ops)), _f.AnalysisContext(registry), registry, ops);
        }

        File.Exists(_f.Temp.Combine(@"profile\AppData\Local\Temp\old.tmp")).Should().BeTrue();
    }

    [Fact]
    public async Task Browser_history_is_offered_but_not_preselected()
    {
        _f.File(@"profile\AppData\Local\Google\Chrome\User Data\Default\Preferences");
        _f.File(@"profile\AppData\Local\Google\Chrome\User Data\Default\History");
        var provider = CleaningModule.Providers.Single(static p => p.Descriptor.Id.Value == CleaningModule.BrowserHistory);

        var analysis = await provider.Create(_f.Environment()).AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);

        var finding = analysis.Findings.Should().ContainSingle().Subject;
        finding.Id.Should().Be(new FindingId("chrome.default.history"));
        finding.SelectedByDefault.Should().BeFalse();
        provider.Descriptor.Reversibility.Should().Be(Reversibility.ReversibleViaQuarantine);
    }
}
