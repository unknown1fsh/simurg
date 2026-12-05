using System.Windows;
using System.Windows.Media;

namespace SsayCare.App.ViewModels;

/// <summary>
/// Son <see cref="Capacity"/> yüzde örneğini tutar ve <see cref="Controls.TrendChart"/>'ın mantıksal tuvaline
/// (<see cref="Width"/> x <see cref="Height"/>) yerleştirir. Yalnızca sayfa açıkken beslenir; bellekte kalıcı değildir.
/// </summary>
public sealed class RollingSeries(int capacity = RollingSeries.DefaultCapacity)
{
    /// <summary>2 sn aralıkla 2 dakika.</summary>
    public const int DefaultCapacity = 60;
    public const double Width = 360;
    public const double Height = 80;

    private readonly Queue<double> _values = new();

    public int Capacity { get; } = capacity > 1 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));

    public int Count => _values.Count;

    public void Add(double percent)
    {
        _values.Enqueue(Math.Clamp(percent, 0, 100));
        while (_values.Count > Capacity)
        {
            _values.Dequeue();
        }
    }

    /// <summary>
    /// En eski örnek sol kenardadır; seri dolana kadar grafik soldan sağa büyür, dolunca kayar. (Sağa yaslamak ilk
    /// saniyelerde sağ kenarda dikey bir sivri çizgi üretiyordu.)
    /// </summary>
    public PointCollection ToPoints()
    {
        var points = new PointCollection(_values.Count);
        var step = Width / (Capacity - 1);
        var x = 0d;
        foreach (var value in _values)
        {
            points.Add(new Point(x, Height - (value / 100 * Height)));
            x += step;
        }

        points.Freeze();
        return points;
    }
}
