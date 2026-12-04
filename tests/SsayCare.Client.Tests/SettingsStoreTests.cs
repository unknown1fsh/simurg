using SsayCare.Client.Settings;
using SsayCare.Testing;

namespace SsayCare.Client.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly string _lock = @"Local\SsayCare.Settings.Test." + Guid.NewGuid().ToString("N");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Missing_file_gives_safe_defaults()
    {
        using var store = Open();

        store.Current.ExpertMode.Should().BeFalse("simple mode hides Moderate+ items by default");
        store.Current.FloatingButton.Visible.Should().BeTrue();
        store.Current.FloatingButton.Position.Should().BeNull();
    }

    [Fact]
    public void Updated_settings_round_trip_and_raise_changed_once()
    {
        using var store = Open();
        var raised = new List<AppSettings>();
        store.Changed += (_, s) => raised.Add(s);

        store.Update(s => s with
        {
            Language = "tr",
            Theme = ThemePreference.Dark,
            FloatingButton = s.FloatingButton with { Position = new ButtonPosition(@"\\.\DISPLAY1", 1, 0.5), PeekAtEdge = true },
        });
        store.Reload();

        raised.Should().ContainSingle("re-reading our own write is not a change");
        using var reopened = Open();
        reopened.Current.Should().Be(store.Current);
        File.Exists(Path() + ".tmp").Should().BeFalse("writes are atomic");
    }

    [Fact]
    public void Update_applies_the_change_to_what_the_other_process_wrote()
    {
        // App ve tray aynı dosyaya yazar: biri diğerinin değişikliğini eski kopyasıyla ezmemeli.
        using var app = Open();
        using var tray = Open();

        tray.Update(s => s with { FloatingButton = s.FloatingButton with { Position = new ButtonPosition(@"\\.\DISPLAY1", 0, 0.25) } });
        app.Update(s => s with { Theme = ThemePreference.Light });

        using var reopened = Open();
        reopened.Current.Theme.Should().Be(ThemePreference.Light);
        reopened.Current.FloatingButton.Position.Should().Be(new ButtonPosition(@"\\.\DISPLAY1", 0, 0.25));
    }

    [Fact]
    public void Reload_publishes_changes_written_by_another_process()
    {
        using var app = Open();
        using var tray = Open();
        AppSettings? raised = null;
        app.Changed += (_, s) => raised = s;

        tray.Update(s => s with { FloatingButton = s.FloatingButton with { Visible = false } });
        app.Reload();

        raised.Should().NotBeNull();
        app.Current.FloatingButton.Visible.Should().BeFalse();
    }

    [Fact]
    public void Out_of_range_values_are_normalized()
    {
        using var store = Open();

        store.Update(s => s with { FloatingButton = new FloatingButtonSettings { Size = 500, IdleOpacity = 0.01 } });

        store.Current.FloatingButton.Size.Should().Be(FloatingButtonSettings.MaxSize);
        store.Current.FloatingButton.IdleOpacity.Should().Be(0.3);
    }

    [Fact]
    public void Corrupt_file_opens_with_defaults_and_is_moved_aside()
    {
        File.WriteAllText(Path(), "{ not json");

        using var store = Open();

        store.Current.Should().Be(new AppSettings());
        File.Exists(Path() + ".corrupt").Should().BeTrue();
    }

    [Fact]
    public void Unreadable_file_on_reload_keeps_the_current_settings()
    {
        using var store = Open();
        store.Update(s => s with { ExpertMode = true });
        File.WriteAllText(Path(), "{ half written");

        store.Reload();

        store.Current.ExpertMode.Should().BeTrue();
    }

    private string Path() => _temp.Combine("settings.json");

    private SettingsStore Open() => new(Path(), _lock);
}
