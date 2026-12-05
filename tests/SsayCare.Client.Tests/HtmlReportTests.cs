using System.Globalization;
using SsayCare.Client.Automation;
using SsayCare.Client.Reports;
using SsayCare.Core.Health;
using SsayCare.Core.Primitives;
using SsayCare.Core.Reports;
using SsayCare.Testing;

namespace SsayCare.Client.Tests;

public sealed class HtmlReportTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Report_text_from_the_system_is_escaped_and_nothing_external_is_loaded()
    {
        const string hostile = "<script>alert(1)</script><img src=x onerror=y>";
        var report = new Report(new ActionId("security.status"), DateTimeOffset.UnixEpoch,
        [
            new ReportSection("s", new LocalizedText("cli.unknown-report", hostile),
            [
                new ReportItem("i", new LocalizedText("cli.unknown-profile", hostile), ReportStatus.Bad, new LocalizedText("cli.written", "\"quoted\" & <b>")),
            ]),
        ]);

        var html = HtmlReport.Render(report, new CultureInfo("en"));

        html.Should().NotContain("<script").And.NotContain("<img").And.NotContain("<b>");
        html.Should().Contain("&lt;script&gt;");
        html.Should().Contain("default-src 'none'");
        html.Should().NotContain("http://").And.NotContain("https://");
    }

    [Fact]
    public void Health_report_lists_points_and_sources()
    {
        var score = new HealthScore(85, [new HealthDeduction("security.status/uac", 15, new LocalizedText("health.fact.restore-protection"), ReportStatus.Bad)], [], DateTimeOffset.UnixEpoch);

        var html = HtmlReport.Render(score, new CultureInfo("tr"));

        html.Should().Contain("85 / 100").And.Contain("−15").And.Contain("security.status/uac").And.Contain("lang=\"tr\"");
    }

    [Fact]
    public void The_scheduled_log_rotates_instead_of_growing_forever()
    {
        var path = _temp.Combine("logs", "scheduled.log");
        var log = new ScheduledRunLog(path);
        log.Append(DateTimeOffset.UnixEpoch, "first\nline");
        File.AppendAllText(path, new string('x', (int)ScheduledRunLog.MaxBytes + 1));

        log.Append(DateTimeOffset.UnixEpoch, "second");

        File.Exists(path + ".old").Should().BeTrue();
        File.ReadAllLines(path).Should().ContainSingle().Which.Should().EndWith("second");
        File.ReadAllText(path + ".old").Should().Contain("first line");
    }
}
