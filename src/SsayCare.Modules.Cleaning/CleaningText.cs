namespace SsayCare.Modules.Cleaning;

/// <summary>Sunum katmanındaki .resx anahtarları. Engine dil bağımsızdır.</summary>
internal static class CleaningText
{
    public const string ExclusionsUnreadable = "cleaning.warning.exclusions-unreadable";
    public const string ProcessRunning = "cleaning.warning.process-running";
    public const string FileCount = "cleaning.evidence.file-count";
    public const string StillPresent = "cleaning.verify.still-present";

    /// <summary>Argümanlar: silinen, karantinaya alınan, kullanımda, değişmiş/atlanan, başarısız.</summary>
    public const string ResultSummary = "cleaning.result.summary";

    public static string Title(string id) => id + ".title";

    public static string Description(string id) => id + ".description";

    public static string Finding(string key) => "cleaning.finding." + key;

    public static string Why(string key) => "cleaning.why." + key;
}
