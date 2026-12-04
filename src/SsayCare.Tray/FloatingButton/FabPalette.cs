using System.Drawing;
using Microsoft.Win32;
using SsayCare.Client.FloatingButton;
using SsayCare.Client.Settings;

namespace SsayCare.Tray.FloatingButton;

/// <summary>
/// Yüzen buton ve hızlı menünün açık/koyu renkleri; ana penceredeki Fluent tonlarıyla aynı değerler.
/// "Sistem" teması Windows'un uygulama modu tercihinden okunur (<c>AppsUseLightTheme</c>).
/// </summary>
internal sealed record FabPalette(Color Surface, Color Card, Color Stroke, Color Foreground, Color SecondaryForeground)
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static FabPalette Dark { get; } = new(
        Color.FromArgb(0xF2, 0x20, 0x20, 0x20),
        Color.FromArgb(0x2D, 0x2D, 0x2D),
        Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF),
        Color.White,
        Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF));

    public static FabPalette Light { get; } = new(
        Color.FromArgb(0xF2, 0xF9, 0xF9, 0xF9),
        Color.FromArgb(0xED, 0xED, 0xED),
        Color.FromArgb(0x30, 0x00, 0x00, 0x00),
        Color.FromArgb(0x1B, 0x1B, 0x1B),
        Color.FromArgb(0xB3, 0x1B, 0x1B, 0x1B));

    /// <summary>Menü gibi opak pencereler için yüzey rengi (WinForms arka planı alfa taşımaz).</summary>
    public Color OpaqueSurface => Color.FromArgb(255, Surface);

    /// <summary>Opak pencerelerde ikincil metin: alfa yerine yüzeyle karıştırılmış renk.</summary>
    public Color OpaqueSecondaryForeground => Blend(SecondaryForeground, OpaqueSurface);

    public static FabPalette For(ThemePreference preference) => preference switch
    {
        ThemePreference.Light => Light,
        ThemePreference.Dark => Dark,
        _ => SystemUsesLightTheme() ? Light : Dark,
    };

    public static Color RingColor(HealthRing ring) => ring switch
    {
        HealthRing.Good => Color.FromArgb(0x43, 0xA0, 0x47),
        HealthRing.Attention => Color.FromArgb(0xF9, 0xA8, 0x25),
        _ => Color.FromArgb(0x8A, 0x8A, 0x8A),
    };

    private static bool SystemUsesLightTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
    }

    private static Color Blend(Color top, Color bottom)
    {
        var a = top.A / 255.0;
        return Color.FromArgb(
            (int)Math.Round((top.R * a) + (bottom.R * (1 - a))),
            (int)Math.Round((top.G * a) + (bottom.G * (1 - a))),
            (int)Math.Round((top.B * a) + (bottom.B * (1 - a))));
    }
}
