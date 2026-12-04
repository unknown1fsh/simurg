using SsayCare.Core.Actions;
using SsayCare.Core.Findings;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>Domain değerlerinin kullanıcı metnine tek yerden çevrilmesi (enum adları ekrana çıkmaz).</summary>
public static class Presentation
{
    public static string Risk(RiskLevel risk) => Loc.Get("risk." + risk);

    public static string Reversibility(Reversibility value) => Loc.Get("reversibility." + value);

    public static string Scope(ActionScope scope) => Loc.Get("scope." + scope);

    /// <summary>Tahmini değerler "*" ile işaretlenir (CLAUDE.md §13: tahmini değer "tahmini" etiketiyle).</summary>
    public static string Gain(Gain gain) => gain switch
    {
        BytesGain { Certainty: Certainty.Measured } b => Loc.Bytes(b.Bytes),
        BytesGain b => Loc.Bytes(b.Bytes) + "*",
        _ => string.Empty,
    };

    public static long Bytes(Gain gain) => gain is BytesGain b ? b.Bytes : 0;
}
