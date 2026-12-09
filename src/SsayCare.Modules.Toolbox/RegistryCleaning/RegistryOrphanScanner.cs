using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Inventory;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;

namespace SsayCare.Modules.Toolbox.RegistryCleaning;

internal enum OrphanKind
{
    AppPath,
    Uninstall,
    OpenWith,
    MuiCache,
}

/// <param name="ValueName"><c>null</c> ise anahtarın tamamı, değilse yalnızca bu değer silinir.</param>
/// <param name="MissingFile">Kanıt: kaydın gösterdiği ve diskte olmayan dosya.</param>
internal sealed record RegistryOrphan(OrphanKind Kind, RegistryKeyPath Key, string? ValueName, string Name, string MissingFile)
{
    public string Location => ValueName is null ? Key.ToString() : new RegistryValuePath(Key, ValueName).ToString();
}

/// <summary>
/// Doğrulanabilir yetim registry kayıtları (CLAUDE.md §6.3, ADR-0024 §2). Her aday, gösterdiği dosyanın <b>kesin</b> yokluğuyla
/// kanıtlanır; emin olunamayan (çözülemeyen komut, erişilemeyen klasör, başka sürücü, Windows klasörü) kayıt listelenmez.
/// COM/CLSID/TypeLib, paylaşılan DLL ve uzantı "temizliği" bilinçli olarak yoktur.
/// </summary>
internal static class RegistryOrphanScanner
{
    private const string AppPaths = @"Software\Microsoft\Windows\CurrentVersion\App Paths";
    private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Applications = @"Software\Classes\Applications";
    private const string MuiCache = @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache";
    private static readonly string[] MuiSuffixes = [".FriendlyAppName", ".ApplicationCompany"];

    public static IEnumerable<RegistryOrphan> Find(ActionScope scope, AnalysisContext context, UserFolders user, SystemFolders system, CancellationToken ct)
    {
        var root = scope == ActionScope.CurrentUser ? RegistryRoot.CurrentUser : RegistryRoot.LocalMachine;
        string? Missing(string? command) =>
            command is not null && CommandLineParser.ExecutablePath(command, user, system) is { } exe && IsCertainlyMissing(context.FileSystem, exe, system) ? exe : null;

        var appPaths = new RegistryKeyPath(root, AppPaths);
        foreach (var name in context.Registry.GetSubKeyNames(appPaths))
        {
            ct.ThrowIfCancellationRequested();
            var key = appPaths.Child(name);
            if (Missing(Text(context.Registry, key, string.Empty)) is { } exe)
            {
                yield return new RegistryOrphan(OrphanKind.AppPath, key, null, name, exe);
            }
        }

        // Kaldırıcı yoksa bile kurulum klasörü duruyorsa program kullanılıyor olabilir: kayıt korunur. MSI kayıtları
        // Windows Installer'ındır ve hiç önerilmez.
        var uninstall = new RegistryKeyPath(root, Uninstall);
        foreach (var name in context.Registry.GetSubKeyNames(uninstall))
        {
            ct.ThrowIfCancellationRequested();
            var key = uninstall.Child(name);
            if (Text(context.Registry, key, "DisplayName") is not { Length: > 0 } display
                || context.Registry.GetValue(new RegistryValuePath(key, "WindowsInstaller")) is not null
                || Missing(Text(context.Registry, key, "UninstallString")) is not { } exe)
            {
                continue;
            }

            var location = Text(context.Registry, key, "InstallLocation")?.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(location) || IsCertainlyMissing(context.FileSystem, location.TrimEnd('\\'), system))
            {
                yield return new RegistryOrphan(OrphanKind.Uninstall, key, null, display, exe);
            }
        }

        var applications = new RegistryKeyPath(root, Applications);
        foreach (var name in context.Registry.GetSubKeyNames(applications))
        {
            ct.ThrowIfCancellationRequested();
            var key = applications.Child(name);
            if (Missing(Text(context.Registry, key.Child("shell").Child("open").Child("command"), string.Empty)) is { } exe)
            {
                yield return new RegistryOrphan(OrphanKind.OpenWith, key, null, name, exe);
            }
        }

        if (scope != ActionScope.CurrentUser)
        {
            yield break;
        }

        var mui = new RegistryKeyPath(root, MuiCache);
        foreach (var name in context.Registry.GetValueNames(mui))
        {
            ct.ThrowIfCancellationRequested();
            var suffix = MuiSuffixes.FirstOrDefault(s => name.EndsWith(s, StringComparison.OrdinalIgnoreCase));
            if (suffix is not null && name[..^suffix.Length] is var exe && IsCertainlyMissing(context.FileSystem, exe, system))
            {
                yield return new RegistryOrphan(OrphanKind.MuiCache, mui, name, Path.GetFileName(exe), exe);
            }
        }
    }

    /// <summary>
    /// Yalnızca sistem sürücüsü: çıkarılmış bir diskteki program "silinmiş" görünmemeli. Windows klasörü hariç (WOW64
    /// yönlendirmesi). Var olan en yakın üst klasör listelenebilmelidir; erişim reddi de "dosya yok" gibi görünür.
    /// </summary>
    internal static bool IsCertainlyMissing(IReadOnlyFileSystem fileSystem, string path, SystemFolders system)
    {
        if (path.Length < 4 || path.Contains('%', StringComparison.Ordinal) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathFullyQualified(path)
            || !string.Equals(Path.GetPathRoot(path), Path.GetPathRoot(system.Windows), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var full = Path.GetFullPath(path);
        if (full.StartsWith(system.Windows + "\\", StringComparison.OrdinalIgnoreCase) || fileSystem.GetEntry(full) is not null)
        {
            return false;
        }

        var parent = Path.GetDirectoryName(full);
        while (parent is not null && fileSystem.GetEntry(parent) is null)
        {
            parent = Path.GetDirectoryName(parent);
        }

        return parent is not null && fileSystem.EnumerateEntries(parent).Any();
    }

    private static string? Text(IReadOnlyRegistry registry, RegistryKeyPath key, string name) =>
        registry.GetValue(new RegistryValuePath(key, name)) is { Type: RegistryValueType.Sz or RegistryValueType.ExpandSz } value
            ? Encoding.Unicode.GetString(value.Span).TrimEnd('\0')
            : null;
}
