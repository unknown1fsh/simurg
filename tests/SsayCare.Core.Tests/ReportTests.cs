using SsayCare.Core.Primitives;
using SsayCare.Core.Reports;

namespace SsayCare.Core.Tests;

public sealed class ReportTests
{
    [Theory]
    [InlineData("windowsdefender://threatsettings")]
    [InlineData("ms-settings:privacy-webcam")]
    [InlineData("ms-settings:windowsupdate")]
    public void Windows_settings_links_are_allowed(string uri) =>
        new ReportItem("k", new LocalizedText("t"), ReportStatus.Bad, RemedyUri: uri).RemedyUri.Should().Be(uri);

    [Theory]
    [InlineData("https://example.com")]
    [InlineData("file:///C:/Windows/System32/cmd.exe")]
    [InlineData("ms-settings:privacy\"&calc")]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData("search-ms:query=x")]
    public void Anything_else_is_rejected(string uri)
    {
        var act = () => new ReportItem("k", new LocalizedText("t"), ReportStatus.Bad, RemedyUri: uri);

        act.Should().Throw<ArgumentException>();
        RemedyLinks.IsAllowed(uri).Should().BeFalse();
    }

    [Fact]
    public void Worst_item_status_summarizes_sections_and_reports()
    {
        var report = new Report(
            new ActionId("security.status"),
            DateTimeOffset.UnixEpoch,
            [
                new ReportSection("a", new LocalizedText("a"), [Item(ReportStatus.Good), Item(ReportStatus.Warning)]),
                new ReportSection("b", new LocalizedText("b"), [Item(ReportStatus.Info)]),
            ]);

        report.Sections[0].Status.Should().Be(ReportStatus.Warning);
        report.Status.Should().Be(ReportStatus.Warning);
    }

    private static ReportItem Item(ReportStatus status) => new("k", new LocalizedText("t"), status);
}
