using System.Text.RegularExpressions;
using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;

namespace SsayCare.Core.Reports;

/// <summary>Rapor öğesinin durumu. Sıra önemlidir: en kötü durum bölümün ve raporun özetidir.</summary>
public enum ReportStatus
{
    Good,
    Info,
    Unknown,
    Warning,
    Bad,
}

/// <summary>
/// Salt okuma raporunun tanımı (ADR-0019). Kimlik eylem kimlikleriyle aynı biçim ve ad alanındadır; Engine çakışmaya izin
/// vermez. Raporlar hiçbir şey değiştirmez, changeset açmaz.
/// </summary>
public sealed record ReportDescriptor(ActionId Id, ActionCategory Category, LocalizedText Title, LocalizedText Description, ActionScope Scope);

/// <summary>Raporun tek satırı.</summary>
public sealed record ReportItem
{
    /// <param name="Key">Bölüm içinde kararlı kimlik (UI ve CLI için).</param>
    /// <param name="Remedy">"Nasıl düzeltilir" metni.</param>
    /// <param name="RemedyUri">Windows'un kendi ayar sayfası; yalnızca <see cref="RemedyLinks"/> izin listesindeki şemalar.</param>
    public ReportItem(string Key, LocalizedText Title, ReportStatus Status, LocalizedText? Detail = null, LocalizedText? Remedy = null, string? RemedyUri = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Key);
        ArgumentNullException.ThrowIfNull(Title);
        if (RemedyUri is not null && !RemedyLinks.IsAllowed(RemedyUri))
        {
            throw new ArgumentException($"Remedy link '{RemedyUri}' is not an allowed Windows settings link.", nameof(RemedyUri));
        }

        this.Key = Key;
        this.Title = Title;
        this.Status = Status;
        this.Detail = Detail;
        this.Remedy = Remedy;
        this.RemedyUri = RemedyUri;
    }

    public string Key { get; }

    public LocalizedText Title { get; }

    public ReportStatus Status { get; }

    public LocalizedText? Detail { get; }

    public LocalizedText? Remedy { get; }

    public string? RemedyUri { get; }
}

public sealed record ReportSection(string Key, LocalizedText Title, IReadOnlyList<ReportItem> Items)
{
    public ReportStatus Status => Items.Count == 0 ? ReportStatus.Good : Items.Max(static i => i.Status);
}

public sealed record Report(ActionId Id, DateTimeOffset GeneratedAt, IReadOnlyList<ReportSection> Sections)
{
    public ReportStatus Status => Sections.Count == 0 ? ReportStatus.Good : Sections.Max(static s => s.Status);
}

/// <summary>
/// Çözüm bağlantıları yalnızca Windows'un kendi ayar sayfalarını açabilir. İstemci de açmadan önce aynı denetimi yapar:
/// Engine'den gelen bir metin rastgele bir program ya da web adresi başlatamaz.
/// </summary>
public static partial class RemedyLinks
{
    public static bool IsAllowed(string? uri) => uri is { Length: <= 128 } && Pattern().IsMatch(uri);

    [GeneratedRegex("^(ms-settings|windowsdefender):[a-z0-9\\-/]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}

/// <summary>Salt okuma sistem sorguları. Raporlar yazma yetenekli hiçbir bağımlılık almaz.</summary>
public sealed record SystemProbes(ISignatureVerifier Signatures, ISecurityProbe Security, IUpdateStatusProbe? Updates = null, IHardwareInventoryProbe? Hardware = null)
{
    public IUpdateStatusProbe RequiredUpdates =>
        Updates ?? throw new InvalidOperationException("This report requires the update status probe; the engine did not provide it.");

    public IHardwareInventoryProbe RequiredHardware =>
        Hardware ?? throw new InvalidOperationException("This report requires the hardware inventory probe; the engine did not provide it.");
}

/// <param name="Context">Çağıranın salt okuma registry ve dosya sistemi görünümü.</param>
public sealed record ReportEnvironment(AnalysisContext Context, UserFolders User, SystemFolders System, SystemProbes Probes);

/// <summary>Kataloğa kayıtlı salt okuma raporu.</summary>
public interface IReportProvider
{
    ReportDescriptor Descriptor { get; }

    Task<Report> GenerateAsync(ReportEnvironment environment, CancellationToken ct);
}
