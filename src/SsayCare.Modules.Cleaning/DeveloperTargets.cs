using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Cleaning;

/// <summary>
/// Geliştirici temizliği (ADR-0020 §2). Yalnızca çağıranın profilinde; hiçbiri varsayılan seçili değildir.
/// <list type="bullet">
/// <item>Paket yöneticisi önbellekleri yeniden indirilebilir: Safe, doğrudan silme.</item>
/// <item>Maven yerel deposu, eski <c>node_modules</c>, derleme çıktıları ve eski JetBrains sürümleri yeniden üretilebilir
/// ama projeyi etkiler (Maven'de yerelde kurulmuş kendi modülleriniz olabilir): Low, karantina.</item>
/// </list>
/// </summary>
internal static partial class DeveloperTargets
{
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(90);

    /// <summary>Profil taramasının sınırları: derinlik ve ziyaret edilen klasör sayısı.</summary>
    internal const int MaxSearchDepth = 6;
    internal const int MaxVisitedDirectories = 50_000;

    private static readonly (string Key, string Marker)[] BuildOutputs =
    [
        ("bin", "*.csproj"), ("obj", "*.csproj"), ("bin", "*.fsproj"), ("obj", "*.fsproj"), ("bin", "*.vbproj"), ("obj", "*.vbproj"),
        ("target", "pom.xml"), ("build", "build.gradle"), ("build", "build.gradle.kts"),
    ];

    public static IReadOnlyList<CleaningTarget> Caches(ActionEnvironment env)
    {
        var local = env.User.LocalAppData;
        (string Key, string Root)[] caches =
        [
            ("npm", Path.Combine(local, "npm-cache")),
            ("pnpm", Path.Combine(local, "pnpm-cache")),
            ("yarn", Path.Combine(local, "Yarn", "Cache")),
            ("yarn-berry", Path.Combine(local, "Yarn", "Berry", "cache")),
            ("nuget-http", Path.Combine(local, "NuGet", "v3-cache")),
            ("nuget-plugins", Path.Combine(local, "NuGet", "plugins-cache")),
            ("pip", Path.Combine(local, "pip", "cache")),
            ("gradle", Path.Combine(env.User.Profile, ".gradle", "caches")),
        ];

        // Çalışan bir indirme ya da derlemenin yeni dosyalarına dokunulmaz.
        return [.. caches.Select(static c => new CleaningTarget(
            "dev-cache:" + c.Key,
            new LocalizedText(CleaningText.Finding("dev-cache"), [c.Key]),
            new LocalizedText(CleaningText.Why("dev-cache")),
            [c.Root],
            RiskLevel.Safe,
            CleanupMode.Delete,
            selectedByDefault: false) { MinimumAge = TimeSpan.FromHours(1) })];
    }

    public static IReadOnlyList<CleaningTarget> Artifacts(ActionEnvironment env, IReadOnlyFileSystem fs)
    {
        var now = env.Clock.UtcNow;
        var targets = new List<CleaningTarget>
        {
            Artifact("maven", Path.Combine(env.User.Profile, ".m2", "repository"), "dev-maven", [Path.Combine(env.User.Profile, ".m2", "repository")]),
        };

        foreach (var directory in FindStaleProjectFolders(fs, env.User.Profile, now))
        {
            var kind = Path.GetFileName(directory).Equals("node_modules", StringComparison.OrdinalIgnoreCase) ? "dev-node-modules" : "dev-build-output";
            targets.Add(Artifact(kind + ":" + Hash(directory), directory, kind, [directory]));
        }

        foreach (var directory in OldJetBrainsVersions(fs, Path.Combine(env.User.LocalAppData, "JetBrains")).Concat(OldJetBrainsVersions(fs, Path.Combine(env.User.RoamingAppData, "JetBrains"))))
        {
            targets.Add(Artifact("dev-jetbrains:" + Hash(directory), directory, "dev-jetbrains", [directory]));
        }

        return targets;
    }

    /// <summary>
    /// Profil altında 90 günden eski <c>node_modules</c> ve proje işaretinin yanındaki derleme klasörleri. Nokta ile başlayan
    /// klasörlere (araç verisi, eklentiler), AppData'ya, OneDrive'a, reparse point'lere ve bulut dosyalarına inilmez.
    /// </summary>
    internal static List<string> FindStaleProjectFolders(IReadOnlyFileSystem fs, string profile, DateTimeOffset now)
    {
        var found = new List<string>();
        var pending = new Stack<(string Path, int Depth)>();
        pending.Push((profile, 0));
        var visited = 0;
        while (pending.Count > 0 && visited++ < MaxVisitedDirectories)
        {
            var (directory, depth) = pending.Pop();
            var entries = fs.EnumerateEntries(directory).ToList();
            var files = entries.Where(static e => !e.IsDirectory).Select(static e => Path.GetFileName(e.FullPath)).ToList();
            foreach (var entry in entries.Where(static e => e.IsDirectory && !e.IsReparsePoint && !e.IsCloudPlaceholder))
            {
                var name = Path.GetFileName(entry.FullPath);
                if (IsProjectOutput(name, files))
                {
                    if (now - entry.LastWriteTimeUtc >= StaleAfter)
                    {
                        found.Add(entry.FullPath);
                    }

                    continue;
                }

                if (depth + 1 < MaxSearchDepth && !IsSkipped(name, depth))
                {
                    pending.Push((entry.FullPath, depth + 1));
                }
            }
        }

        return found;
    }

    /// <summary>Aynı ürünün daha yeni sürümü olan JetBrains klasörleri (ör. <c>Rider2024.1</c> → <c>Rider2025.2</c> varken).</summary>
    internal static IEnumerable<string> OldJetBrainsVersions(IReadOnlyFileSystem fs, string root)
    {
        if (fs.GetEntry(root) is not { IsDirectory: true, IsReparsePoint: false })
        {
            return [];
        }

        return fs.EnumerateEntries(root)
            .Where(static e => e.IsDirectory && !e.IsReparsePoint)
            .Select(static e => (e.FullPath, Match: JetBrainsVersion().Match(Path.GetFileName(e.FullPath))))
            .Where(static x => x.Match.Success)
            .GroupBy(static x => x.Match.Groups["product"].Value, StringComparer.OrdinalIgnoreCase)
            .SelectMany(static g =>
            {
                var ordered = g.OrderByDescending(static x => Version.Parse(x.Match.Groups["version"].Value)).ToList();
                return ordered.Skip(1).Select(static x => x.FullPath);
            });
    }

    private static bool IsProjectOutput(string name, List<string> siblingFiles) =>
        name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)
        || BuildOutputs.Any(o => o.Key.Equals(name, StringComparison.OrdinalIgnoreCase)
            && siblingFiles.Any(f => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(o.Marker, f, ignoreCase: true)));

    private static bool IsSkipped(string name, int depth) =>
        name.StartsWith('.')
        || name.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)
        || (depth == 0 && name.Equals("AppData", StringComparison.OrdinalIgnoreCase));

    private static CleaningTarget Artifact(string key, string subject, string kind, IReadOnlyList<string> roots) =>
        new(
            key,
            new LocalizedText(CleaningText.Finding(kind), [subject]),
            new LocalizedText(CleaningText.Why(kind)),
            roots,
            RiskLevel.Low,
            CleanupMode.Quarantine,
            selectedByDefault: false);

    /// <summary>Bulgu kimliği yol içeremez; kararlı kısa özet kullanılır.</summary>
    private static string Hash(string path) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())))[..16].ToLower(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^(?<product>[A-Za-z][A-Za-z]+)(?<version>20\d\d\.\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex JetBrainsVersion();
}
