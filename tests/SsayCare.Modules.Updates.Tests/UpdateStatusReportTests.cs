using SsayCare.Core.Ports;
using SsayCare.Core.Reports;

namespace SsayCare.Modules.Updates.Tests;

public sealed class UpdateStatusReportTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Unreadable_values_are_unknown_not_guessed()
    {
        UpdateStatusReport.Pending(null).Status.Should().Be(ReportStatus.Unknown);
        UpdateStatusReport.Reboot(null).Status.Should().Be(ReportStatus.Unknown);
        UpdateStatusReport.Failures(null, Now).Status.Should().Be(ReportStatus.Unknown);
        UpdateStatusReport.VideoDrivers(null).Should().ContainSingle().Which.Status.Should().Be(ReportStatus.Unknown);
    }

    [Fact]
    public void Pending_updates_and_a_pending_restart_link_to_windows_update()
    {
        var pending = UpdateStatusReport.Pending([new AvailableUpdate("id", 1, "KB1", null, null, null, null, true)]);
        var reboot = UpdateStatusReport.Reboot(true);

        pending.Should().Match<ReportItem>(static i => i.Status == ReportStatus.Warning && i.RemedyUri == "ms-settings:windowsupdate");
        pending.Detail!.Args.Should().Equal("1");
        reboot.Should().Match<ReportItem>(static i => i.Status == ReportStatus.Warning && RemedyLinks.IsAllowed(i.RemedyUri));
        UpdateStatusReport.Pending([]).Status.Should().Be(ReportStatus.Good);
    }

    [Fact]
    public void Only_recent_failures_not_followed_by_a_success_count()
    {
        List<UpdateHistoryEntry> history =
        [
            new("KB-fixed", Now.AddDays(-1), UpdateOperationResult.Succeeded, 0),
            new("KB-fixed", Now.AddDays(-2), UpdateOperationResult.Failed, 1),
            new("KB-broken", Now.AddDays(-3), UpdateOperationResult.Failed, unchecked((int)0x80070643)),
            new("KB-broken", Now.AddDays(-4), UpdateOperationResult.Failed, unchecked((int)0x80070643)),
            new("KB-old", Now.AddDays(-60), UpdateOperationResult.Failed, 1),
        ];

        var item = UpdateStatusReport.Failures(history, Now);

        item.Status.Should().Be(ReportStatus.Warning);
        item.Detail!.Args.Should().Equal("1", "KB-broken", "0x80070643");
    }

    [Fact]
    public void Gpu_drivers_are_informational_and_point_to_the_manufacturer()
    {
        var items = UpdateStatusReport.VideoDrivers([new VideoDriver("Intel Arc", "Intel", "32.0.101", Now), new VideoDriver("Basic", null, null, null)]);

        items.Should().HaveCount(2).And.OnlyContain(static i => i.Status == ReportStatus.Info && i.Remedy != null && i.RemedyUri == null);
        items[0].Detail!.Args.Should().Equal("Intel Arc", "32.0.101", "2026-12-05");
        items[1].Detail!.Key.Should().EndWith("version-undated");
    }
}
