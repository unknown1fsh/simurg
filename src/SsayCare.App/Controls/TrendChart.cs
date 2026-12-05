using System.Windows;
using System.Windows.Media;

namespace SsayCare.App.Controls;

/// <summary>
/// Dolgulu çizgi grafiği. Noktalar sabit bir mantıksal tuvaldedir (<see cref="LogicalWidth"/> x <see cref="LogicalHeight"/>,
/// y aşağı doğru); grafik bulunduğu alana gerilir ama çizgi kalınlığı gerilmez. Y ekseni ölçeklenmez: %0 tabanda, %100
/// tepededir; böylece küçük dalgalanmalar büyük düşüş gibi görünmez.
/// </summary>
public sealed class TrendChart : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(
        nameof(Points), typeof(PointCollection), typeof(TrendChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LogicalWidthProperty = DependencyProperty.Register(
        nameof(LogicalWidth), typeof(double), typeof(TrendChart),
        new FrameworkPropertyMetadata(360d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LogicalHeightProperty = DependencyProperty.Register(
        nameof(LogicalHeight), typeof(double), typeof(TrendChart),
        new FrameworkPropertyMetadata(80d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(
        nameof(LineBrush), typeof(Brush), typeof(TrendChart),
        new FrameworkPropertyMetadata(Brushes.MediumPurple, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillBrushProperty = DependencyProperty.Register(
        nameof(FillBrush), typeof(Brush), typeof(TrendChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush), typeof(Brush), typeof(TrendChart),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromArgb(0x26, 0x80, 0x80, 0x80)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LineThicknessProperty = DependencyProperty.Register(
        nameof(LineThickness), typeof(double), typeof(TrendChart),
        new FrameworkPropertyMetadata(2.5d, FrameworkPropertyMetadataOptions.AffectsRender));

    public PointCollection? Points
    {
        get => (PointCollection?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public double LogicalWidth
    {
        get => (double)GetValue(LogicalWidthProperty);
        set => SetValue(LogicalWidthProperty, value);
    }

    public double LogicalHeight
    {
        get => (double)GetValue(LogicalHeightProperty);
        set => SetValue(LogicalHeightProperty, value);
    }

    public Brush LineBrush
    {
        get => (Brush)GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    /// <summary>Çizginin altındaki alan; null ise dolgu yok.</summary>
    public Brush? FillBrush
    {
        get => (Brush?)GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    public Brush GridBrush
    {
        get => (Brush)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public double LineThickness
    {
        get => (double)GetValue(LineThicknessProperty);
        set => SetValue(LineThicknessProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0 || LogicalWidth <= 0 || LogicalHeight <= 0)
        {
            return;
        }

        var gridPen = new Pen(GridBrush, 1) { DashStyle = new DashStyle([4, 4], 0) };
        foreach (var fraction in (double[])[0.25, 0.5, 0.75])
        {
            var y = Math.Round(height * fraction) + 0.5;
            drawingContext.DrawLine(gridPen, new Point(0, y), new Point(width, y));
        }

        drawingContext.DrawLine(new Pen(GridBrush, 1), new Point(0, height - 0.5), new Point(width, height - 0.5));

        var points = Points;
        if (points is null || points.Count < 2)
        {
            return;
        }

        var sx = width / LogicalWidth;
        var sy = height / LogicalHeight;
        var scaled = points.Select(p => new Point(p.X * sx, p.Y * sy)).ToList();

        if (FillBrush is { } fill)
        {
            var area = new StreamGeometry();
            using (var context = area.Open())
            {
                context.BeginFigure(new Point(scaled[0].X, height), isFilled: true, isClosed: true);
                context.PolyLineTo(scaled, isStroked: false, isSmoothJoin: false);
                context.LineTo(new Point(scaled[^1].X, height), isStroked: false, isSmoothJoin: false);
            }

            area.Freeze();
            drawingContext.DrawGeometry(fill, null, area);
        }

        var line = new StreamGeometry();
        using (var context = line.Open())
        {
            context.BeginFigure(scaled[0], isFilled: false, isClosed: false);
            context.PolyLineTo(scaled.Skip(1).ToList(), isStroked: true, isSmoothJoin: true);
        }

        line.Freeze();
        var linePen = new Pen(LineBrush, LineThickness) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        drawingContext.DrawGeometry(null, linePen, line);

        // Son nokta vurgusu: grafiğin "şimdi" ucu.
        var last = scaled[^1];
        drawingContext.DrawEllipse(LineBrush, null, last, LineThickness + 1.5, LineThickness + 1.5);
    }
}
