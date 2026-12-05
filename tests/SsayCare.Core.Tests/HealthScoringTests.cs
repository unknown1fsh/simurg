using System.Globalization;
using SsayCare.Core.Health;
using SsayCare.Core.Primitives;
using SsayCare.Core.Reports;

namespace SsayCare.Core.Tests;

public sealed class HealthScoringTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly HealthFacts Healthy = new(true, 0, 0);

    [Fact]
    public void A_clean_system_scores_100_with_no_deductions()
    {
        var score = HealthScoring.Score([Security(("defender.realtime", ReportStatus.Good), ("uac", ReportStatus.Info))], Healthy, Now);

        score.Value.Should().Be(100);
        score.Deductions.Should().BeEmpty();
        score.Unknown.Should().BeEmpty();
    }

    [Fact]
    public void Every_deduction_names_its_source_and_prefix_keys_are_capped()
    {
        var report = Security(
            ("defender.realtime", ReportStatus.Bad),
            ("firewall.domain", ReportStatus.Bad),
            ("firewall.private", ReportStatus.Bad),
            ("firewall.public", ReportStatus.Bad),
            ("uac", ReportStatus.Warning));

        var score = HealthScoring.Score([report], Healthy, Now);

        score.Deductions.Sum(static d => d.Points).Should().Be(15 + 20 + 5);
        score.Value.Should().Be(60);
        score.Deductions.Should().OnlyContain(static d => d.Source.StartsWith("security.status/", StringComparison.Ordinal));
        score.Deductions[0].Points.Should().BeGreaterThanOrEqualTo(score.Deductions[^1].Points, "largest first");
    }

    [Fact]
    public void Unknown_and_unlisted_items_never_cost_points()
    {
        var score = HealthScoring.Score([Security(("defender.realtime", ReportStatus.Unknown), ("not.weighted", ReportStatus.Bad))], new HealthFacts(null, 0, null), Now);

        score.Value.Should().Be(100);
        score.Unknown.Should().HaveCount(3, "the item, the restore status and the reclaimable space were not measured");
    }

    [Theory]
    [InlineData(false, 0, 0L, 90)]
    [InlineData(true, 2, 0L, 95)]
    [InlineData(true, 0, 2L * 1024 * 1024 * 1024, 98)]
    [InlineData(true, 0, 20L * 1024 * 1024 * 1024, 95)]
    [InlineData(true, 0, 512L * 1024 * 1024, 100)]
    public void Facts_deduct_documented_points(bool protection, int interrupted, long reclaimable, int expected) =>
        HealthScoring.Score([], new HealthFacts(protection, interrupted, reclaimable), Now).Value.Should().Be(expected);

    [Fact]
    public void The_score_never_drops_below_zero()
    {
        var items = HealthScoring.Weights.Where(static w => w.Report == "security.status")
            .Select(static w => (w.ItemKey.EndsWith('.') ? w.ItemKey + "x" : w.ItemKey, ReportStatus.Bad)).ToArray();
        var updates = new Report(new ActionId("updates.status"), Now, [new ReportSection("s", new LocalizedText("t"),
            [new ReportItem("pending", new LocalizedText("p"), ReportStatus.Bad), new ReportItem("reboot", new LocalizedText("r"), ReportStatus.Bad), new ReportItem("failures", new LocalizedText("f"), ReportStatus.Bad)])]);

        HealthScoring.Score([Security(items), updates], new HealthFacts(false, 3, 50L * 1024 * 1024 * 1024), Now).Value.Should().Be(0);
    }

    [Fact]
    public void The_weight_table_in_docs_matches_the_code()
    {
        var doc = File.ReadAllLines(Path.Combine(RepoRoot(), "docs", "SCORING.md"));
        var rows = doc
            .Where(static l => l.StartsWith("| security.status", StringComparison.Ordinal) || l.StartsWith("| updates.status", StringComparison.Ordinal))
            .Select(static l => l.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Select(static c => new HealthWeight(c[0], c[1], Int(c[2]), Int(c[3]), Int(c[4])))
            .ToList();

        rows.Should().Equal(HealthScoring.Weights);
        doc.Should().Contain(l => l.Contains(HealthScoring.RestoreSource, StringComparison.Ordinal) && l.EndsWith($"| {HealthScoring.RestoreProtectionOff} |", StringComparison.Ordinal));
        doc.Should().Contain(l => l.Contains(HealthScoring.InterruptedSource, StringComparison.Ordinal) && l.EndsWith($"| {HealthScoring.InterruptedChangesets} |", StringComparison.Ordinal));
        doc.Should().Contain(l => l.Contains("≥ 1 GB", StringComparison.Ordinal) && l.EndsWith($"| {HealthScoring.ReclaimableOver1Gb} |", StringComparison.Ordinal));
        doc.Should().Contain(l => l.Contains("≥ 10 GB", StringComparison.Ordinal) && l.EndsWith($"| {HealthScoring.ReclaimableOver10Gb} |", StringComparison.Ordinal));
    }

    private static int Int(string value) => int.Parse(value, CultureInfo.InvariantCulture);

    private static Report Security(params (string Key, ReportStatus Status)[] items) =>
        new(new ActionId("security.status"), Now, [new ReportSection("s", new LocalizedText("t"), [.. items.Select(static i => new ReportItem(i.Key, new LocalizedText(i.Key), i.Status))])]);

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SsayCare.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}
