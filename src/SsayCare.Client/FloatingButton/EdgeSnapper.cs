using SsayCare.Client.Settings;

namespace SsayCare.Client.FloatingButton;

/// <summary>Fiziksel piksel dikdörtgeni (monitör çalışma alanı ya da buton).</summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;

    public int Height => Bottom - Top;

    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
}

public enum ScreenEdge
{
    Left,
    Top,
    Right,
    Bottom,
}

/// <summary>Butonun yerleşimi: sol üst köşe (fiziksel piksel) ve yapıştığı kenar (yapışmadıysa null).</summary>
public readonly record struct Placement(int X, int Y, ScreenEdge? Edge);

/// <summary>
/// Yüzen butonun saf geometrisi: kenara mıknatıslama, yarı gizlenme (peek), görünür alanda tutma ve
/// monitöre göre göreli konum. Win32'den bağımsızdır; tamamı birim testlidir.
/// </summary>
public static class EdgeSnapper
{
    /// <summary>Butonu tamamen <paramref name="work"/> içinde tutar (monitör değişince ekran dışında kalmasın).</summary>
    public static Placement Clamp(PixelRect work, int x, int y, int size) =>
        new(Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - size)), Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - size)), null);

    /// <summary>En yakın kenara yapıştırır; diğer eksen çalışma alanı içinde kalır.</summary>
    public static Placement Snap(PixelRect work, int x, int y, int size)
    {
        var inside = Clamp(work, x, y, size);
        var centerX = inside.X + (size / 2);
        var centerY = inside.Y + (size / 2);
        var distances = new (ScreenEdge Edge, int Distance)[]
        {
            (ScreenEdge.Left, centerX - work.Left),
            (ScreenEdge.Right, work.Right - centerX),
            (ScreenEdge.Top, centerY - work.Top),
            (ScreenEdge.Bottom, work.Bottom - centerY),
        };
        var edge = distances.MinBy(static d => d.Distance).Edge;
        return edge switch
        {
            ScreenEdge.Left => new(work.Left, inside.Y, edge),
            ScreenEdge.Right => new(work.Right - size, inside.Y, edge),
            ScreenEdge.Top => new(inside.X, work.Top, edge),
            _ => new(inside.X, work.Bottom - size, edge),
        };
    }

    /// <summary>Kenara yapışmış butonu yarısı ekran dışında kalacak şekilde kaydırır; yapışmamışsa dokunmaz.</summary>
    public static Placement Peek(Placement placement, int size)
    {
        var half = size / 2;
        return placement.Edge switch
        {
            ScreenEdge.Left => placement with { X = placement.X - half },
            ScreenEdge.Right => placement with { X = placement.X + half },
            ScreenEdge.Top => placement with { Y = placement.Y - half },
            ScreenEdge.Bottom => placement with { Y = placement.Y + half },
            _ => placement,
        };
    }

    public static ButtonPosition ToRelative(string monitor, PixelRect work, Placement placement, int size)
    {
        var inside = Clamp(work, placement.X, placement.Y, size);
        return new ButtonPosition(monitor, Ratio(inside.X - work.Left, work.Width - size), Ratio(inside.Y - work.Top, work.Height - size));
    }

    public static Placement FromRelative(PixelRect work, ButtonPosition position, int size)
    {
        ArgumentNullException.ThrowIfNull(position);
        var rx = position.IsValid ? Math.Clamp(position.RelativeX, 0, 1) : 1;
        var ry = position.IsValid ? Math.Clamp(position.RelativeY, 0, 1) : 0.7;
        return Clamp(work, work.Left + (int)Math.Round(rx * (work.Width - size)), work.Top + (int)Math.Round(ry * (work.Height - size)), size);
    }

    /// <summary>İlk açılış / konum sıfırlama: birincil monitörde sağ kenar, yüksekliğin %70'i.</summary>
    public static Placement Default(PixelRect work, int size) => Snap(work, work.Right, work.Top + (int)((work.Height - size) * 0.7), size);

    private static double Ratio(int offset, int span) => span <= 0 ? 0 : Math.Clamp(offset / (double)span, 0, 1);
}
