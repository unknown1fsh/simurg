using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;

namespace SsayCare.Core.Inventory;

public enum ProgramScope
{
    /// <summary>HKLM, 64-bit görünüm.</summary>
    Machine,

    /// <summary>HKLM\SOFTWARE\WOW6432Node: 32-bit programlar.</summary>
    Machine32,

    /// <summary>HKCU: yalnızca bu kullanıcıya kurulu.</summary>
    User,
}

/// <summary>"Programlar ve Özellikler" listesindeki bir program.</summary>
/// <param name="KeyName">Uninstall altındaki anahtar adı; MSI ürünlerinde ürün kodudur.</param>
/// <param name="IsMsi"><c>WindowsInstaller = 1</c>.</param>
public sealed record InstalledProgram(
    string KeyName,
    ProgramScope Scope,
    string DisplayName,
    string? Publisher,
    string? DisplayVersion,
    string? InstallLocation,
    string? UninstallString,
    string? QuietUninstallString,
    bool IsMsi,
    long? EstimatedSizeBytes,
    DateOnly? InstallDate)
{
    /// <summary>MSI ürün kodu (<c>{GUID}</c>); MSI değilse ya da anahtar adı GUID değilse <c>null</c>.</summary>
    public string? ProductCode =>
        IsMsi && KeyName.Length == 38 && KeyName[0] == '{' && Guid.TryParseExact(KeyName, "B", out var code)
            ? code.ToString("B", CultureInfo.InvariantCulture).ToUpperInvariant()
            : null;

    public RegistryKeyPath Key => UninstallInventory.KeyFor(Scope, KeyName);
}

/// <summary>
/// Kurulu programlar (ADR-0020 §4). Salt okumadır. Sistem bileşenleri (<c>SystemComponent = 1</c>), başka bir ürünün
/// güncellemeleri (<c>ParentKeyName</c>, <c>ReleaseType</c>) ve kaldırma yolu olmayan girdiler listelenmez —
/// Windows'un "Programlar ve Özellikler" listesiyle aynı kural.
/// </summary>
public static class UninstallInventory
{
    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Uninstall32Path = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly string[] UpdateReleaseTypes = ["Update", "Hotfix", "Security Update", "Update Rollup"];

    public static RegistryKeyPath KeyFor(ProgramScope scope, string keyName) => scope switch
    {
        ProgramScope.Machine => new RegistryKeyPath(RegistryRoot.LocalMachine, UninstallPath + "\\" + keyName),
        ProgramScope.Machine32 => new RegistryKeyPath(RegistryRoot.LocalMachine, Uninstall32Path + "\\" + keyName),
        _ => new RegistryKeyPath(RegistryRoot.CurrentUser, UninstallPath + "\\" + keyName),
    };

    public static IReadOnlyList<InstalledProgram> Read(IReadOnlyRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        var programs = new List<InstalledProgram>();
        foreach (var (scope, root) in new[]
        {
            (ProgramScope.Machine, new RegistryKeyPath(RegistryRoot.LocalMachine, UninstallPath)),
            (ProgramScope.Machine32, new RegistryKeyPath(RegistryRoot.LocalMachine, Uninstall32Path)),
            (ProgramScope.User, new RegistryKeyPath(RegistryRoot.CurrentUser, UninstallPath)),
        })
        {
            foreach (var name in registry.GetSubKeyNames(root))
            {
                if (Read(registry, scope, name) is { } program)
                {
                    programs.Add(program);
                }
            }
        }

        return [.. programs.OrderBy(static p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static InstalledProgram? Read(IReadOnlyRegistry registry, ProgramScope scope, string name)
    {
        var key = KeyFor(scope, name);
        var displayName = String(registry, key, "DisplayName");
        if (string.IsNullOrWhiteSpace(displayName)
            || DWord(registry, key, "SystemComponent") == 1
            || String(registry, key, "ParentKeyName") is { Length: > 0 }
            || String(registry, key, "ReleaseType") is { } release && UpdateReleaseTypes.Contains(release, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        var isMsi = DWord(registry, key, "WindowsInstaller") == 1;
        var uninstall = String(registry, key, "UninstallString");
        if (!isMsi && string.IsNullOrWhiteSpace(uninstall))
        {
            return null;
        }

        return new InstalledProgram(
            name,
            scope,
            displayName.Trim(),
            String(registry, key, "Publisher")?.Trim(),
            String(registry, key, "DisplayVersion")?.Trim(),
            NullIfEmpty(String(registry, key, "InstallLocation")?.Trim().Trim('"')),
            NullIfEmpty(uninstall),
            NullIfEmpty(String(registry, key, "QuietUninstallString")),
            isMsi,
            DWord(registry, key, "EstimatedSize") is { } kb ? kb * 1024L : null,
            Date(String(registry, key, "InstallDate")));
    }

    private static string? String(IReadOnlyRegistry registry, RegistryKeyPath key, string name) =>
        registry.GetValue(new RegistryValuePath(key, name)) is { Type: RegistryValueType.Sz or RegistryValueType.ExpandSz } value
            ? Encoding.Unicode.GetString(value.Span).TrimEnd('\0')
            : null;

    private static uint? DWord(IReadOnlyRegistry registry, RegistryKeyPath key, string name) =>
        registry.GetValue(new RegistryValuePath(key, name)) is { Type: RegistryValueType.DWord } value && value.Span.Length >= 4
            ? BinaryPrimitives.ReadUInt32LittleEndian(value.Span)
            : null;

    private static DateOnly? Date(string? yyyymmdd) =>
        DateOnly.TryParseExact(yyyymmdd, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
