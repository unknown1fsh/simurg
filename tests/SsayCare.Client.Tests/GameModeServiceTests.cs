using SsayCare.Client.GameMode;
using SsayCare.Client.Settings;

namespace SsayCare.Client.Tests;

public sealed class GameModeServiceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ssay-gm-").FullName;
    private readonly SettingsStore _settings;
    private readonly FakePower _power = new();

    public GameModeServiceTests() =>
        _settings = new SettingsStore(Path.Combine(_dir, "settings.json"), "Local\\SsayCare.Tests.GameMode." + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Activating_switches_to_high_performance_and_deactivating_restores_the_previous_plan()
    {
        var service = new GameModeService(_settings, _power);

        service.Toggle().Should().Be(GameModeResult.Enabled);
        _power.Active.Should().Be(KnownPowerSchemes.HighPerformance);
        _settings.Current.GameMode.PreviousScheme.Should().Be(KnownPowerSchemes.Balanced);

        service.Toggle().Should().Be(GameModeResult.Disabled);
        _power.Active.Should().Be(KnownPowerSchemes.Balanced);
        _settings.Current.GameMode.Active.Should().BeFalse();
    }

    [Fact]
    public void Ultimate_performance_is_preferred_when_present()
    {
        _power.Schemes.Add(KnownPowerSchemes.UltimatePerformance);

        new GameModeService(_settings, _power).Activate();

        _power.Active.Should().Be(KnownPowerSchemes.UltimatePerformance);
    }

    [Fact]
    public void Without_a_performance_plan_nothing_changes()
    {
        _power.Schemes.Remove(KnownPowerSchemes.HighPerformance);

        new GameModeService(_settings, _power).Activate().Should().Be(GameModeResult.Unavailable);

        _power.Active.Should().Be(KnownPowerSchemes.Balanced);
        _settings.Current.GameMode.Active.Should().BeFalse();
    }

    [Fact]
    public void Battery_is_reported()
    {
        _power.OnBattery = true;

        new GameModeService(_settings, _power).Activate().Should().Be(GameModeResult.EnabledOnBattery);
    }

    [Fact]
    public void Previous_plan_is_restored_after_an_unexpected_exit()
    {
        new GameModeService(_settings, _power).Activate();

        // Yeni süreç: durum yalnızca ayarlardan okunur.
        using var reopened = new SettingsStore(Path.Combine(_dir, "settings.json"), "Local\\SsayCare.Tests.GameMode." + Guid.NewGuid().ToString("N"));
        new GameModeService(reopened, _power).RecoverAfterUnexpectedExit();

        _power.Active.Should().Be(KnownPowerSchemes.Balanced);
        reopened.Current.GameMode.Active.Should().BeFalse();
    }

    [Fact]
    public void Removed_previous_plan_is_reported_instead_of_guessing()
    {
        var custom = Guid.NewGuid();
        _power.Schemes.Add(custom);
        _power.Active = custom;
        var service = new GameModeService(_settings, _power);
        service.Activate();
        _power.Schemes.Remove(custom);

        service.Deactivate().Should().Be(GameModeResult.RestoreFailed);
        _settings.Current.GameMode.Active.Should().BeFalse();
    }

    /// <summary>Yalnızca okuma: gerçek etkin plan bulunur ve numaralandırmada görünür (plan değiştirilmez).</summary>
    [Fact]
    public void Windows_power_schemes_report_the_active_plan()
    {
        var power = new WindowsPowerSchemes();

        var active = power.GetActive();

        active.Should().NotBeNull();
        power.Exists(active!.Value).Should().BeTrue();
        power.Exists(Guid.NewGuid()).Should().BeFalse();
    }

    public void Dispose()
    {
        _settings.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private sealed class FakePower : IPowerSchemes
    {
        public HashSet<Guid> Schemes { get; } = [KnownPowerSchemes.Balanced, KnownPowerSchemes.HighPerformance];

        public Guid? Active { get; set; } = KnownPowerSchemes.Balanced;

        public bool OnBattery { get; set; }

        public Guid? GetActive() => Active;

        public bool SetActive(Guid scheme)
        {
            if (!Schemes.Contains(scheme))
            {
                return false;
            }

            Active = scheme;
            return true;
        }

        public bool Exists(Guid scheme) => Schemes.Contains(scheme);

        public bool IsOnBattery() => OnBattery;
    }
}
