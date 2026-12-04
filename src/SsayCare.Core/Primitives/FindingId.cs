using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SsayCare.Core.Primitives;

/// <summary>Bir analiz içinde bulguyu tanımlar. Engine üretir; istemci yalnızca geri gönderir.</summary>
[JsonConverter(typeof(FindingIdJsonConverter))]
public readonly partial record struct FindingId
{
    public FindingId(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException($"Invalid finding id '{value}'.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static bool IsValid(string? value) =>
        value is { Length: > 0 and <= 128 } && Pattern().IsMatch(value);

    public override string ToString() => Value ?? string.Empty;

    [GeneratedRegex("^[A-Za-z0-9._:-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
