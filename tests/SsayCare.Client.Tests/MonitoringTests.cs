using SsayCare.Client.Monitoring;

namespace SsayCare.Client.Tests;

public sealed class MonitoringTests
{
    private static readonly ResourceAlertSettings On = new() { Enabled = true, CpuPercent = 80, Minutes = 5, MemoryMegabytes = 1024 };

    [Fact]
    public void Cpu_alerts_only_after_the_threshold_is_held_for_the_whole_period()
    {
        var time = new ManualTime();
        var detector = new ResourceHogDetector(time);

        detector.Observe([Cpu(100, 95)], On).Should().BeEmpty();
        time.Advance(TimeSpan.FromMinutes(3));
        detector.Observe([Cpu(100, 95)], On).Should().BeEmpty();
        time.Advance(TimeSpan.FromMinutes(2));

        detector.Observe([Cpu(100, 95)], On).Should().ContainSingle()
            .Which.Should().Be(new HogAlert(100, "busy", HogReason.Cpu, 95));
    }

    [Fact]
    public void A_dip_below_the_threshold_restarts_the_period()
    {
        var time = new ManualTime();
        var detector = new ResourceHogDetector(time);

        detector.Observe([Cpu(100, 95)], On);
        time.Advance(TimeSpan.FromMinutes(4));
        detector.Observe([Cpu(100, 10)], On);
        time.Advance(TimeSpan.FromMinutes(2));
        detector.Observe([Cpu(100, 95)], On).Should().BeEmpty();
        time.Advance(TimeSpan.FromMinutes(4));

        detector.Observe([Cpu(100, 95)], On).Should().BeEmpty();
    }

    [Fact]
    public void The_same_process_is_reported_at_most_once_an_hour()
    {
        var time = new ManualTime();
        var detector = new ResourceHogDetector(time);
        var hog = new ProcessSample(200, null, "hog", null, 2048L * 1024 * 1024, null, null);

        detector.Observe([hog], On).Should().ContainSingle().Which.Reason.Should().Be(HogReason.Memory);
        time.Advance(TimeSpan.FromMinutes(30));
        detector.Observe([hog], On).Should().BeEmpty();
        time.Advance(TimeSpan.FromMinutes(31));
        detector.Observe([hog], On).Should().ContainSingle();
    }

    [Fact]
    public void System_processes_and_this_process_are_never_reported()
    {
        var detector = new ResourceHogDetector(new ManualTime());
        var big = 64L * 1024 * 1024 * 1024;

        detector.Observe(
            [
                new ProcessSample(0, null, "Idle", null, big, 100, null),
                new ProcessSample(4, null, "System", null, big, 100, null),
                new ProcessSample(Environment.ProcessId, null, "self", null, big, 100, null),
            ],
            On).Should().BeEmpty();
    }

    [Fact]
    public void Thresholds_are_clamped_to_safe_ranges_and_alerts_are_off_by_default()
    {
        new ResourceAlertSettings().Enabled.Should().BeFalse();
        var clamped = new ResourceAlertSettings { CpuPercent = 1, Minutes = 0, MemoryMegabytes = 1 }.Normalized();

        clamped.CpuPercent.Should().Be(ResourceAlertSettings.MinCpuPercent);
        clamped.Minutes.Should().Be(ResourceAlertSettings.MinMinutes);
        clamped.MemoryMegabytes.Should().Be(ResourceAlertSettings.MinMemoryMegabytes);
    }

    [Fact]
    public void Live_samples_of_this_pc_are_within_range()
    {
        using var monitor = new ResourceMonitor();
        monitor.Sample();
        var sample = monitor.Sample();

        sample.CpuPercent.Should().BeInRange(0, 100);
        sample.MemoryPercent.Should().BeInRange(1, 100);
        sample.MemoryTotalBytes.Should().BeGreaterThan(sample.MemoryUsedBytes);
    }

    [Fact]
    public void The_process_sampler_sees_this_process_with_its_parent_and_path()
    {
        var sampler = new ProcessSampler();
        sampler.Sample(withPaths: false);
        var self = sampler.Sample(withPaths: true).Single(p => p.Id == Environment.ProcessId);

        self.ParentId.Should().NotBeNull();
        self.PrivateBytes.Should().BePositive();
        self.CpuPercent.Should().NotBeNull().And.BeInRange(0, 100);
        self.Path.Should().Be(Environment.ProcessPath);
    }

    private static ProcessSample Cpu(int id, double cpu) => new(id, null, "busy", null, 1024, cpu, null);

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
