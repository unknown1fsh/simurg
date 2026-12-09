using System.Globalization;
using System.Reflection;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Primitives;
using SsayCare.Modules.Cleaning;
using SsayCare.Modules.Optimization;
using SsayCare.Modules.Optimization.Services;
using SsayCare.Modules.Optimization.Tweaks;
using SsayCare.Modules.Privacy;
using SsayCare.Modules.Privacy.Policies;
using SsayCare.Modules.Toolbox;
using SsayCare.Testing;

namespace SsayCare.Localization.Tests;

/// <summary>Engine'in üretebileceği her metin anahtarı TR ve EN'de bulunmalıdır (CLAUDE.md §13: "TR/EN arayüz eksiksiz").</summary>
public sealed class LocalizationCoverageTests
{
    private static readonly string[] RegistryTraceKeys = ["run-history", "typed-paths", "explorer-search", "office-recent"];
    private static readonly string[] FileTraceKeys = ["recent-items", "jump-lists"];
    private static readonly string[] DeveloperArtifactKinds = ["dev-maven", "dev-node-modules", "dev-build-output", "dev-jetbrains"];

    private static readonly string[] RegistryOrphanKinds = ["AppPath", "Uninstall", "OpenWith", "MuiCache"];

    public static TheoryData<string> Cultures() => ["en", "tr"];

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Every_action_title_and_description_is_translated(string culture) =>
        MissingIn(culture, CleaningModule.Providers.Concat(OptimizationModule.Providers).Concat(PrivacyModule.Providers).Concat(ToolboxModule.Providers).SelectMany(static p => new[] { p.Descriptor.Title.Key, p.Descriptor.Description.Key }))
            .Should().BeEmpty();

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Every_privacy_text_policy_and_badge_is_translated(string culture)
    {
        var keys = typeof(PrivacyText).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(static f => f.IsLiteral)
            .Select(static f => (string)f.GetRawConstantValue()!)
            .Concat(PolicyCatalog.All.SelectMany(static p => new[] { PrivacyText.PolicyTitle(p.Key), PrivacyText.PolicyWhy(p.Key) }))
            .Concat(Enum.GetValues<PolicyBadge>().Select(static b => PrivacyText.Badge(b)[LocalizedText.ResourceArg(string.Empty).Length..]))
            .Concat(RegistryTraceKeys.SelectMany(static k => new[] { PrivacyText.TraceFinding(k), PrivacyText.TraceWhy(k) }))
            .Concat(FileTraceKeys.SelectMany(static k => new[] { "cleaning.finding." + k, "cleaning.why." + k }));

        MissingIn(culture, keys).Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Every_cleaning_finding_and_reason_is_translated(string culture)
    {
        var env = new ActionEnvironment(
            TestOs.StandardUser,
            new UserFolders(@"C:\Users\u", @"C:\Users\u\AppData\Local", @"C:\Users\u\AppData\Roaming"),
            new SystemFolders(@"C:\Windows", @"C:\ProgramData"),
            new InMemoryFileSystem(),
            null!,
            new RecordingFileOps(),
            null!,
            new FakeProcessQuery(),
            new FakeClock());
        var targets = new[]
        {
            SystemTargets.UserTemp(env), SystemTargets.WindowsTemp(env), SystemTargets.ThumbnailCache(env), SystemTargets.ShaderCache(env),
            SystemTargets.UserErrorReports(env), SystemTargets.SystemErrorReports(env), SystemTargets.MemoryDumps(env),
            DeveloperTargets.Caches(env), RuleTargets.AppCaches(env),
        }.SelectMany(static t => t).ToList();

        var keys = targets.SelectMany(static t => new[] { t.Title.Key, t.Why.Key })
            .Concat(["cleaning.finding.browser-cache", "cleaning.why.browser-cache", "cleaning.finding.browser-history", "cleaning.why.browser-history", "cleaning.finding.browser-cookies", "cleaning.why.browser-cookies", "cleaning.finding.imported", "cleaning.why.imported"])
            .Concat(DeveloperArtifactKinds.SelectMany(static k => new[] { "cleaning.finding." + k, "cleaning.why." + k }))
            .Concat(typeof(CleaningModule).Assembly.GetType("SsayCare.Modules.Cleaning.CleaningText")!
                .GetFields(BindingFlags.Public | BindingFlags.Static).Where(static f => f.IsLiteral).Select(static f => (string)f.GetRawConstantValue()!));

        MissingIn(culture, keys).Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Every_optimization_text_tweak_and_service_reason_is_translated(string culture)
    {
        var keys = typeof(OptimizationText).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(static f => f.IsLiteral)
            .Select(static f => (string)f.GetRawConstantValue()!)
            .Concat(TweakCatalog.All.Append(TweakCatalog.GpuScheduling).SelectMany(static t => new[] { OptimizationText.TweakTitle(t.Key), OptimizationText.TweakWhy(t.Key) }))
            .Concat(ServiceCatalog.Balanced.Select(static s => OptimizationText.ServiceWhy(s.Name)));

        MissingIn(culture, keys).Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Every_toolbox_finding_and_reason_is_translated(string culture) =>
        MissingIn(culture, ToolboxModule.Providers
                .Where(static p => p.Descriptor.Id.Value.StartsWith("toolbox.repair.", StringComparison.Ordinal) || p.Descriptor.Id.Value.StartsWith("toolbox.slim.", StringComparison.Ordinal))
                .SelectMany(static p => new[] { p.Descriptor.Id.Value + ".finding", p.Descriptor.Id.Value + ".why" })
                .Concat(RegistryOrphanKinds.Select(static k => "toolbox.registry.finding." + k))
                .Concat(typeof(ToolboxModule).Assembly.GetType("SsayCare.Modules.Toolbox.ToolboxText")!
                    .GetFields(BindingFlags.Public | BindingFlags.Static).Where(static f => f.IsLiteral).Select(static f => (string)f.GetRawConstantValue()!)))
            .Should().BeEmpty();

    [Fact]
    public void Resource_arguments_are_translated_and_plain_arguments_are_not()
    {
        var text = new LocalizedText("optimization.services.finding", ["Fax", LocalizedText.ResourceArg("service-start.Automatic"), LocalizedText.ResourceArg("service-start.Manual")]);

        Loc.Text(text, new CultureInfo("tr")).Should().Be("Fax: Otomatik → El ile");
        Loc.Text(text, new CultureInfo("en")).Should().Be("Fax: Automatic → Manual");
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Every_enum_shown_to_users_is_translated(string culture)
    {
        var keys = Enum.GetNames<RiskLevel>().Select(static n => "risk." + n)
            .Concat(Enum.GetNames<Reversibility>().Select(static n => "reversibility." + n))
            .Concat(Enum.GetNames<ActionScope>().Select(static n => "scope." + n))
            .Concat(Enum.GetNames<ChangesetOutcome>().Select(static n => "outcome." + n))
            .Concat(Enum.GetNames<SsayCare.Core.Registry.ServiceStartType>().Select(static n => "service-start." + n))
            .Concat(Enum.GetNames<PreviewOperation>().Select(static n => "preview." + n))
            .Concat(Enum.GetValues<SsayCare.Core.Ports.SignatureState>().Select(OptimizationText.Signature));

        MissingIn(culture, keys).Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Every_profile_and_health_fact_is_translated(string culture)
    {
        var keys = SsayCare.Rules.MaintenanceProfiles.BuiltIn.Select(static p => p.NameKey)
            .Concat(["health.fact.restore-protection", "health.fact.interrupted", "health.fact.reclaimable-unknown", "health.fact.reclaimable"])
            .Concat(Enum.GetNames<SsayCare.Client.Automation.ProfileItemOutcome>().Select(static n => "automation.outcome." + n));

        MissingIn(culture, keys).Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Every_engine_error_code_is_translated(string culture)
    {
        // Engine'in IPC üzerinden döndürebileceği kodlar (SsayCareException türevleri + IPC katmanı).
        string[] codes =
        [
            "action.not-found", "action.unauthorized", "analysis.expired", "apply.plan-invalid", "restore-point.skipped",
            "restore-point.error", "engine.internal", "engine.unavailable", "ipc.untrusted-server", "ipc.disconnected",
            "ipc.version-mismatch", "journal.error",
        ];
        MissingIn(culture, codes.Select(static c => "error." + c)).Should().BeEmpty();
    }

    [Fact]
    public void Placeholders_match_between_languages()
    {
        var en = new CultureInfo("en");
        var tr = new CultureInfo("tr");
        var mismatched = AllKeys()
            .Where(k => Placeholders(Loc.Get(k, en)) != Placeholders(Loc.Get(k, tr)))
            .ToList();

        mismatched.Should().BeEmpty();
    }

    [Fact]
    public void Localized_text_is_formatted_with_arguments()
    {
        var text = new LocalizedText("cleaning.warning.process-running", ["chrome"]);

        Loc.Text(text, new CultureInfo("tr")).Should().StartWith("chrome çalışıyor");
        Loc.Text(text, new CultureInfo("en")).Should().StartWith("chrome is running");
    }

    [Theory]
    [InlineData(512, "en", "512 B")]
    [InlineData(1536, "en", "1.5 KB")]
    [InlineData(1932735283, "tr", "1,8 GB")]
    public void Bytes_are_formatted_in_the_user_culture(long bytes, string culture, string expected) =>
        Loc.Bytes(bytes, new CultureInfo(culture)).Should().Be(expected);

    private static List<string> MissingIn(string culture, IEnumerable<string> keys)
    {
        var info = new CultureInfo(culture);
        return keys.Distinct().Where(k => !Loc.Has(k, culture == "en" ? CultureInfo.InvariantCulture : info)).ToList();
    }

    private static IEnumerable<string> AllKeys()
    {
        var manager = new System.Resources.ResourceManager("SsayCare.Localization.Strings", typeof(Loc).Assembly);
        using var resources = manager.GetResourceSet(CultureInfo.InvariantCulture, true, false)!;
        foreach (System.Collections.DictionaryEntry entry in resources)
        {
            yield return (string)entry.Key;
        }
    }

    private static int Placeholders(string text) =>
        Enumerable.Range(0, 10).Count(i => text.Contains("{" + i.ToString(CultureInfo.InvariantCulture) + "}", StringComparison.Ordinal));
}
