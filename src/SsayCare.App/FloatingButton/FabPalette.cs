using System.Windows;
using System.Windows.Media;

namespace SsayCare.App.FloatingButton;

/// <summary>Yüzen buton ve menüsünün açık/koyu renkleri. Uygulama kaynaklarında aynı anahtarlar değiştirilir (DynamicResource).</summary>
public static class FabPalette
{
    public static void Apply(ResourceDictionary resources, bool dark)
    {
        ArgumentNullException.ThrowIfNull(resources);
        resources["Fab.Surface"] = Brush(dark ? 0xF2202020u : 0xF2F9F9F9u);
        resources["Fab.Card"] = Brush(dark ? 0xFF2D2D2Du : 0xFFEDEDEDu);
        resources["Fab.Stroke"] = Brush(dark ? 0x40FFFFFFu : 0x30000000u);
        resources["Fab.Foreground"] = Brush(dark ? 0xFFFFFFFFu : 0xFF1B1B1Bu);
        resources["Fab.SecondaryForeground"] = Brush(dark ? 0xB3FFFFFFu : 0xB31B1B1Bu);
    }

    private static SolidColorBrush Brush(uint argb)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        brush.Freeze();
        return brush;
    }
}
