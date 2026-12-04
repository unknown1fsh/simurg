namespace SsayCare.Rules;

/// <summary>Derlemeye gömülü kural paketleri (ADR-0021 §1): diskte değiştirilebilir kural dosyası yoktur.</summary>
public static class BuiltInRules
{
    /// <summary>Uygulama önbellekleri (CLAUDE.md §6.2). Metin anahtarları: <c>cleaning.finding.apps.{id}</c>, <c>cleaning.why.apps.{id}</c>.</summary>
    public static RulePack Apps { get; } = Load("apps");

    private static RulePack Load(string name)
    {
        using var stream = typeof(BuiltInRules).Assembly.GetManifestResourceStream($"SsayCare.Rules.Packs.{name}.json")
            ?? throw new InvalidOperationException($"Built-in rule pack '{name}' is missing.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return RulePackReader.Read(buffer.ToArray(), RuleLimits.BuiltIn);
    }
}
