namespace SsayCare.Client.Shredding;

/// <summary>
/// Parçalayıcının dosya sistemi erişimi. Denetim ve yazma aynı tanıtıcı üzerinden yapılır: yol denetimden sonra bir
/// bağlantıyla değiştirilse bile yazılan dosya, denetlenen dosyadır (ADR-0019 §7).
/// </summary>
public interface IShredFileSystem
{
    /// <summary>Bağlantı izlenmeden okunan öznitelikler; dosya yoksa null. Bulut yer tutucusunu indirmeden önce bakmak içindir.</summary>
    FileAttributes? GetAttributes(string path);

    /// <summary>Dosyayı paylaşımsız, yeniden ayrıştırma noktası izlenmeden, yazma + silme hakkıyla açar.</summary>
    IShredTarget Open(string path);
}

/// <summary>Açık, paylaşılmayan dosya tanıtıcısı.</summary>
public interface IShredTarget : IDisposable
{
    /// <summary>Tanıtıcının gerçek yolu (bağlantı ve kavşaklar çözülmüş).</summary>
    string FinalPath { get; }

    FileAttributes Attributes { get; }

    uint LinkCount { get; }

    long Length { get; }

    void Write(ReadOnlySpan<byte> data, long offset);

    /// <summary>Önbelleği diske yazar (FlushFileBuffers).</summary>
    void Flush();

    void Truncate();

    /// <summary>Aynı klasörde yeni ada taşır: özgün ad MFT kaydında kalmasın.</summary>
    void Rename(string newName);

    /// <summary>Tanıtıcı kapanınca dosya silinir.</summary>
    void DeleteOnClose();
}

public enum StorageMedia
{
    Unknown,
    Hdd,
    Ssd,
}

/// <summary>Birimin bulunduğu diskin türü (arama gecikmesi var mı).</summary>
public interface IStorageMediaDetector
{
    StorageMedia Detect(string volumeRoot);
}

public enum ShredMethod
{
    /// <summary>Tek geçiş rastgele veri. Modern disklerde yeterlidir (NIST SP 800-88 "Clear").</summary>
    OnePass,

    /// <summary>0x00, 0xFF, rastgele. Eski disk alışkanlığı; tek geçişe göre ölçülebilir kazancı yoktur.</summary>
    ThreePass,
}

public enum ShredRefusal
{
    NotAbsolute,
    NetworkPath,
    NotFound,
    Directory,
    ReparsePoint,
    CloudFile,
    Protected,
    HardLinked,
    NotInPlace,
    ReadOnly,
    InUse,
    AccessDenied,
}

public enum ShredOutcome
{
    Shredded,
    Refused,
    Failed,
    Cancelled,
}

public sealed record ShredFileResult(string Path, ShredOutcome Outcome, ShredRefusal? Refusal = null, string? Error = null);

public sealed record ShredProgress(string Path, int FileIndex, int FileCount, int Pass, int PassCount);
