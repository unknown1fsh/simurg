using SsayCare.Core.Actions;
using SsayCare.Modules.Cleaning.Browsers;
using SsayCare.Testing;

namespace SsayCare.Modules.Cleaning.Tests;

public sealed class BrowserLocatorTests
{
    private static readonly UserFolders User = new(@"C:\Users\u", @"C:\Users\u\AppData\Local", @"C:\Users\u\AppData\Roaming");

    [Fact]
    public void Chromium_profiles_are_detected_by_preferences_file()
    {
        var fs = new InMemoryFileSystem()
            .AddFile(@"C:\Users\u\AppData\Local\Google\Chrome\User Data\Default\Preferences", 10)
            .AddFile(@"C:\Users\u\AppData\Local\Google\Chrome\User Data\Profile 2\Preferences", 10)
            .AddFile(@"C:\Users\u\AppData\Local\Google\Chrome\User Data\System Profile\Preferences", 10)
            .AddDirectory(@"C:\Users\u\AppData\Local\Google\Chrome\User Data\Profile 3");

        var profiles = BrowserLocator.Find(User, fs);

        profiles.Select(static p => p.ProfileKey).Should().BeEquivalentTo("default", "profile-2");
        profiles.Should().OnlyContain(p => p.Id == "chrome" && p.ProcessName == "chrome");
    }

    [Fact]
    public void Opera_cache_lives_in_local_appdata()
    {
        var fs = new InMemoryFileSystem().AddDirectory(@"C:\Users\u\AppData\Roaming\Opera Software\Opera Stable");

        var opera = BrowserLocator.Find(User, fs).Should().ContainSingle().Subject;

        opera.CacheDirectory.Should().Be(@"C:\Users\u\AppData\Local\Opera Software\Opera Stable");
    }

    [Fact]
    public void Firefox_relative_profiles_are_found_and_unsafe_ones_ignored()
    {
        const string ini = """
            [General]
            StartWithLastProfile=1

            [Profile0]
            Name=default-release
            IsRelative=1
            Path=Profiles/abc.default-release

            [Profile1]
            Name=elsewhere
            IsRelative=0
            Path=C:\Users\victim\AppData\Roaming\Mozilla\Firefox\Profiles\x

            [Profile2]
            Name=escape
            IsRelative=1
            Path=../../../../victim
            """;
        var fs = new InMemoryFileSystem()
            .AddTextFile(@"C:\Users\u\AppData\Roaming\Mozilla\Firefox\profiles.ini", ini)
            .AddDirectory(@"C:\Users\u\AppData\Roaming\Mozilla\Firefox\Profiles\abc.default-release")
            .AddDirectory(@"C:\Users\victim\AppData\Roaming\Mozilla\Firefox\Profiles\x");

        var firefox = BrowserLocator.Find(User, fs).Should().ContainSingle().Subject;

        firefox.ProfileKey.Should().Be("default-release");
        firefox.CacheDirectory.Should().Be(@"C:\Users\u\AppData\Local\Mozilla\Firefox\Profiles\abc.default-release");
    }

    [Theory]
    [InlineData("Profile 1", "profile-1")]
    [InlineData("Default", "default")]
    [InlineData("---", "profile")]
    public void Profile_names_become_finding_id_parts(string name, string expected) =>
        BrowserLocator.ToKey(name).Should().Be(expected);

    [Theory]
    [InlineData("İş Profili")]
    [InlineData("Çalışma: ışık/gölge")]
    public void Non_ascii_profile_names_still_yield_valid_finding_ids(string name) =>
        Core.Primitives.FindingId.IsValid($"chrome.{BrowserLocator.ToKey(name)}.cache").Should().BeTrue();
}
