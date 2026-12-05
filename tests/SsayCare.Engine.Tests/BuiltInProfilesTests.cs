using SsayCare.Core.Actions;
using SsayCare.Modules.Cleaning;
using SsayCare.Modules.Optimization;
using SsayCare.Modules.Privacy;
using SsayCare.Modules.Toolbox;
using SsayCare.Modules.Updates;
using SsayCare.Rules;

namespace SsayCare.Engine.Tests;

public sealed class BuiltInProfilesTests
{
    private static readonly Dictionary<string, ActionDescriptor> Registered =
        new[] { CleaningModule.Providers, OptimizationModule.Providers, PrivacyModule.Providers, ToolboxModule.Providers, UpdatesModule.Providers }
            .SelectMany(static p => p).Select(static p => p.Descriptor).ToDictionary(static d => d.Id.Value);

    [Fact]
    public void Every_built_in_profile_names_only_registered_actions() =>
        MaintenanceProfiles.BuiltIn.SelectMany(static p => p.Actions).Should().OnlyContain(a => Registered.ContainsKey(a.Value));

    [Fact]
    public void The_safe_profile_is_the_quick_clean_list() =>
        MaintenanceProfiles.BuiltIn.Single(static p => p.Id == MaintenanceProfiles.Safe).Actions.Select(static a => a.Value)
            .Should().Equal(CleaningModule.QuickClean);

    [Fact]
    public void The_safe_profile_contains_only_safe_actions() =>
        MaintenanceProfiles.BuiltIn.Single(static p => p.Id == MaintenanceProfiles.Safe).Actions
            .Should().OnlyContain(a => Registered[a.Value].Risk == RiskLevel.Safe);
}
