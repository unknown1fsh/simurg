using System.Text.Json.Serialization;

namespace SsayCare.Client.Settings;

public enum ThemePreference
{
    System,
    Light,
    Dark,
}

/// <summary>Kullanıcı ayarları (%LOCALAPPDATA%\SsayCare\settings.json). Yalnızca sunum tercihleri; güvenlik kararı içermez.</summary>
public sealed record AppSettings
{
    /// <summary>"" = Windows dilini izle; aksi hâlde "tr" veya "en".</summary>
    public string Language { get; init; } = string.Empty;

    /// <summary>İlk açılıştaki dil sorusu yanıtlandı mı; yanıtlanmadıysa arayüz açılmadan önce sorulur.</summary>
    public bool LanguageChosen { get; init; }

    /// <summary>İlk açılış kurulum sihirbazı (dil, tercihler, hazırlık) tamamlandı mı.</summary>
    public bool SetupCompleted { get; init; }

    public ThemePreference Theme { get; init; } = ThemePreference.System;

    /// <summary>Basit modda Moderate ve üzeri riskli öğeler gizlenir (CLAUDE.md §8).</summary>
    public bool ExpertMode { get; init; }

    public bool StartWithWindows { get; init; }

    public FloatingButtonSettings FloatingButton { get; init; } = new();

    public GameModeSettings GameMode { get; init; } = new();

    public Monitoring.ResourceAlertSettings ResourceAlerts { get; init; } = new();

    /// <summary>Değişiklik koruması (ADR-0024 §6): tray yalnızca açıkken dakikada bir denetler ve yalnızca bildirir.</summary>
    public bool ChangeGuard { get; init; }

    /// <summary>
    /// winget ile güncellenmeyecek paket kimlikleri (CLAUDE.md §6.7), ';' ile ayrılmış. Liste yerine dize: kayıt eşitliği
    /// değerle karşılaştırır (ayar dosyası yeniden okunduğunda sahte "değişti" olayı çıkmaz). winget kimliği ';' içeremez.
    /// </summary>
    public string WingetExcluded { get; init; } = string.Empty;

    [JsonIgnore]
    public IReadOnlyList<string> WingetExclusions => WingetExcluded.Split(';', StringSplitOptions.RemoveEmptyEntries);

    public AppSettings WithWingetExclusions(IEnumerable<string> ids) =>
        this with { WingetExcluded = string.Join(';', ids.Where(static id => !id.Contains(';', StringComparison.Ordinal)).Distinct(StringComparer.OrdinalIgnoreCase)) };
}

/// <summary>Oyun Modu çökme kurtarma durumu: açıkken önceki güç planı burada tutulur.</summary>
public sealed record GameModeSettings
{
    public bool Active { get; init; }

    public Guid? PreviousScheme { get; init; }
}

public sealed record FloatingButtonSettings
{
    public const int MinSize = 48;
    public const int MaxSize = 64;

    public bool Visible { get; init; } = true;

    public int Size { get; init; } = 56;

    /// <summary>Boştayken opaklık (0.3–1.0); fare üzerindeyken her zaman 1.</summary>
    public double IdleOpacity { get; init; } = 0.6;

    public bool SnapToEdge { get; init; } = true;

    public bool PeekAtEdge { get; init; }

    public bool HideInFullScreen { get; init; } = true;

    public ButtonPosition? Position { get; init; }

    public FloatingButtonSettings Normalize() => this with
    {
        Size = Math.Clamp(Size, MinSize, MaxSize),
        IdleOpacity = Math.Clamp(double.IsFinite(IdleOpacity) ? IdleOpacity : 0.6, 0.3, 1.0),
    };
}

/// <summary>
/// Monitör kimliği + çalışma alanına göre göreli konum (0–1). Mutlak piksel saklanmaz: çözünürlük, DPI ya da
/// monitör düzeni değişince buton yine aynı köşeye yakın, görünür bir yere gelir.
/// </summary>
/// <param name="Monitor">Monitör aygıt adı (<c>\\.\DISPLAY2</c>); bulunamazsa birincil monitör kullanılır.</param>
public sealed record ButtonPosition(string Monitor, double RelativeX, double RelativeY)
{
    [JsonIgnore]
    public bool IsValid => double.IsFinite(RelativeX) && double.IsFinite(RelativeY);
}
