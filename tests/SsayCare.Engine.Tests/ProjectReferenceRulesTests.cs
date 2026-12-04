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
        ["SsayCare.Modules.*"] = ["SsayCare.Core"],
        ["SsayCare.Engine"] = ["SsayCare.Core", "SsayCare.Ipc", "SsayCare.Platform", "SsayCare.Safety", "SsayCare.Modules.*"],
        ["SsayCare.Cli"] = ["SsayCare.Core", "SsayCare.Ipc", "SsayCare.Localization"],
        ["SsayCare.App"] = ["SsayCare.Core", "SsayCare.Ipc", "SsayCare.Localization"],
    };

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
