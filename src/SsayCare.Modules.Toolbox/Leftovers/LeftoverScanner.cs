using System.Buffers.Binary;
using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Inventory;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;

namespace SsayCare.Modules.Toolbox.Leftovers;

internal enum LeftoverKind
{
    Folder,
    RegistryKey,
}

/// <param name="Location">Klasör yolu ya da registry anahtarının metni.</param>
/// <param name="Name">Eşleştirmede kullanılan ad (klasör adı ya da ürün anahtarı).</param>
/// <param name="Vendor">Registry'de üst (yayıncı) anahtarın adı; klasörde üst klasör yalnızca LocalAppData\Programs için yoktur.</param>
internal sealed record LeftoverCandidate(LeftoverKind Kind, string Location, string Name, string? Vendor, RegistryKeyPath? Key = null)
{
    /// <summary>İpucuyla eşleşme puanı: 2 = tam ad, 1 = içerme, 0 = yok.</summary>
    public int Match(string? hint)
    {
        if (hint is null)
        {
            return 0;
        }

        var normalizedHint = LeftoverScanner.Normalize(hint);
        var name = LeftoverScanner.Normalize(Name);
        if (name.Length == 0 || normalizedHint.Length == 0)
        {
            return 0;
        }

        if (name == normalizedHint)
        {
            return 2;
        }

        return name.Length >= LeftoverScanner.MinNameLength && (normalizedHint.Contains(name, StringComparison.Ordinal) || name.Contains(normalizedHint, StringComparison.Ordinal)) ? 1 : 0;
    }
}

/// <summary>
/// Artık adayları (ADR-0020 §4). Engine adayları kendi bulur; istemcinin ipucu yalnızca sıralar. Bir aday, kurulu bir
/// programın, servisin, başlangıç girdisinin ya da çalışan bir sürecin yolu onun altındaysa veya adı kurulu bir programın
/// adı/yayıncısıyla eşleşiyorsa artık sayılmaz. Windows'un, Microsoft'un ve paylaşılan bileşenlerin konumları hiç taranmaz.
/// </summary>
internal static class LeftoverScanner
{
    internal const int MinNameLength = 4;

    /// <summary>Bu adlarla (önek) başlayan klasör ve anahtarlar Windows, sürücü ya da paylaşılan bileşen verisidir.</summary>
    private static readonly string[] ProtectedPrefixes =
    [
        "Microsoft", "Windows", "Common Files", "WindowsApps", "ModifiableWindowsApps", "Internet Explorer", "Reference Assemblies",
        "dotnet", "MSBuild", "IIS", "Package Cache", "Packages", "Temp", "Programs", "Classes", "Policies", "Clients",
        "RegisteredApplications", "ODBC", "WOW6432Node", "Wow6432Node", "Intel", "NVIDIA", "AMD", "Realtek", "Synaptics", "Dell", "HP",
        "Lenovo", "Uninstall Information", "Application Data", "History", "Temporary Internet Files", "VirtualStore",
        "CrashDumps", "D3DSCache", "ConnectedDevicesPlatform", "PlaceholderTileLogoFolder", "Publishers", "Comms",
        "ElevatedDiagnostics", "PeerDistRepub", "Desktop", "Documents", "Start Menu", "Templates", "regid.",
        "ssh", "USOPrivate", "USOShared", "SoftwareDistribution", "ssay", "SsayCare", "SSAY", "Simurg",
    ];

    public static IReadOnlyList<LeftoverCandidate> Find(ActionScope scope, ActionEnvironment env, AnalysisContext ctx, CancellationToken ct)
    {
        var references = References.Collect(env, ctx);
        var candidates = scope == ActionScope.Machine ? MachineCandidates(env, ctx) : UserCandidates(env, ctx);
        var orphans = new List<LeftoverCandidate>();
        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            if (!references.Covers(candidate))
            {
                orphans.Add(candidate);
            }
        }

