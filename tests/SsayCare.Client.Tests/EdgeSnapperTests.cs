using SsayCare.Client.FloatingButton;
using SsayCare.Client.Settings;

namespace SsayCare.Client.Tests;

public sealed class EdgeSnapperTests
{
    private static readonly PixelRect Work = new(0, 0, 1920, 1040);
    private const int Size = 56;

    [Theory]
    [InlineData(10, 500, ScreenEdge.Left, 0, 500)]
    [InlineData(1800, 500, ScreenEdge.Right, 1920 - Size, 500)]
    [InlineData(900, 5, ScreenEdge.Top, 900, 0)]
    [InlineData(900, 1000, ScreenEdge.Bottom, 900, 1040 - Size)]
    public void Snaps_to_the_nearest_edge(int x, int y, ScreenEdge edge, int expectedX, int expectedY) =>
        EdgeSnapper.Snap(Work, x, y, Size).Should().Be(new Placement(expectedX, expectedY, edge));

    [Fact]
    public void Dropping_outside_the_work_area_keeps_the_button_fully_visible()
    {
        var placement = EdgeSnapper.Clamp(Work, 5000, -300, Size);

        placement.X.Should().Be(1920 - Size);
        placement.Y.Should().Be(0);
    }

    [Fact]
    public void Peek_hides_half_the_button_beyond_the_snapped_edge_only()
    {
        EdgeSnapper.Peek(new Placement(1920 - Size, 300, ScreenEdge.Right), Size).X.Should().Be(1920 - (Size / 2));
        EdgeSnapper.Peek(new Placement(0, 300, ScreenEdge.Left), Size).X.Should().Be(-(Size / 2));
        EdgeSnapper.Peek(new Placement(400, 300, null), Size).Should().Be(new Placement(400, 300, null));
    }

    [Fact]
    public void Relative_position_survives_a_resolution_change()
    {
        var saved = EdgeSnapper.ToRelative(@"\.\DISPLAY2", Work, new Placement(1920 - Size, 492, ScreenEdge.Right), Size);

        var smaller = new PixelRect(0, 0, 1280, 680);
        var restored = EdgeSnapper.FromRelative(smaller, saved, Size);

        restored.X.Should().Be(1280 - Size);
        restored.Y.Should().BeInRange(310, 314);
    }

    [Fact]
    public void Corrupt_relative_values_fall_back_to_a_visible_default()
    {
        var restored = EdgeSnapper.FromRelative(Work, new ButtonPosition("x", double.NaN, double.PositiveInfinity), Size);

        Work.Contains(restored.X, restored.Y).Should().BeTrue();
        Work.Contains(restored.X + Size - 1, restored.Y + Size - 1).Should().BeTrue();
    }

    [Fact]
    public void Second_monitor_left_of_primary_uses_negative_coordinates()
    {
        var left = new PixelRect(-2560, 0, 0, 1400);

        var placement = EdgeSnapper.Snap(left, -40, 700, Size);

        placement.Should().Be(new Placement(-Size, 700, ScreenEdge.Right));
    }
}
