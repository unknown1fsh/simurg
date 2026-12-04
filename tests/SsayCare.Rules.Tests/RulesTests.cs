using SsayCare.Core.Actions;

namespace SsayCare.Rules.Tests;

public sealed class RulesTests
{
    private static readonly string[] LogPatterns = ["*.log", "*.txt"];
    private static readonly UserFolders User = new(@"C:\Users\u", @"C:\Users\u\AppData\Local", @"C:\Users\u\AppData\Roaming");

    [Fact]
    public void The_built_in_pack_loads_and_every_root_stays_in_the_callers_appdata()
    {
        var pack = BuiltInRules.Apps;

        pack.Rules.Should().NotBeEmpty();
        pack.Rules.Should().OnlyContain(static r => r.Risk == RiskLevel.Safe && r.Mode == RuleMode.Delete && r.BlockingProcesses.Count > 0);
        pack.Rules.SelectMany(static r => r.Roots).Select(static r => r.Resolve(User)).Should().OnlyContain(static p => p != null && p.StartsWith(@"C:\Users\u\AppData\", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(@"..\..\Windows")]
    [InlineData(@"a\..\..\x")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"\\server\share")]
    [InlineData(@"\Windows")]
    [InlineData(@"Profiles\*\cache")]
    [InlineData(@"a\.\b")]
    [InlineData(@"a\b.")]
    [InlineData("")]
    public void Paths_that_could_leave_the_base_folder_are_rejected(string path)
    {
        var read = () => RulePackReader.Read(Pack($$"""{ "id": "x", "risk": "Safe", "mode": "Delete", "roots": [ { "base": "LocalAppData", "path": {{Json(path)}} } ] }"""), RuleLimits.Imported);

        read.Should().Throw<RuleFormatException>();
    }

    [Theory]
    [InlineData("""{ "id": "x", "risk": "Low", "mode": "Delete", "roots": [ { "base": "LocalAppData", "path": "a" } ] }""")]
    [InlineData("""{ "id": "x", "risk": "High", "mode": "Quarantine", "roots": [ { "base": "LocalAppData", "path": "a" } ] }""")]
    [InlineData("""{ "id": "x", "risk": "Safe", "mode": "Delete", "roots": [ { "base": "ProgramData", "path": "a" } ] }""")]
    [InlineData("""{ "id": "x", "risk": "Safe", "mode": "Delete", "roots": [ { "base": "LocalAppData", "path": "a" } ], "patterns": [ "..\\*" ] }""")]
    [InlineData("""{ "id": "x", "risk": "Safe", "mode": "Delete", "roots": [ { "base": "LocalAppData", "path": "a" } ], "command": "rm" }""")]
    [InlineData("""{ "id": "bad id", "risk": "Safe", "mode": "Delete", "roots": [ { "base": "LocalAppData", "path": "a" } ] }""")]
    [InlineData("""{ "id": "x", "risk": "0", "mode": "Delete", "roots": [ { "base": "LocalAppData", "path": "a" } ] }""")]
    [InlineData("""{ "id": "x", "risk": "Safe", "mode": "Delete", "roots": [] }""")]
    public void Unsafe_or_unknown_rule_content_rejects_the_whole_pack(string rule)
    {
        var read = () => RulePackReader.Read(Pack(rule), RuleLimits.Imported);

        read.Should().Throw<RuleFormatException>();
    }

    [Fact]
    public void Limits_are_enforced()
    {
        var rule = """{ "id": "x{0}", "risk": "Safe", "mode": "Delete", "roots": [ { "base": "LocalAppData", "path": "a" } ] }""";
        var many = """{ "version": 1, "rules": [ """ + string.Join(",", Enumerable.Range(0, 3).Select(i => rule.Replace("{0}", i.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal))) + " ] }";

        var tooMany = () => RulePackReader.Read(many, new RuleLimits(1 << 20, 2, RiskLevel.Low));
        var tooBig = () => RulePackReader.Read(many, new RuleLimits(10, 100, RiskLevel.Low));
        var moderate = () => RulePackReader.Read(Pack("""{ "id": "m", "risk": "Moderate", "mode": "Quarantine", "roots": [ { "base": "LocalAppData", "path": "a" } ] }"""), RuleLimits.BuiltIn);

        tooMany.Should().Throw<RuleFormatException>();
        tooBig.Should().Throw<RuleFormatException>();
        moderate.Should().Throw<RuleFormatException>("built-in rules are Safe or Low");
    }

    [Fact]
    public void Written_packs_read_back_unchanged()
    {
        var pack = BuiltInRules.Apps;

        var again = RulePackReader.Read(RulePackWriter.Write(pack), RuleLimits.BuiltIn);

        again.Rules.Should().BeEquivalentTo(pack.Rules, static o => o.WithStrictOrdering());
    }

    [Fact]
    public void Winapp2_entries_are_imported_only_when_they_stay_in_the_profile()
    {
        const string ini = """
            ; comment
            [Discord Cache *]
            LangSecRef=3029
            DetectFile=%AppData%\discord
            FileKey1=%AppData%\discord\Cache|*.*|RECURSE
            FileKey2=%AppData%\discord\Code Cache|*.*|REMOVESELF
            FileKey3=%AppData%\discord|*.log

            [Some App Logs *]
            FileKey1=%UserProfile%\AppData\Local\SomeApp\logs|*.log;*.txt
            RegKey1=HKCU\Software\SomeApp\MRU

            [Program Files Junk *]
            FileKey1=%ProgramFiles%\Junk|*.*|RECURSE

            [Profiles *]
            FileKey1=%AppData%\Mozilla\Firefox\Profiles\*\cache2|*.*|RECURSE

            [Careful *]
            Warning=This deletes your saved games.
            FileKey1=%LocalAppData%\Game|*.*

            [Excluding *]
            FileKey1=%LocalAppData%\Thing|*.*|RECURSE
            ExcludeKey1=FILE|%LocalAppData%\Thing\|keep.dat

            [Registry Only *]
            RegKey1=HKCU\Software\X

            [Whole AppData *]
            FileKey1=%AppData%|*.tmp

            [Mixed *]
            FileKey1=%LocalAppData%\Mixed\cache|*.*
            FileKey2=%WinDir%\Temp\Mixed|*.*
            """;

        var result = Winapp2Importer.Import(ini);

        result.SectionsImported.Should().Be(2);
        result.RegistryKeysIgnored.Should().Be(1);
        result.Skipped.Should().BeEquivalentTo(new[]
        {
            new ImportSkip("Program Files Junk", ImportSkipReason.OutsideProfile),
            new ImportSkip("Profiles", ImportSkipReason.WildcardPath),
            new ImportSkip("Careful", ImportSkipReason.Warning),
            new ImportSkip("Excluding", ImportSkipReason.ExcludeKey),
            new ImportSkip("Registry Only", ImportSkipReason.RegistryOnly),
            new ImportSkip("Whole AppData", ImportSkipReason.OutsideProfile),
            new ImportSkip("Mixed", ImportSkipReason.OutsideProfile),
        });

        var rules = result.Pack.Rules;
        rules.Should().OnlyContain(static r => r.Risk == RiskLevel.Moderate && r.Mode == RuleMode.Quarantine);
        rules.Where(static r => r.Name == "Discord Cache").Should().HaveCount(2, "keys with different patterns or recursion become separate rules");
        var recursive = rules.Single(static r => r.Name == "Discord Cache" && r.Recursive);
        recursive.Roots.Should().Equal(new RuleRoot(RuleBase.RoamingAppData, @"discord\Cache"), new RuleRoot(RuleBase.RoamingAppData, @"discord\Code Cache"));
        recursive.Patterns.Should().Equal("*");
        rules.Single(static r => r.Name == "Some App Logs").Should().Match<CleaningRule>(static r =>
            r.Roots.Single() == new RuleRoot(RuleBase.LocalAppData, @"SomeApp\logs") && r.Patterns.SequenceEqual(LogPatterns) && !r.Recursive);

        RulePackReader.Read(RulePackWriter.Write(result.Pack), RuleLimits.Imported).Rules.Should().HaveCount(rules.Count, "the importer only produces packs the engine accepts");
    }

    [Fact]
    public void Imported_ids_are_unique_and_valid()
    {
        var result = Winapp2Importer.Import("[Çay Önbelleği *]\nFileKey1=%LocalAppData%\\a|*.*\n[Çay Önbelleği *]\nFileKey1=%LocalAppData%\\b|*.*\n[***]\nFileKey1=%LocalAppData%\\c|*.*");

        result.Pack.Rules.Select(static r => r.Id).Should().Equal("w2.cay-onbellegi", "w2.cay-onbellegi-2", "w2.entry");
    }

    private static string Pack(string rule) => """{ "version": 1, "rules": [ """ + rule + " ] }";

    private static string Json(string value) => System.Text.Json.JsonSerializer.Serialize(value);
}