        return orphans;
    }

    internal static string Normalize(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString();
    }

    internal static bool IsProtected(string name) =>
        name.StartsWith('.') || name.StartsWith('{') || ProtectedPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<LeftoverCandidate> MachineCandidates(ActionEnvironment env, AnalysisContext ctx)
    {
        foreach (var root in new[] { env.System.ProgramFiles, env.System.ProgramFilesX86, env.System.ProgramData }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var folder in Folders(ctx.FileSystem, root))
            {
                yield return folder;
            }
        }

        foreach (var software in new[] { "SOFTWARE", @"SOFTWARE\WOW6432Node" })
        {
            foreach (var key in ProductKeys(ctx.Registry, new RegistryKeyPath(RegistryRoot.LocalMachine, software)))
            {
                yield return key;
            }
        }
    }

    private static IEnumerable<LeftoverCandidate> UserCandidates(ActionEnvironment env, AnalysisContext ctx)
    {
        foreach (var root in new[] { env.User.RoamingAppData, env.User.LocalAppData, Path.Combine(env.User.LocalAppData, "Programs") })
        {
            foreach (var folder in Folders(ctx.FileSystem, root))
            {
                yield return folder;
            }
        }

        foreach (var key in ProductKeys(ctx.Registry, new RegistryKeyPath(RegistryRoot.CurrentUser, "Software")))
        {
            yield return key;
        }
    }

    private static IEnumerable<LeftoverCandidate> Folders(IReadOnlyFileSystem fs, string root)
    {
        if (fs.GetEntry(root) is not { IsDirectory: true, IsReparsePoint: false })
        {
            yield break;
        }

        foreach (var entry in fs.EnumerateEntries(root))
        {
            var name = Path.GetFileName(entry.FullPath);
            if (entry.IsDirectory && !entry.IsReparsePoint && !entry.IsCloudPlaceholder && !IsProtected(name))
            {
                yield return new LeftoverCandidate(LeftoverKind.Folder, entry.FullPath, name, null);
            }
        }
    }

    /// <summary><c>SOFTWARE\Yayıncı\Ürün</c>: yayıncı anahtarı birden çok ürünü taşıyabileceği için aday ürün düzeyindedir.</summary>
    private static IEnumerable<LeftoverCandidate> ProductKeys(IReadOnlyRegistry registry, RegistryKeyPath software)
    {
        foreach (var vendor in registry.GetSubKeyNames(software))
        {
            if (IsProtected(vendor))
            {
                continue;
            }

            var vendorKey = software.Child(vendor);
            foreach (var product in registry.GetSubKeyNames(vendorKey))
            {
                if (!IsProtected(product))
                {
                    var key = vendorKey.Child(product);
                    yield return new LeftoverCandidate(LeftoverKind.RegistryKey, key.ToString(), product, vendor, key);
                }
            }
        }
    }

    /// <summary>Bir adayı "kullanımda" yapan kanıtlar.</summary>
    private sealed class References
    {
        private readonly List<string> _paths = [];
        private readonly HashSet<string> _names = [];

        public static References Collect(ActionEnvironment env, AnalysisContext ctx)
        {
            var references = new References();
            foreach (var program in UninstallInventory.Read(ctx.Registry))
            {
                references.AddName(program.DisplayName);
                references.AddName(program.Publisher);
                references.AddPath(program.InstallLocation);
                references.AddPath(CommandLineParser.ExecutablePath(program.UninstallString ?? string.Empty, env.User, env.System));
            }

            foreach (var entry in StartupInventory.Read(ctx.Registry, ctx.FileSystem, ActionScope.Machine, env.User, env.System)
                .Concat(StartupInventory.Read(ctx.Registry, ctx.FileSystem, ActionScope.CurrentUser, env.User, env.System)))
            {
                references.AddPath(entry.Executable);
            }

            var services = new RegistryKeyPath(RegistryRoot.LocalMachine, @"SYSTEM\CurrentControlSet\Services");
            foreach (var service in ctx.Registry.GetSubKeyNames(services))
            {
                if (ctx.Registry.GetValue(new RegistryValuePath(services.Child(service), "ImagePath")) is { Type: RegistryValueType.Sz or RegistryValueType.ExpandSz } image)
                {
                    references.AddPath(CommandLineParser.ExecutablePath(Encoding.Unicode.GetString(image.Span).TrimEnd('\0'), env.User, env.System));
                }
            }

            foreach (var path in env.Processes.GetExecutablePaths())
            {
                references.AddPath(path);
            }

            return references;
        }

        public bool Covers(LeftoverCandidate candidate)
        {
            if (candidate.Kind == LeftoverKind.Folder)
            {
                var prefix = candidate.Location.TrimEnd('\\') + "\\";
                if (_paths.Any(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }

            return MatchesName(candidate.Name) || (candidate.Vendor is { } vendor && MatchesName(vendor) && MatchesAnyProduct(candidate.Name));
        }

        private bool MatchesName(string name)
        {
            var normalized = Normalize(name);
            if (normalized.Length < MinNameLength)
            {
                // Çok kısa adlar güvenilir eşleşmez: korumacı davran, kullanımda say.
                return true;
            }

            return _names.Any(n => n.Contains(normalized, StringComparison.Ordinal) || normalized.Contains(n, StringComparison.Ordinal));
        }

        private bool MatchesAnyProduct(string product) => _names.Any(n => n.Contains(Normalize(product), StringComparison.Ordinal));

        private void AddName(string? name)
        {
            var normalized = name is null ? string.Empty : Normalize(name);
            if (normalized.Length >= MinNameLength)
            {
                _names.Add(normalized);
            }
        }

        private void AddPath(string? path)
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                _paths.Add(path);
            }
        }
    }
}
