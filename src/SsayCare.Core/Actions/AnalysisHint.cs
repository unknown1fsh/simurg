using System.Text.RegularExpressions;

namespace SsayCare.Core.Actions;

/// <summary>
/// Analize verilen kısa ipucu. Yalnızca harf, rakam, boşluk ve <c>.-_</c>; en fazla 128 karakter. Yol ayırıcısı, joker ya da
/// tırnak içeremez: Engine'de bir yola veya komuta dönüşemez.
/// </summary>
public sealed partial record AnalysisHint
{
    public const int MaxLength = 128;

    public AnalysisHint(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("Hint must be 1-128 letters, digits, spaces or .-_ characters.", nameof(value));
        }

        Value = value.Trim();
    }

    public string Value { get; }

    public static bool IsValid(string? value) => value is { Length: > 0 and <= MaxLength } && !string.IsNullOrWhiteSpace(value) && Pattern().IsMatch(value);

    public override string ToString() => Value;

    [GeneratedRegex(@"^[\p{L}\p{Nd} ._\-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
