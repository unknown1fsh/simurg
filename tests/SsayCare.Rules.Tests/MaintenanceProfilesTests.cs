using SsayCare.Core.Primitives;

namespace SsayCare.Rules.Tests;

public sealed class MaintenanceProfilesTests
{
    [Fact]
    public void Custom_profiles_round_trip_and_built_ins_are_never_written()
    {
        var custom = new MaintenanceProfile("weekly", "My weekly", [new ActionId("cleaning.system.user-temp"), new ActionId("cleaning.apps")]);

        var json = MaintenanceProfiles.Write([.. MaintenanceProfiles.BuiltIn, custom]);
        var read = MaintenanceProfiles.Read(json);

        read.Should().ContainSingle();
        read[0].Id.Should().Be("weekly");
        read[0].Name.Should().Be("My weekly");
        read[0].Actions.Should().Equal(custom.Actions);
        read[0].IsBuiltIn.Should().BeFalse();
    }

    [Theory]
    [InlineData("""{"version":1,"profiles":[{"id":"safe","name":"x","actions":["cleaning.apps"]}]}""")]
    [InlineData("""{"version":1,"profiles":[{"id":"Bad Id","name":"x","actions":["cleaning.apps"]}]}""")]
    [InlineData("""{"version":1,"profiles":[{"id":"a","name":"","actions":["cleaning.apps"]}]}""")]
    [InlineData("""{"version":1,"profiles":[{"id":"a","name":"x","actions":[]}]}""")]
    [InlineData("""{"version":1,"profiles":[{"id":"a","name":"x","actions":["C:\\Windows"]}]}""")]
    [InlineData("""{"version":1,"profiles":[{"id":"a","name":"x","actions":["cleaning.apps"],"command":"cmd"}]}""")]
    [InlineData("""{"version":2,"profiles":[]}""")]
    [InlineData("""{"version":1,"profiles":[{"id":"a","name":"x","actions":["cleaning.apps"]},{"id":"a","name":"y","actions":["cleaning.apps"]}]}""")]
    [InlineData("not json")]
    public void Invalid_or_unexpected_content_rejects_the_whole_file(string json)
    {
        var act = () => MaintenanceProfiles.Read(json);

        act.Should().Throw<RuleFormatException>();
    }

    [Fact]
    public void Built_in_profiles_start_from_the_safe_quick_clean_set()
    {
        MaintenanceProfiles.BuiltIn.Select(static p => p.Id).Should().Equal("safe", "balanced", "gamer", "developer");
        MaintenanceProfiles.BuiltIn.Should().OnlyContain(static p => p.IsBuiltIn && p.Actions.Count == p.Actions.Distinct().Count());
        var safe = MaintenanceProfiles.BuiltIn[0].Actions;
        MaintenanceProfiles.BuiltIn.Should().OnlyContain(p => safe.All(a => p.Actions.Contains(a)));
    }
}
