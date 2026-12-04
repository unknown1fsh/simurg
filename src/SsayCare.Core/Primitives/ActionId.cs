using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SsayCare.Core.Primitives;

/// <summary>Kararlı eylem kimliği, örn. <c>cleaning.system.user-temp</c>. Sürüm içermez; değiştirilmez.</summary>
[JsonConverter(typeof(ActionIdJsonConverter))]
public readonly partial record struct ActionId
{
    public ActionId(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException($"Invalid action id '{value}'.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static bool IsValid(string? value) =>
        value is { Length: > 0 and <= 128 } && Pattern().IsMatch(value);

    public override string ToString() => Value ?? string.Empty;

    [GeneratedRegex("^[a-z][a-z0-9-]*(\\.[a-z][a-z0-9-]*)+$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
