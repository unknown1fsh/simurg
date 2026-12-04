using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;

namespace SsayCare.Core.Inventory;

public enum StartupSource
{
    Run,
    Run32,
    StartupFolder,
}

/// <param name="Location">Girdinin kendisi: registry değeri ya da kısayol dosyası.</param>
/// <param name="Command">Run girdisinin komut satırı; klasör kısayollarında <c>null</c>.</param>
/// <param name="Executable">Komuttan çıkarılan dosya yolu; çözülemezse <c>null</c>. Kısayol hedefi çözülmez (COM gerekir).</param>
/// <param name="Approval">Windows'un <c>StartupApproved</c> değeri (Görev Yöneticisi ile aynı mekanizma).</param>
public sealed record StartupEntry(
    string Name,
    StartupSource Source,
    string Location,
    string? Command,
    string? Executable,
    RegistryValuePath Approval,
    RegistryValue? ApprovalValue)
{
    public bool IsDisabled => StartupInventory.IsDisabled(ApprovalValue);
}

/// <summary>
/// Başlangıç öğelerinin salt okuma listesi (ADR-0018, ADR-0019): <c>Run</c> (HKCU / HKLM / HKLM\WOW6432Node) ve
/// Başlangıç klasörleri. Başlangıç Yöneticisi ve güvenlik denetimi aynı listeyi görür.
/// </summary>
/// <remarks>
/// StartupApproved değeri 12 bayttır: ilk bayt durum (çift = açık, tek = kapalı; Windows 0x02/0x03 yazar), ardından
/// devre dışı bırakılma zamanı (FILETIME). Değer yoksa öğe açıktır.
/// VARSAYIM: HKLM Run/Run32 için onay değerleri HKLM'deki StartupApproved altında tutulur (Görev Yöneticisi davranışı).
/// DOĞRULA: Sandbox'ta Görev Yöneticisi ile devre dışı bırakılan HKLM öğesinin yazdığı anahtar.
/// </remarks>
public static class StartupInventory
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Wow64RunKey = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    public static IReadOnlyList<StartupEntry> Read(IReadOnlyRegistry registry, IReadOnlyFileSystem fileSystem, ActionScope scope, UserFolders user, SystemFolders system)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(system);
        var root = scope == ActionScope.CurrentUser ? RegistryRoot.CurrentUser : RegistryRoot.LocalMachine;
        var approved = new RegistryKeyPath(root, ApprovedRoot);
        var entries = new List<StartupEntry>();

        entries.AddRange(RunEntries(registry, new RegistryKeyPath(root, RunKey), approved.Child("Run"), StartupSource.Run, user, system));
        if (scope == ActionScope.Machine)
        {
            entries.AddRange(RunEntries(registry, new RegistryKeyPath(root, Wow64RunKey), approved.Child("Run32"), StartupSource.Run32, user, system));
        }

        var folder = scope == ActionScope.CurrentUser
            ? Path.Combine(user.RoamingAppData, @"Microsoft\Windows\Start Menu\Programs\Startup")
            : Path.Combine(system.ProgramData, @"Microsoft\Windows\Start Menu\Programs\StartUp");
        entries.AddRange(FolderEntries(registry, fileSystem, folder, approved.Child("StartupFolder")));
        return entries;
    }

    public static bool IsDisabled(RegistryValue? approval) =>
        approval is { Type: RegistryValueType.Binary } v && v.Span.Length > 0 && (v.Span[0] & 1) == 1;

    private static IEnumerable<StartupEntry> RunEntries(IReadOnlyRegistry registry, RegistryKeyPath run, RegistryKeyPath approved, StartupSource source, UserFolders user, SystemFolders system)
    {
        foreach (var name in registry.GetValueNames(run))
        {
            var location = new RegistryValuePath(run, name);
            if (name.Length == 0 || registry.GetValue(location) is not { Type: RegistryValueType.Sz or RegistryValueType.ExpandSz } value)
            {
                continue;
            }

            var command = Encoding.Unicode.GetString(value.Span).TrimEnd('\0');
            var approval = new RegistryValuePath(approved, name);
            yield return new StartupEntry(name, source, location.ToString(), command, CommandLineParser.ExecutablePath(command, user, system), approval, registry.GetValue(approval));
        }
    }

    private static IEnumerable<StartupEntry> FolderEntries(IReadOnlyRegistry registry, IReadOnlyFileSystem fileSystem, string folder, RegistryKeyPath approved)
    {
        foreach (var entry in fileSystem.EnumerateEntries(folder))
        {
            var name = Path.GetFileName(entry.FullPath);
            if (entry.IsDirectory || entry.IsReparsePoint || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var approval = new RegistryValuePath(approved, name);
            yield return new StartupEntry(name, StartupSource.StartupFolder, entry.FullPath, null, null, approval, registry.GetValue(approval));
        }
    }
}
