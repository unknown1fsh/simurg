namespace SsayCare.Client.FloatingButton;

/// <summary>Hızlı menünün yerleşimi: butonun daha geniş boşluk olan yanına açılır, çalışma alanından taşmaz.</summary>
public static class MenuPlacement
{
    public static PixelRect Place(PixelRect anchor, PixelRect work, int width, int height, int gap)
    {
        var roomLeft = anchor.Left - work.Left;
        var roomRight = work.Right - anchor.Right;
        var x = roomRight > roomLeft ? anchor.Right + gap : anchor.Left - gap - width;
        x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - width));
        var y = Math.Clamp(anchor.Top, work.Top, Math.Max(work.Top, work.Bottom - height));
        return new PixelRect(x, y, x + width, y + height);
    }
}
