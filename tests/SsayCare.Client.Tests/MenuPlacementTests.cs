using SsayCare.Client.FloatingButton;

namespace SsayCare.Client.Tests;

public sealed class MenuPlacementTests
{
    private static readonly PixelRect Work = new(0, 0, 1920, 1040);

    [Fact]
    public void Button_on_the_right_edge_opens_the_menu_to_its_left()
    {
        var rect = MenuPlacement.Place(new PixelRect(1864, 500, 1920, 556), Work, 240, 200, 8);

        rect.Should().Be(new PixelRect(1864 - 8 - 240, 500, 1864 - 8, 700));
    }

    [Fact]
    public void Button_on_the_left_edge_opens_the_menu_to_its_right()
    {
        var rect = MenuPlacement.Place(new PixelRect(0, 100, 56, 156), Work, 240, 200, 8);

        rect.Left.Should().Be(64);
    }

    [Fact]
    public void Menu_never_leaves_the_work_area()
    {
        var rect = MenuPlacement.Place(new PixelRect(1864, 1000, 1920, 1056), Work, 240, 300, 8);

        rect.Bottom.Should().Be(Work.Bottom);
        rect.Top.Should().BeGreaterThanOrEqualTo(Work.Top);
    }

    [Fact]
    public void Menu_larger_than_the_work_area_is_pinned_to_its_top_left()
    {
        var small = new PixelRect(0, 0, 200, 150);

        var rect = MenuPlacement.Place(new PixelRect(150, 50, 200, 100), small, 240, 300, 8);

        rect.Left.Should().Be(0);
        rect.Top.Should().Be(0);
    }
}
