using SsayCare.Platform.Os;

namespace SsayCare.Platform.Tests;

/// <summary>Salt okuma WMI sorguları; bu bilgisayarda hiçbir şey değiştirmez.</summary>
public sealed class HardwareInventoryProbeTests
{
    [Fact]
    public void This_pc_reports_a_processor_memory_and_at_least_one_disk()
    {
        var inventory = new WmiHardwareInventory().Read();

        inventory.Processors.Should().NotBeNullOrEmpty();
        inventory.Processors!.Should().AllSatisfy(static p => p.Name.Should().NotBe("?"));
        inventory.Memory.Should().NotBeNull();
        inventory.Memory!.Sum(static m => m.CapacityBytes).Should().BePositive();
        inventory.Disks.Should().NotBeNullOrEmpty();
        inventory.Batteries.Should().NotBeNull("an absent battery is an empty list, not an unreadable one");
    }
}
