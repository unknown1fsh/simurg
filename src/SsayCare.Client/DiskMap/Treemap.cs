namespace SsayCare.Client.DiskMap;

public readonly record struct TreemapRect(double X, double Y, double Width, double Height)
{
    public double Area => Width * Height;
}

public sealed record TreemapTile<T>(T Item, long Size, TreemapRect Bounds);

/// <summary>
/// Kareleştirilmiş treemap yerleşimi (Bruls, Huizing, van Wijk 2000): kutular boyutla orantılı alan kaplar ve en-boy
/// oranları 1'e yakın tutulur. UI'dan bağımsızdır; WPF görünümü yalnızca dikdörtgenleri çizer.
/// </summary>
public static class Treemap
{
    public static IReadOnlyList<TreemapTile<T>> Layout<T>(IReadOnlyList<(T Item, long Size)> items, TreemapRect bounds)
    {
        ArgumentNullException.ThrowIfNull(items);
        var sorted = items.Where(static i => i.Size > 0).OrderByDescending(static i => i.Size).ToList();
        var total = sorted.Sum(static i => (double)i.Size);
        var tiles = new List<TreemapTile<T>>(sorted.Count);
        if (sorted.Count == 0 || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return tiles;
        }

        var scale = bounds.Area / total;
        var remaining = bounds;
        var row = new List<(T Item, long Size, double Area)>();
        foreach (var (item, size) in sorted)
        {
            var area = size * scale;
            var side = Math.Min(remaining.Width, remaining.Height);
            if (row.Count > 0 && Worst(row, side, extra: area) > Worst(row, side, extra: null))
            {
                remaining = Place(row, remaining, tiles);
                row.Clear();
            }

            row.Add((item, size, area));
        }

        Place(row, remaining, tiles);
        return tiles;
    }

    /// <summary>Satırdaki en kötü (en büyük) en-boy oranı; <paramref name="extra"/> verilirse o kutu eklenmiş gibi.</summary>
    private static double Worst<T>(List<(T Item, long Size, double Area)> row, double side, double? extra)
    {
        var sum = row.Sum(static r => r.Area) + (extra ?? 0);
        var max = Math.Max(row.Max(static r => r.Area), extra ?? 0);
        var min = extra is { } e ? Math.Min(row.Min(static r => r.Area), e) : row.Min(static r => r.Area);
        var sideSquared = side * side;
        var sumSquared = sum * sum;
        return Math.Max(sideSquared * max / sumSquared, sumSquared / (sideSquared * min));
    }

    /// <summary>Satırı kalan alanın kısa kenarı boyunca yerleştirir ve kalan dikdörtgeni döndürür.</summary>
    private static TreemapRect Place<T>(List<(T Item, long Size, double Area)> row, TreemapRect bounds, List<TreemapTile<T>> tiles)
    {
        var sum = row.Sum(static r => r.Area);
        if (bounds.Width >= bounds.Height)
        {
            var width = sum / bounds.Height;
            var y = bounds.Y;
            foreach (var (item, size, area) in row)
            {
                var height = area / width;
                tiles.Add(new TreemapTile<T>(item, size, new TreemapRect(bounds.X, y, width, height)));
                y += height;
            }

            return new TreemapRect(bounds.X + width, bounds.Y, Math.Max(0, bounds.Width - width), bounds.Height);
        }
        else
        {
            var height = sum / bounds.Width;
            var x = bounds.X;
            foreach (var (item, size, area) in row)
            {
                var width = area / height;
                tiles.Add(new TreemapTile<T>(item, size, new TreemapRect(x, bounds.Y, width, height)));
                x += width;
            }

            return new TreemapRect(bounds.X, bounds.Y + height, bounds.Width, Math.Max(0, bounds.Height - height));
        }
    }
}
