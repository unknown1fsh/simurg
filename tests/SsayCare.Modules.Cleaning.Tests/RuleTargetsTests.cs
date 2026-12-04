using SsayCare.Core.Actions;
using SsayCare.Testing;

namespace SsayCare.Modules.Cleaning.Tests;

public sealed class RuleTargetsTests
{
    private readonly InMemoryFileSystem _fs = new();
    private readonly ActionEnvironment _env;

    public RuleTargetsTests() => _env = new ActionEnvironment(
        TestOs.StandardUser,
        new UserFolders(@"C:\Users\u", @"C:\Users\u\AppData\Local", @"C:\Users\u\AppData\Roaming"),
        new SystemFolders(@"C:\Windows", @"C:\ProgramData"),
        _fs,
        null!,
        new RecordingFileOps(),
        null!,
        new FakeProcessQuery(),
        new FakeClock());

    [Fact]
    public void Rule_actions_declare_their_risk_and_stay_out_of_quick_clean()
    {
        var apps = Descriptor(CleaningModule.AppCaches);
        var imported = Descriptor(CleaningModule.ImportedRules);

        apps.Should().Match<ActionDescriptor>(static d => d.Risk == RiskLevel.Safe && d.Scope == ActionScope.CurrentUser);
        imported.Should().Match<ActionDescriptor>(static d =>
            d.Risk == RiskLevel.Moderate && d.Reversibility == Reversibility.ReversibleViaQuarantine && d.Scope == ActionScope.CurrentUser && d.RequiresRestorePoint);
        CleaningModule.QuickClean.Should().NotContain([CleaningModule.AppCaches, CleaningModule.ImportedRules]);
    }

    [Fact]
    public void App_cache_targets_resolve_into_the_callers_appdata()
    {
        var targets = RuleTargets.AppCaches(_env);

        targets.Should().NotBeEmpty();
        targets.Should().OnlyContain(static t => t.Key.StartsWith("apps.", StringComparison.Ordinal) && t.SelectedByDefault && t.BlockingProcesses.Count > 0);
        targets.SelectMany(static t => t.Roots).Should().OnlyContain(static r => r.StartsWith(@"C:\Users\u\AppData\", StringComparison.Ordinal));
    }

    [Fact]
    public void Imported_rules_come_from_the_callers_file_and_are_never_preselected()
    {
        _fs.AddTextFile(RuleTargets.ImportedFile(_env.User), """
            { "version": 1, "rules": [
              { "id": "w2.thing", "name": "Thing Cache", "risk": "Moderate", "mode": "Quarantine",
                "roots": [ { "base": "LocalAppData", "path": "Thing/cache" } ], "patterns": [ "*.tmp" ], "recursive": false }
            ] }
            """);

        var target = RuleTargets.Imported(_env, _fs).Should().ContainSingle().Subject;

        target.Key.Should().Be("imported.w2.thing");
        target.Roots.Should().Equal(@"C:\Users\u\AppData\Local\Thing\cache");
        target.Title.Args.Should().Equal("Thing Cache");
        target.SelectedByDefault.Should().BeFalse();
        target.Mode.Should().Be(CleanupMode.Quarantine);
        target.Recursive.Should().BeFalse();
    }

    [Theory]
    [InlineData("""{ "version": 1, "rules": [ { "id": "x", "risk": "Moderate", "mode": "Quarantine", "roots": [ { "base": "LocalAppData", "path": "../../../Windows" } ] } ] }""")]
    [InlineData("""{ "version": 1, "rules": [ { "id": "x", "risk": "Safe", "mode": "Delete", "roots": [ { "base": "LocalAppData", "path": "ok" } ] }, { "id": "y", "risk": "Expert", "mode": "Quarantine", "roots": [ { "base": "LocalAppData", "path": "a" } ] } ] }""")]
    [InlineData("not json")]
    public void A_tampered_or_invalid_file_produces_no_targets_at_all(string content)
    {
        _fs.AddTextFile(RuleTargets.ImportedFile(_env.User), content);

        RuleTargets.Imported(_env, _fs).Should().BeEmpty();
    }

    [Fact]
    public void No_file_means_no_targets() => RuleTargets.Imported(_env, _fs).Should().BeEmpty();

    private static ActionDescriptor Descriptor(string id) => CleaningModule.Providers.Single(p => p.Descriptor.Id.Value == id).Descriptor;
}
