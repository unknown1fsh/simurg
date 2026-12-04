using SsayCare.Core.Ports;
using SsayCare.Core.Registry;
using SsayCare.Platform.Services;
using SsayCare.Platform.Storage;

namespace SsayCare.Platform.Tests;

/// <summary>Yalnızca sorgu yöntemleri; geliştirme makinesinde hiçbir servis ya da birim değiştirilmez.</summary>
public sealed class SystemQueryTests
{
    [Fact]
    public void Event_log_service_is_described_with_automatic_start()
    {
        var info = new WindowsServiceManager().Describe("EventLog");

        info.Should().NotBeNull();
        info!.StartType.Should().Be(ServiceStartType.Automatic);
        info.IsRunning.Should().BeTrue();
    }

    [Fact]
    public void Missing_service_is_reported_as_absent()
    {
        var manager = new WindowsServiceManager();

        manager.Describe("SsayCareNoSuchService").Should().BeNull();
        manager.GetStartType("SsayCareNoSuchService").Should().BeNull();
    }

    [Fact]
    public void System_drive_is_listed_as_a_fixed_volume()
    {
        var system = char.ToUpperInvariant(Environment.GetFolderPath(Environment.SpecialFolder.Windows)[0]);

        var volumes = new WindowsStorageInfo().GetFixedVolumes();

        volumes.Should().Contain(v => v.DriveLetter == system && v.SizeBytes > 0);
    }

    [Fact]
    public async Task Optimizer_rejects_anything_but_a_drive_letter() =>
        await FluentActions.Awaiting(static () => new WindowsSystemTools().OptimizeVolumeAsync('1', CancellationToken.None))
            .Should().ThrowAsync<ArgumentOutOfRangeException>();
}
