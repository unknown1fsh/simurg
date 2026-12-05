using System.Globalization;
using Microsoft.Win32;

namespace SsayCare.Client.Setup;

/// <summary>Kaldırma için çalıştırılacak program. Bağımsız değişkenler sabittir; kayıt defterinden yalnızca yol alınır.</summary>
public sealed record UninstallCommand(string FileName, string Arguments);

/// <summary>Uygulamalar listesindeki bir kaldırma girdisi (yalnızca gereken alanlar).</summary>
public sealed record UninstallEntry(IReadOnlyList<string> BundleUpgradeCodes, string? UninstallString);

/// <summary>
/// Kurulum klasöründeki <c>Uninstall.exe</c> için kaldırma komutu (ADR-0022 §7). Tercih sırası:
/// 1. Setup.exe (Burn) kaydı: Uygulamalar listesinin kullandığı kaldırıcının aynısı; paket önbelleğindeki kurulum
///    programı <c>/uninstall</c> ile çalışır. Böylece paket kaydı ile MSI birlikte, eksiksiz kaldırılır.
/// 2. MSI doğrudan kurulduysa: <c>msiexec /x {ÜrünKodu}</c> (ürün kodu kurulumda HKLM'ye yazılır).
/// Yükseltilmiş çalışacak yol yalnızca yöneticinin yazabildiği paket önbelleğinin altındaysa kabul edilir.
/// </summary>
public static class UninstallCommandResolver
{
    /// <summary>installer/bundle/Bundle.wxs UpgradeCode.</summary>
    public const string BundleUpgradeCode = "{8684F058-2D65-4997-925B-6B09ADB505F3}";

    /// <summary>installer/Package.wxs: kurulumda ürün kodunun yazıldığı anahtar.</summary>
    public const string ProductKey = @"SOFTWARE\SSAY\Simurg";
    public const string ProductCodeValue = "ProductCode";

    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public static UninstallCommand? Resolve(
        IEnumerable<UninstallEntry> entries, string? msiProductCode, string packageCacheRoot, string systemDirectory)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentException.ThrowIfNullOrEmpty(packageCacheRoot);
        ArgumentException.ThrowIfNullOrEmpty(systemDirectory);

        foreach (var entry in entries)
        {
            if (entry.BundleUpgradeCodes.Any(static c => string.Equals(c, BundleUpgradeCode, StringComparison.OrdinalIgnoreCase))
                && ExecutableOf(entry.UninstallString) is { } exe
                && IsUnder(exe, packageCacheRoot))
            {
                return new UninstallCommand(exe, "/uninstall");
            }
        }

        return Guid.TryParse(msiProductCode, out var productCode)
            ? new UninstallCommand(Path.Combine(systemDirectory, "msiexec.exe"), "/x " + productCode.ToString("B", CultureInfo.InvariantCulture).ToUpperInvariant())
            : null;
    }

    /// <summary>Bu bilgisayarın kayıtları (64 ve 32 bit görünüm; Burn kendi mimarisinin görünümüne yazar).</summary>
    public static UninstallCommand? ForThisPc()
    {
        var entries = new List<UninstallEntry>();
        string? productCode = null;
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            entries.AddRange(ReadEntries(root));
            using var product = root.OpenSubKey(ProductKey);
            productCode ??= product?.GetValue(ProductCodeValue) as string;
        }

        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        return Resolve(entries, productCode, Path.Combine(programData, "Package Cache"), Environment.SystemDirectory);
    }

    /// <summary><c>"C:\…\Simurg-Setup.exe" /uninstall</c> → tırnak içindeki tam yol; tırnaksız ya da göreli yol kabul edilmez.</summary>
    internal static string? ExecutableOf(string? uninstallString)
    {
        if (string.IsNullOrWhiteSpace(uninstallString) || uninstallString[0] != '"')
        {
            return null;
        }

        var end = uninstallString.IndexOf('"', 1);
        if (end <= 1)
        {
            return null;
        }

        var path = uninstallString[1..end];
        return Path.IsPathFullyQualified(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    private static bool IsUnder(string path, string root)
    {
        var full = Path.GetFullPath(path);
        var prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<UninstallEntry> ReadEntries(RegistryKey root)
    {
        using var uninstall = root.OpenSubKey(UninstallKey);
        if (uninstall is null)
        {
            yield break;
        }

        foreach (var name in uninstall.GetSubKeyNames())
        {
            using var key = uninstall.OpenSubKey(name);
            var codes = key?.GetValue("BundleUpgradeCode") switch
            {
                string[] many => many,
                string one => [one],
                _ => [],
            };
            if (codes.Length > 0)
            {
                yield return new UninstallEntry(codes, key?.GetValue("UninstallString") as string);
            }
        }
    }
}
