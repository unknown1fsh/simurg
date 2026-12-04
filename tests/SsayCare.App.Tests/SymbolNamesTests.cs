using System.IO;
using System.Text.RegularExpressions;
using Wpf.Ui.Controls;

namespace SsayCare.App.Tests;

/// <summary>Simge adları derleme zamanında doğrulanmaz (XAML dizesi / navigasyon dizesi); yanlış ad boş kutu çizer.</summary>
public sealed partial class SymbolNamesTests
{
    public static TheoryData<string> UsedSymbols()
    {
        var root = Path.Combine(RepoRoot(), "src", "SsayCare.App");
        var names = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(static f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal))
            .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(static f => SymbolPattern().Matches(File.ReadAllText(f)).Select(static m => m.Groups[1].Value))
            .Distinct()
            .Order(StringComparer.Ordinal);
        var data = new TheoryData<string>();
        foreach (var name in names)
        {
            data.Add(name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(UsedSymbols))]
    public void Every_symbol_name_exists_in_wpf_ui(string name) =>
        Enum.TryParse<SymbolRegular>(name, out _).Should().BeTrue($"'{name}' must be a SymbolRegular member");

    [GeneratedRegex("(?:Symbol=\"|, \")([A-Z][A-Za-z]+(?:16|20|24|28|32|48))\"")]
    private static partial Regex SymbolPattern();

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SsayCare.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}
