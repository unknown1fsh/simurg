namespace SsayCare.Rules;

/// <summary>
/// Temizlikten hariç tutulan klasör ve dosyalar (ADR-0024 §7): satır başına bir mutlak yol. Dosya yalnızca kapsamı
/// <b>daraltabilir</b>; Engine onu çağıranın LocalAppData'sından okur.
/// </summary>
public sealed class CleaningExclusions
{
    public const int MaxBytes = 64 * 1024;

    private readonly List<string> _paths;

    private CleaningExclusions(IEnumerable<string> paths) => _paths = [.. paths.Distinct(StringComparer.OrdinalIgnoreCase)];

    public static CleaningExclusions None { get; } = new([]);

    public IReadOnlyList<string> Paths => _paths;

    public static string FileIn(string localAppData) => Path.Combine(localAppData, "SsayCare", "exclusions.txt");

    public static CleaningExclusions Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new(text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(static p => Path.IsPathFullyQualified(p) && !p.Contains('\0', StringComparison.Ordinal))
            .Select(static p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p))));
    }

    /// <summary>Yolun kendisi ya da üst klasörlerinden biri listedeyse.</summary>
    public bool Contains(string path) =>
        _paths.Any(p => path.Equals(p, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(Path.EndsInDirectorySeparator(p) ? p : p + "\\", StringComparison.OrdinalIgnoreCase));
}
