using SsayCare.Platform.Os;

namespace SsayCare.Platform.Tests;

public sealed class MetricsProbeTests
{
    [Fact]
    public void Boot_time_is_read_from_the_named_event_data()
    {
        const string xml = """
            <Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'>
              <System><EventID>100</EventID></System>
              <EventData><Data Name='BootTsVersion'>2</Data><Data Name='BootTime'>23456</Data><Data Name='MainPathBootTime'>9000</Data></EventData>
            </Event>
            """;

        WindowsMetricsProbe.ParseBootTimeMs(xml).Should().Be(23456);
    }

    [Theory]
    [InlineData("<Event><EventData><Data Name='MainPathBootTime'>9000</Data></EventData></Event>")]
    [InlineData("<Event><EventData><Data Name='BootTime'>-5</Data></EventData></Event>")]
    [InlineData("not xml")]
    public void Missing_or_malformed_boot_time_is_unknown(string xml) =>
        WindowsMetricsProbe.ParseBootTimeMs(xml).Should().BeNull();

    [Fact]
    public void Read_only_probes_return_plausible_values_on_this_machine()
    {
        var probe = new WindowsMetricsProbe();

        probe.SystemDriveFreeBytes().Should().BeGreaterThan(0);
        probe.ProcessCount().Should().BeGreaterThan(1);
        probe.CommittedBytes().Should().BeGreaterThan(0);
    }
}
