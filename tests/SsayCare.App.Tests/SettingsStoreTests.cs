using System.IO;
using SsayCare.App.Services;
using SsayCare.Testing;

namespace SsayCare.App.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Missing_file_gives_safe_defaults()
    {
        var store = new SettingsStore(_temp.Combine("settings.json"));

        store.Current.ExpertMode.Should().BeFalse("simple mode hides Moderate+ items by default");
        store.Current.FloatingButton.Visible.Should().BeTrue();
        store.Current.FloatingButton.Position.Should().BeNull();
    }

    [Fact]
    public void Saved_settings_round_trip_and_raise_changed()
    {
        var path = _temp.Combine("settings.json");
        var store = new SettingsStore(path);
        AppSettings? raised = null;
        store.Changed += (_, s) => raised = s;

        var settings = store.Current with
        {
            Language = "tr",
            Theme = ThemePreference.Dark,
            FloatingButton = store.Current.FloatingButton with { Position = new ButtonPosition(@"\.\DISPLAY1", 1, 0.5), PeekAtEdge = true },
        };
        store.Save(settings);

        raised.Should().Be(settings);
        new SettingsStore(path).Current.Should().Be(settings);
        File.Exists(path + ".tmp").Should().BeFalse("writes are atomic");
    }

    [Fact]
    public void Out_of_range_values_are_normalized()
    {
        var store = new SettingsStore(_temp.Combine("settings.json"));

        store.Save(store.Current with { FloatingButton = new FloatingButtonSettings { Size = 500, IdleOpacity = 0.01 } });

        store.Current.FloatingButton.Size.Should().Be(FloatingButtonSettings.MaxSize);
        store.Current.FloatingButton.IdleOpacity.Should().Be(0.3);
    }

    [Fact]
    public void Corrupt_file_opens_with_defaults_and_is_moved_aside()
    {
        var path = _temp.Combine("settings.json");
        File.WriteAllText(path, "{ not json");

        var store = new SettingsStore(path);

        store.Current.Should().Be(new AppSettings());
        File.Exists(path + ".corrupt").Should().BeTrue();
    }
}
