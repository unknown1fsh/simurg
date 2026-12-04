using SsayCare.Core.Actions;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Registry;

namespace SsayCare.Modules.Optimization.Tweaks;

/// <param name="Key">Kararlı kimlik; bulgu kimliği ve metin anahtarı buradan türer.</param>
/// <param name="Values">Uygulanacak değerler. Hepsi zaten hedef değerdeyse ayar "uygulanmış" sayılır ve bulgu üretilmez.</param>
/// <param name="AppliesOnlyIfPresent">
/// Değer yoksa bulgu üretilmez. Windows'un yalnızca destekleyen donanımda yazdığı ayarlar için (ör. HAGS):
/// değerin yokluğu "desteklenmiyor" demektir ve yazmak etkisiz olur.
/// </param>
internal sealed record TweakDefinition(
    string Key,
    ActionScope Scope,
    OsRequirement Compatibility,
    IReadOnlyList<(RegistryValuePath Path, RegistryValue Value)> Values,
    bool AppliesOnlyIfPresent = false);

/// <summary>
/// Sistem ayarları kataloğu (ADR-0018). Tercih sırası: belgelenmiş Group Policy anahtarı, yoksa Ayarlar uygulamasının
/// kendi yazdığı kullanıcı değeri. Placebo ya da yarım uygulanan ayarlar katalogda yoktur (gerekçeler ADR'de).
/// Güvenlik ayarlarına (Defender/Firewall/UAC/SmartScreen/WU) dokunan hiçbir girdi yoktur; yazma politikası da bunu engeller.
/// </summary>
internal static class TweakCatalog
{
    private const string ContentDelivery = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";

    private static readonly OsRequirement Windows11 = new(OsInfo.Windows11FirstBuild, null, EditionSet.All, ArchitectureSet.All);

    public static IReadOnlyList<TweakDefinition> All { get; } =
    [
        // Policy: "Turn off display of recent search entries in the File Explorer search box" — Windows 10 2004+ ve 11'de
        // Başlat/arama kutusundaki Bing web sonuçlarını da kapatır.
        new(
            "web-search",
            ActionScope.CurrentUser,
            OsRequirement.Windows10V22H2OrLater,
            [(User(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions"), RegistryValue.FromDWord(1))]),

        // Ayarlar > Kişiselleştirme > Başlat "öneriler", "ipuçları ve öneriler", Ayarlar'daki önerilen içerik.
        new(
            "suggestions",
            ActionScope.CurrentUser,
            OsRequirement.Windows10V22H2OrLater,
            [
                (User(ContentDelivery, "SubscribedContent-338388Enabled"), RegistryValue.FromDWord(0)),
                (User(ContentDelivery, "SubscribedContent-338389Enabled"), RegistryValue.FromDWord(0)),
                (User(ContentDelivery, "SubscribedContent-338393Enabled"), RegistryValue.FromDWord(0)),
                (User(ContentDelivery, "SubscribedContent-353694Enabled"), RegistryValue.FromDWord(0)),
                (User(ContentDelivery, "SubscribedContent-353696Enabled"), RegistryValue.FromDWord(0)),
                (User(ContentDelivery, "SystemPaneSuggestionsEnabled"), RegistryValue.FromDWord(0)),
            ]),

        // Policy: "Turn off Windows Copilot". 24H2'de Copilot ayrı bir uygulamadır ve bu politika etkisizdir; bu yüzden üst sınır 23H2.
        new(
            "copilot",
            ActionScope.CurrentUser,
            new OsRequirement(22621, 22631, EditionSet.All, ArchitectureSet.All),
            [(User(@"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot"), RegistryValue.FromDWord(1))]),

        // Ayarlar > Oyun > Oyun Modu. Varsayılan açıktır; yalnızca kapatılmışsa bulgu olur.
        new(
            "game-mode",
            ActionScope.CurrentUser,
            OsRequirement.Windows10V22H2OrLater,
            [(User(@"Software\Microsoft\GameBar", "AutoGameModeEnabled"), RegistryValue.FromDWord(1))],
            AppliesOnlyIfPresent: true),

        // Windows 11 klasik bağlam menüsü: bu CLSID'nin kullanıcı başına boş InprocServer32 ile geçersiz kılınması.
        // Registry yazma politikasındaki tek COM istisnasıdır. Etkisi Explorer yeniden başlatılınca görülür.
        new(
            "classic-context-menu",
            ActionScope.CurrentUser,
            Windows11,
            [(User(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", string.Empty), RegistryValue.FromString(string.Empty))]),

        // Policy: "Turn off saving snapshots for use with Recall" (WindowsAI). 24H2 (26100) ve sonrası.
        new(
            "recall",
            ActionScope.Machine,
            new OsRequirement(26100, null, EditionSet.All, ArchitectureSet.All),
            [(Machine(@"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis"), RegistryValue.FromDWord(1))]),

        // Policy: "Allow widgets" (Dsh). 24H2'de TaskbarDa kullanıcı değeri UCPD ile korunduğu için politika kullanılır.
        new(
            "widgets",
            ActionScope.Machine,
            Windows11,
            [(Machine(@"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests"), RegistryValue.FromDWord(0))]),

        // Policy: "Turn off Microsoft consumer experiences". Belgelere göre yalnızca Enterprise/Education'da uygulanır.
        new(
            "consumer-features",
            ActionScope.Machine,
            new OsRequirement(19045, null, EditionSet.Enterprise | EditionSet.Education, ArchitectureSet.All),
            [(Machine(@"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures"), RegistryValue.FromDWord(1))]),
    ];

    /// <summary>
    /// Donanım hızlandırmalı GPU zamanlaması (HAGS). Ayrı eylemdir: yeniden başlatma gerektirir. Windows değeri yalnızca
    /// destekleyen GPU/sürücüde yazar (1 = kapalı, 2 = açık); değer yoksa bulgu yoktur.
    /// </summary>
    public static TweakDefinition GpuScheduling { get; } = new(
        "gpu-scheduling",
        ActionScope.Machine,
        OsRequirement.Windows10V22H2OrLater,
        [(Machine(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode"), RegistryValue.FromDWord(2))],
        AppliesOnlyIfPresent: true);

    private static RegistryValuePath User(string key, string name) => new(new RegistryKeyPath(RegistryRoot.CurrentUser, key), name);

    private static RegistryValuePath Machine(string key, string name) => new(new RegistryKeyPath(RegistryRoot.LocalMachine, key), name);
}
