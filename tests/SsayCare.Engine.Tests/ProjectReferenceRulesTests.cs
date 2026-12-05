using System.Xml.Linq;

namespace SsayCare.Engine.Tests;

/// <summary>
/// Katman sınırları proje referansı düzeyinde (ARCHITECTURE.md §Katmanlar). Derlenmiş exe'leri yüklemeden
/// UI ve CLI'ı da kapsar. Yeni bir src projesi kural tablosuna eklenmeden test başarısız olur.
/// </summary>
public sealed class ProjectReferenceRulesTests
{
    // UI süreçleri (App, Cli) yetkili katmanlara (Platform, Safety, Modules) asla bağlanmaz: hesaplama ve karar Engine'dedir.
    private static readonly Dictionary<string, string[]> Allowed = new(StringComparer.Ordinal)
    {
        ["SsayCare.Core"] = [],
        ["SsayCare.Ipc"] = ["SsayCare.Core"],
        ["SsayCare.Platform"] = ["SsayCare.Core"],
        ["SsayCare.Safety"] = ["SsayCare.Core"],
        ["SsayCare.Localization"] = ["SsayCare.Core"],
        // ADR-0021 §1: kural paketi modeli yalnızca Core'a bağlı bir veri kitaplığıdır.
        ["SsayCare.Rules"] = ["SsayCare.Core"],
        ["SsayCare.Modules.*"] = ["SsayCare.Core", "SsayCare.Rules"],
        ["SsayCare.Engine"] = ["SsayCare.Core", "SsayCare.Ipc", "SsayCare.Platform", "SsayCare.Safety", "SsayCare.Modules.*"],
        ["SsayCare.Cli"] = ["SsayCare.Core", "SsayCare.Ipc", "SsayCare.Localization", "SsayCare.Client"],
        ["SsayCare.Client"] = ["SsayCare.Core", "SsayCare.Ipc", "SsayCare.Localization", "SsayCare.Rules"],
        ["SsayCare.Tray"] = ["SsayCare.Client"],
        // Kurulum klasöründeki kaldırıcı: yalnızca kaldırma komutunu çözer ve başlatır (ADR-0022 §7).
        ["SsayCare.Uninstaller"] = ["SsayCare.Core", "SsayCare.Localization", "SsayCare.Client"],

        // Tray'e başvuru yalnızca birlikte dağıtım içindir (ADR-0017); Tray türleri internal olduğundan kodda kullanılamaz.
        ["SsayCare.App"] = ["SsayCare.Core", "SsayCare.Ipc", "SsayCare.Localization", "SsayCare.Client", "SsayCare.Tray", "SsayCare.Rules"],
    };

    [Fact]
    public void Tray_process_never_loads_wpf()
    {
        // WPF bir Direct3D cihazı açar ve GPU sürücülerini yükler; yüzen buton bellek bütçesi bunu taşıyamaz (ADR-0017).
        var project = XDocument.Load(Path.Combine(RepoRoot(), "src", "SsayCare.Tray", "SsayCare.Tray.csproj"));

        project.Descendants("UseWPF").Should().BeEmpty();
        project.Descendants("PackageReference").Should().BeEmpty("the tray process stays dependency-free");
    }

    [Fact]
    public void Tray_types_are_internal()
    {
        var publicTypes = Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", "SsayCare.Tray"), "*.cs", SearchOption.AllDirectories)
            .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(static f => File.ReadLines(f).Select(line => (File: f, Line: line.TrimStart())))
            .Where(static x => System.Text.RegularExpressions.Regex.IsMatch(x.Line, @"^public\s+(sealed\s+|static\s+|abstract\s+|partial\s+)*(class|record|struct|interface|enum)\b"))
            .Select(static x => $"{Path.GetFileName(x.File)}: {x.Line}");

        publicTypes.Should().BeEmpty("the WPF app references the tray project only to deploy it side by side");
    }

    public static TheoryData<string> SourceProjects()
    {
        var data = new TheoryData<string>();
        foreach (var project in Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src"), "*.csproj", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileNameWithoutExtension(project));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(SourceProjects))]
    public void Project_references_respect_layer_rules(string project)
    {
        var rule = Allowed.Keys.FirstOrDefault(k => Matches(k, project));
        rule.Should().NotBeNull($"{project} must be added to the layer rule table");

        var references = XDocument.Load(Path.Combine(RepoRoot(), "src", project, project + ".csproj"))
            .Descendants("ProjectReference")
            .Select(static r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value));

        references.Should().OnlyContain(r => Allowed[rule!].Any(a => Matches(a, r)), $"{project} may reference only {string.Join(", ", Allowed[rule!])}");
    }

    private static bool Matches(string pattern, string name) =>
        pattern.EndsWith(".*", StringComparison.Ordinal)
            ? name.StartsWith(pattern[..^1], StringComparison.Ordinal)
            : string.Equals(pattern, name, StringComparison.Ordinal);

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SsayCare.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root (SsayCare.slnx) not found.");
    }
}
