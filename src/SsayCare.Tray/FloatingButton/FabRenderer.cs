using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using SsayCare.Client.FloatingButton;

namespace SsayCare.Tray.FloatingButton;

/// <summary>
/// Yüzen butonun görüntüsü (GDI+): sağlık halkası, iş sürerken dönen yay, yüzey ve vektör simge.
/// Ölçüler 96 DPI'da tasarlanır, <c>scale</c> ile monitör DPI'ına büyütülür. Çizim yalnızca durum değişince yapılır.
/// </summary>
internal static class FabRenderer
{
    private const float RingThickness = 3f;
    private const float SurfaceInset = 5f;
    private const float IconSize = 22f;

    // Simge (24 birimlik tasarım ızgarası): büyük ve küçük dört köşeli yıldız. Sınırları 2..22 aralığıdır.
    private static readonly PointF[] LargeSparkle =
    [
        new(12, 2), new(14, 10), new(22, 12), new(14, 14), new(12, 22), new(10, 14), new(2, 12), new(10, 10),
    ];

    private static readonly PointF[] SmallSparkle =
    [
        new(19, 2), new(19.8f, 4.2f), new(22, 5), new(19.8f, 5.8f), new(19, 8), new(18.2f, 5.8f), new(16, 5), new(18.2f, 4.2f),
    ];

    /// <param name="size">Fiziksel piksel kenar uzunluğu.</param>
    /// <param name="busyAngle">null değilse dönen yay bu açıda çizilir.</param>
    public static Bitmap Render(int size, double scale, HealthRing ring, float? busyAngle, Color accent, FabPalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        var ringWidth = (float)(RingThickness * scale);
        var half = ringWidth / 2;
        var ringRect = new RectangleF(half, half, size - ringWidth, size - ringWidth);
        using (var ringPen = new Pen(FabPalette.RingColor(ring), ringWidth))
        {
            g.DrawEllipse(ringPen, ringRect);
        }

        if (busyAngle is { } angle)
        {
            using var arcPen = new Pen(accent, ringWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(arcPen, ringRect, angle, 60);
        }

        var inset = (float)(SurfaceInset * scale);
        var surface = new RectangleF(inset, inset, size - (2 * inset), size - (2 * inset));
        using (var fill = new SolidBrush(palette.Surface))
        using (var stroke = new Pen(palette.Stroke, Math.Max(1f, (float)scale)))
        {
            g.FillEllipse(fill, surface);
            g.DrawEllipse(stroke, surface);
        }

        DrawIcon(g, size, scale, palette.Foreground);
        return bitmap;
    }

    private static void DrawIcon(Graphics g, int size, double scale, Color color)
    {
        // Tasarım ızgarasındaki 2..22 aralığı simge kutusunu doldurur (WPF Viewbox ile aynı yerleşim).
        var box = (float)(IconSize * scale);
        var unit = box / 20f;
        var origin = (size - box) / 2f;
        using var path = new GraphicsPath();
        path.AddPolygon(LargeSparkle);
        path.AddPolygon(SmallSparkle);
        using var transform = new Matrix();
        transform.Translate(origin, origin);
        transform.Scale(unit, unit);
        transform.Translate(-2, -2);
        path.Transform(transform);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }
}
