using SsayCare.Core.Primitives;
using SsayCare.Core.Reports;

namespace SsayCare.Core.Health;

/// <summary>
/// Bir rapor öğesinin skora etkisi. <see cref="ItemKey"/> nokta ile bitiyorsa önek eşleşmesidir (ör. <c>firewall.</c>
/// tüm profilleri kapsar). <see cref="Cap"/>, aynı anahtardan gelen kesintilerin toplam sınırıdır.
/// </summary>
public sealed record HealthWeight(string Report, string ItemKey, int Bad, int Warning, int Cap)
{
    public bool Matches(string report, string itemKey) =>
        Report == report && (ItemKey.EndsWith('.') ? itemKey.StartsWith(ItemKey, StringComparison.Ordinal) : itemKey == ItemKey);
}

/// <summary>Raporlar dışında skora giren ölçümler. <c>null</c> = ölçülemedi: puan düşmez, "bilinmiyor" listelenir.</summary>
public sealed record HealthFacts(bool? RestoreProtectionEnabled, int InterruptedChangesets, long? SafeReclaimableBytes);

/// <param name="Source">Kesintinin kaynağı (<c>security.status/defender.realtime</c>); UI ve CLI açıklamada gösterir.</param>
/// <param name="Title">Kaynak öğenin başlığı.</param>
public sealed record HealthDeduction(string Source, int Points, LocalizedText Title, ReportStatus Status);

public sealed record HealthScore(int Value, IReadOnlyList<HealthDeduction> Deductions, IReadOnlyList<LocalizedText> Unknown, DateTimeOffset At);

/// <summary>
/// Açıklanabilir sağlık skoru (CLAUDE.md §6.1, docs/SCORING.md). 100'den başlar; her kesinti kaynağıyla listelenir.
/// Ağırlık tablosu belgeyle aynıdır (test denetler). Tabloda olmayan öğe puanı etkilemez; bilinmeyen öğe ceza almaz.
/// </summary>
public static class HealthScoring
{
    public const string RestoreSource = "facts/restore-protection";
    public const string InterruptedSource = "facts/interrupted-changesets";
    public const string ReclaimableSource = "facts/safe-reclaimable";

    public const int RestoreProtectionOff = 10;
    public const int InterruptedChangesets = 5;
    public const int ReclaimableOver1Gb = 2;
    public const int ReclaimableOver10Gb = 5;

    private const long Gigabyte = 1024L * 1024 * 1024;

    public static IReadOnlyList<HealthWeight> Weights { get; } =
    [
        new("security.status", "defender.realtime", 15, 8, 15),
        new("security.status", "defender", 15, 8, 15),
        new("security.status", "antivirus.product", 15, 10, 15),
        new("security.status", "defender.signatures", 8, 5, 8),
        new("security.status", "defender.tamper", 5, 3, 5),
        new("security.status", "firewall.", 10, 3, 20),
        new("security.status", "uac", 10, 5, 10),
        new("security.status", "smartscreen", 5, 3, 5),
        new("security.status", "administrators", 5, 3, 5),
        new("security.status", "secure-boot", 5, 3, 5),
        new("security.status", "tpm", 3, 2, 3),
        new("security.status", "memory-integrity", 3, 2, 3),
        new("security.status", "encryption", 5, 3, 5),
        new("security.status", "startup.entry", 5, 2, 10),
        new("security.status", "ports", 5, 2, 5),
        new("updates.status", "pending", 10, 5, 10),
        new("updates.status", "reboot", 5, 3, 5),
        new("updates.status", "failures", 5, 3, 5),
    ];

    public static HealthScore Score(IReadOnlyList<Report> reports, HealthFacts facts, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reports);
        ArgumentNullException.ThrowIfNull(facts);
        var deductions = new List<HealthDeduction>();
        var unknown = new List<LocalizedText>();
        var used = new Dictionary<HealthWeight, int>();

        foreach (var report in reports)
        {
            foreach (var item in report.Sections.SelectMany(static s => s.Items))
            {
                if (Weights.FirstOrDefault(w => w.Matches(report.Id.Value, item.Key)) is not { } weight)
                {
                    continue;
                }

                if (item.Status == ReportStatus.Unknown)
                {
                    unknown.Add(item.Title);
                    continue;
                }

                var points = item.Status switch
                {
                    ReportStatus.Bad => weight.Bad,
                    ReportStatus.Warning => weight.Warning,
                    _ => 0,
                };
                var already = used.GetValueOrDefault(weight);
                points = Math.Min(points, weight.Cap - already);
                if (points > 0)
                {
                    used[weight] = already + points;
                    deductions.Add(new HealthDeduction($"{report.Id.Value}/{item.Key}", points, item.Title, item.Status));
                }
            }
        }

        AddFacts(facts, deductions, unknown);
        var value = Math.Max(0, 100 - deductions.Sum(static d => d.Points));
        return new HealthScore(value, [.. deductions.OrderByDescending(static d => d.Points)], unknown, now);
    }

    private static void AddFacts(HealthFacts facts, List<HealthDeduction> deductions, List<LocalizedText> unknown)
    {
        switch (facts.RestoreProtectionEnabled)
        {
            case null:
                unknown.Add(new LocalizedText("health.fact.restore-protection"));
                break;
            case false:
                deductions.Add(new HealthDeduction(RestoreSource, RestoreProtectionOff, new LocalizedText("health.fact.restore-protection"), ReportStatus.Warning));
                break;
        }

        if (facts.InterruptedChangesets > 0)
        {
            deductions.Add(new HealthDeduction(InterruptedSource, InterruptedChangesets, new LocalizedText("health.fact.interrupted", facts.InterruptedChangesets.ToString(System.Globalization.CultureInfo.InvariantCulture)), ReportStatus.Warning));
        }

        switch (facts.SafeReclaimableBytes)
        {
            case null:
                unknown.Add(new LocalizedText("health.fact.reclaimable-unknown"));
                break;
            case >= 10 * Gigabyte:
                deductions.Add(Reclaimable(facts.SafeReclaimableBytes.Value, ReclaimableOver10Gb));
                break;
            case >= Gigabyte:
                deductions.Add(Reclaimable(facts.SafeReclaimableBytes.Value, ReclaimableOver1Gb));
                break;
        }
    }

    private static HealthDeduction Reclaimable(long bytes, int points) =>
        new(ReclaimableSource, points, new LocalizedText("health.fact.reclaimable", LocalizedText.BytesArg(bytes)), ReportStatus.Info);
}
