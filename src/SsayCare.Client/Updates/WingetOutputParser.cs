using System.Globalization;

namespace SsayCare.Client.Updates;

/// <summary>winget'in güncellenebilir paket satırı. Kimliği kısaltılmışsa (<see cref="IdTruncated"/>) güncellenemez.</summary>
public sealed record WingetUpgrade(string Name, string Id, string InstalledVersion, string AvailableVersion, string Source)
{
    public bool IdTruncated => Id.EndsWith('…');
}

/// <summary>
/// <c>winget upgrade</c> tablosunu ayrıştırır (ADR-0020 §3a). Başlıklar yerelleştirildiği için sütunlar adla değil, başlık
/// satırındaki kelimelerin başladığı görüntü sütunlarıyla bulunur; başlık, tire satırının hemen üstündeki satırdır.
/// winget doğu Asya karakterlerini iki sütun genişliğinde hizalar; konumlar bu yüzden görüntü genişliğiyle hesaplanır.
/// DOĞRULA: çok kelimeli yerelleştirilmiş başlık olursa tablo tanınmaz ve boş liste yerine hata döner.
/// </summary>
public static class WingetOutputParser
{
    private const int NameColumn = 0;
    private const int IdColumn = 1;
    private const int InstalledColumn = 2;
    private const int AvailableColumn = 3;
    private const int SourceColumn = 4;

    public static IReadOnlyList<WingetUpgrade> ParseUpgrades(IEnumerable<string> output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var lines = output.Select(Visible).ToList();
        var result = new List<WingetUpgrade>();
        var tables = 0;
        for (var i = 1; i < lines.Count; i++)
        {
            if (!IsRule(lines[i]))
            {
                continue;
            }

            var starts = ColumnStarts(lines[i - 1]);
            if (starts.Count is not (4 or 5))
            {
                throw new FormatException(string.Create(CultureInfo.InvariantCulture, $"Unexpected winget table header with {starts.Count} columns."));
            }

            tables++;
            for (i++; i < lines.Count && Row(lines[i], starts) is { } row; i++)
            {
                result.Add(row);
            }

            i--;
        }

        // "Güncelleme yok" iletisi tablo içermez; çıktının hiç tablo içermemesi başka bir şey değilse boş liste doğrudur.
        return tables == 0 ? [] : result;
    }

    /// <summary>İlerleme göstergesi aynı satıra <c>\r</c> ile yazılır; yalnızca son kısım görünür olandır.</summary>
    private static string Visible(string line)
    {
        var lastReturn = line.LastIndexOf('\r');
        return (lastReturn >= 0 ? line[(lastReturn + 1)..] : line).TrimEnd();
    }

    private static bool IsRule(string line) => line.Length >= 10 && line.All(static c => c == '-');

    private static List<int> ColumnStarts(string header)
    {
        var starts = new List<int>();
        var column = 0;
        var previousWasSpace = true;
        foreach (var c in header)
        {
            var isSpace = c == ' ';
            if (!isSpace && previousWasSpace)
            {
                starts.Add(column);
            }

            previousWasSpace = isSpace;
            column += Width(c);
        }

        return starts;
    }

    private static WingetUpgrade? Row(string line, List<int> starts)
    {
        var cells = Cells(line, starts);
        var id = cells[IdColumn];
        var installed = cells[InstalledColumn];
        var available = cells[AvailableColumn];

        // Alt bilgi ("44 upgrades available.") ya da boş satır: kimlik sütununa ulaşmaz.
        if (id.Length == 0 || installed.Length == 0 || available.Length == 0 || id.Contains(' ', StringComparison.Ordinal))
        {
            return null;
        }

        return new WingetUpgrade(cells[NameColumn], id, installed, available, starts.Count > SourceColumn ? cells[SourceColumn] : string.Empty);
    }

    private static string[] Cells(string line, List<int> starts)
    {
        var cells = new System.Text.StringBuilder[starts.Count];
        for (var i = 0; i < cells.Length; i++)
        {
            cells[i] = new System.Text.StringBuilder();
        }

        var column = 0;
        var cell = 0;
        foreach (var c in line)
        {
            while (cell + 1 < starts.Count && column >= starts[cell + 1])
            {
                cell++;
            }

            cells[cell].Append(c);
            column += Width(c);
        }

        return [.. cells.Select(static b => b.ToString().Trim())];
    }

    /// <summary>Doğu Asya geniş karakterleri konsolda iki sütun kaplar (Unicode EastAsianWidth W/F aralıklarının özeti).</summary>
    internal static int Width(char c) =>
        c is (>= 'ᄀ' and <= 'ᅟ') or (>= '⺀' and <= '꓏') or (>= '가' and <= '힣')
            or (>= '豈' and <= '﫿') or (>= '︰' and <= '﹏') or (>= '＀' and <= '｠') or (>= '￠' and <= '￦')
            ? 2
            : 1;
}
