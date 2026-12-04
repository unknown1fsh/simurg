namespace SsayCare.Platform;

/// <summary>Sabit yollar ve bilinen klasör kimlikleri. Sihirli string'ler yalnızca burada yaşar.</summary>
public static class KnownPaths
{
    /// <summary>Engine verisi: journal, karantina, log. ACL: SYSTEM + Administrators.</summary>
    public static string EngineDataRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Core.AppInfo.DataFolderName);

    public static string JournalDatabase => Path.Combine(EngineDataRoot, "journal.db");

    public static string ChangesetsRoot => Path.Combine(EngineDataRoot, "Changesets");

    public static string SystemQuarantineRoot => Path.Combine(EngineDataRoot, "Quarantine");

    public static string EngineLogs => Path.Combine(EngineDataRoot, "Logs");

    /// <summary>Sistem birimi dışındaki birimlerde karantina klasörü adı (ADR-0008).</summary>
    public const string VolumeQuarantineFolderName = ".SsayCareQuarantine";

    /// <summary>
    /// %SystemRoot% altında, eylemlerin izinli kök olarak beyan edebileceği tek alt klasörler.
    /// Prefetch bilinçli olarak yok (temizlenmesi açılışı yavaşlatır).
    /// </summary>
    public static IReadOnlyList<string> SystemRootCleanableSubfolders { get; } =
    [
        "Temp",
        "Logs",
        "Minidump",
        "SoftwareDistribution\\Download",
    ];

    /// <summary>%SystemRoot% altında istisnasız korunan alt ağaçlar.</summary>
    public static IReadOnlyList<string> SystemRootProtectedSubfolders { get; } =
    [
        "System32",
        "SysWOW64",
        "SysArm32",
        "WinSxS",
        "servicing",
        "Boot",
    ];

    /// <summary>Her birim kökünde korunan girdiler.</summary>
    public static IReadOnlyList<string> VolumeRootProtectedNames { get; } =
    [
        "System Volume Information",
        "$Recycle.Bin",
        "$WinREAgent",
        "$Windows.~BT",
        "$Windows.~WS",
        "Recovery",
        "Boot",
        "EFI",
        "bootmgr",
        "BOOTNXT",
        "pagefile.sys",
        "hiberfil.sys",
        "swapfile.sys",
        "DumpStack.log.tmp",
        "Windows.old",
        VolumeQuarantineFolderName,
    ];

    /// <summary>Kullanıcı belgelerini içeren bilinen klasörler (FOLDERID_*).</summary>
    public static IReadOnlyList<Guid> ProtectedUserKnownFolders { get; } =
    [
        new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"), // Desktop
        new("FDD39AD0-238F-46AF-ADB4-6C85480369C7"), // Documents
        new("33E28130-4E1E-4676-835A-98395C3BC3BB"), // Pictures
        new("4BD8D571-6D19-48D3-BE97-422220080E43"), // Music
        new("18989B1D-99B5-455B-841C-AB7C74E4DDFC"), // Videos
        new("374DE290-123F-4565-9164-39C4925E467B"), // Downloads
        new("1777F761-68AD-4D8A-87BD-30B759FA33DD"), // Favorites
        new("4C5C32FF-BB9D-43B0-B5B4-2D72E54EAAA4"), // SavedGames
        new("56784854-C6CB-462B-8169-88E350ACB882"), // Contacts
    ];
}
