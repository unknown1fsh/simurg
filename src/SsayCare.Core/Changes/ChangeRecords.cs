using System.Text.Json.Serialization;
using SsayCare.Core.Actions;
using SsayCare.Core.Registry;

namespace SsayCare.Core.Changes;

/// <summary>
/// Journal'a yazılan atomik değişiklik. Kapalı tip listesi: yeni bir değişiklik türü hem buraya hem
/// geri alma uygulayıcısına eklenmeden kullanılamaz.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$kind")]
[JsonDerivedType(typeof(FileDeleted), "file.deleted")]
[JsonDerivedType(typeof(FileQuarantined), "file.quarantined")]
[JsonDerivedType(typeof(RegistryValueSet), "registry.value-set")]
[JsonDerivedType(typeof(RegistryValueDeleted), "registry.value-deleted")]
[JsonDerivedType(typeof(RegistryKeyDeleted), "registry.key-deleted")]
[JsonDerivedType(typeof(RegistryKeyCreated), "registry.key-created")]
[JsonDerivedType(typeof(ServiceStartTypeChanged), "service.start-type")]
[JsonDerivedType(typeof(ScheduledTaskStateChanged), "task.state")]
[JsonDerivedType(typeof(RestorePointCreated), "restore-point.created")]
[JsonDerivedType(typeof(MaintenanceRun), "maintenance.run")]
public abstract record ChangeRecord
{
    [JsonIgnore]
    public abstract Reversibility Reversibility { get; }

    /// <summary>Sistemde değişiklik yapmayan, yalnızca kayıt amaçlı girdi.</summary>
    [JsonIgnore]
    public virtual bool IsInformational => false;

    /// <summary>İnsan okunur hedef (UI ve log için).</summary>
    [JsonIgnore]
    public abstract string Target { get; }
}

/// <summary>Doğrudan silme; yalnızca <see cref="RiskLevel.Safe"/> kategoriler için.</summary>
public sealed record FileDeleted(string Path, long Size) : ChangeRecord
{
    public override Reversibility Reversibility => Reversibility.Irreversible;

    public override string Target => Path;
}

/// <summary>Bütünlük verisi (SHA-256, öznitelikler) taşıma sonrasında karantina manifestine yazılır.</summary>
public sealed record FileQuarantined(string OriginalPath, string QuarantinePath, long Size) : ChangeRecord
{
    public override Reversibility Reversibility => Reversibility.ReversibleViaQuarantine;

    public override string Target => OriginalPath;
}

/// <param name="Before">Değişiklikten önceki değer; <c>null</c> ise değer yoktu (geri alma = sil).</param>
public sealed record RegistryValueSet(RegistryValuePath Path, RegistryValue? Before, RegistryValue After) : ChangeRecord
{
    public override Reversibility Reversibility => Reversibility.FullyReversible;

    public override string Target => Path.ToString();
}

public sealed record RegistryValueDeleted(RegistryValuePath Path, RegistryValue Before) : ChangeRecord
{
    public override Reversibility Reversibility => Reversibility.FullyReversible;

    public override string Target => Path.ToString();
}

/// <param name="SnapshotFile">Changeset klasörüne göre yapılandırılmış anlık görüntü dosyası.</param>
/// <param name="AuditRegFile">İnsan okunur .reg denetim kopyası.</param>
public sealed record RegistryKeyDeleted(RegistryKeyPath Key, string SnapshotFile, string AuditRegFile) : ChangeRecord
{
    public override Reversibility Reversibility => Reversibility.FullyReversible;

    public override string Target => Key.ToString();
}

public sealed record ServiceStartTypeChanged(string ServiceName, ServiceStartType Before, ServiceStartType After) : ChangeRecord
{
    public override Reversibility Reversibility => Reversibility.FullyReversible;

    public override string Target => ServiceName;
}

public sealed record ScheduledTaskStateChanged(string TaskPath, bool EnabledBefore, bool EnabledAfter) : ChangeRecord
{
    public override Reversibility Reversibility => Reversibility.FullyReversible;

    public override string Target => TaskPath;
}

public sealed record RestorePointCreated(long SequenceNumber, string Description) : ChangeRecord
{
    public override Reversibility Reversibility => Reversibility.FullyReversible;

    public override bool IsInformational => true;

    public override string Target => $"RestorePoint #{SequenceNumber}";
}

/// <summary>
/// Windows'un kendi bakım aracıyla yapılan, yapılandırma değiştirmeyen iş (ör. birim optimizasyonu). Geri alınacak
/// durum yoktur; denetim için kaydedilir.
/// </summary>
public sealed record MaintenanceRun(string Operation, string Subject) : ChangeRecord
{
    public override Reversibility Reversibility => Reversibility.FullyReversible;

    public override bool IsInformational => true;

    public override string Target => $"{Operation}: {Subject}";
}

/// <summary>
/// Uygulama sırasında oluşturulan en üst anahtar. Geri almada, altında hiçbir değer kalmamışsa ağaç silinir; değer varsa
/// (başkası yazmışsa) dokunulmaz. Böylece veri kaybı olmadan anahtar varlığına bağlı ayarlar da geri döner.
/// </summary>
public sealed record RegistryKeyCreated(RegistryKeyPath Key) : ChangeRecord
{
    public override Reversibility Reversibility => Reversibility.FullyReversible;

    public override string Target => Key.ToString();
}
