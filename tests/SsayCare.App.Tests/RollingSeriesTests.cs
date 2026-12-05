using AwesomeAssertions;
using SsayCare.App.ViewModels;

namespace SsayCare.App.Tests;

public sealed class RollingSeriesTests
{
    [Fact]
    public void Points_grow_from_the_left_edge()
    {
        var series = new RollingSeries(capacity: 5);
        series.Add(0);
        series.Add(100);

        var points = series.ToPoints();

        points.Should().HaveCount(2);
        points[0].X.Should().Be(0);
        points[1].X.Should().Be(RollingSeries.Width / 4);
        points[0].Y.Should().Be(RollingSeries.Height);
        points[1].Y.Should().Be(0);
    }

    [Fact]
    public void Full_series_spans_the_width_and_drops_the_oldest_sample()
    {
        var series = new RollingSeries(capacity: 3);
        foreach (var value in new[] { 10d, 20d, 30d, 40d })
        {
            series.Add(value);
        }

        var points = series.ToPoints();

        series.Count.Should().Be(3);
        points[0].X.Should().Be(0);
        points[^1].X.Should().Be(RollingSeries.Width);
        points[0].Y.Should().Be(RollingSeries.Height - (0.2 * RollingSeries.Height));
    }

    [Fact]
    public void Values_are_clamped_to_percent_range()
    {
        var series = new RollingSeries(capacity: 2);
        series.Add(-5);
        series.Add(150);

        var points = series.ToPoints();

        points[0].Y.Should().Be(RollingSeries.Height);
        points[1].Y.Should().Be(0);
    }
}
