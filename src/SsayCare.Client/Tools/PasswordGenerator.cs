using System.Security.Cryptography;

namespace SsayCare.Client.Tools;

public sealed record PasswordOptions(int Length, bool Upper = true, bool Digits = true, bool Symbols = true, bool AvoidAmbiguous = true);

/// <summary>
/// Kriptografik rastgele parola. Hiçbir yere yazılmaz ve kaydedilmez. Gösterilen güç ölçülen entropidir (bit), tahmini bir
/// "puan" değildir.
/// </summary>
public static class PasswordGenerator
{
    public const int MinLength = 8;
    public const int MaxLength = 64;

    private const string Lower = "abcdefghijklmnopqrstuvwxyz";
    private const string UpperLetters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string DigitChars = "0123456789";
    private const string SymbolChars = "!#$%&()*+,-./:;<=>?@[]^_{}~";
    private const string Ambiguous = "0O1lI";

    public static string Generate(PasswordOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Length, MinLength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.Length, MaxLength);
        var sets = Sets(options);
        var all = string.Concat(sets);

        // Her seçili kümeden en az bir karakter; koşulu sağlamayan aday tümüyle atılır, böylece dağılım düzgün kalır.
        while (true)
        {
            var password = RandomNumberGenerator.GetString(all, options.Length);
            if (sets.All(set => password.AsSpan().ContainsAny(set)))
            {
                return password;
            }
        }
    }

    /// <summary>Uzunluk × log2(alfabe).</summary>
    public static int EntropyBits(PasswordOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return (int)(options.Length * Math.Log2(Sets(options).Sum(static s => s.Length)));
    }

    private static List<string> Sets(PasswordOptions options)
    {
        var sets = new List<string> { Lower };
        if (options.Upper)
        {
            sets.Add(UpperLetters);
        }

        if (options.Digits)
        {
            sets.Add(DigitChars);
        }

        if (options.Symbols)
        {
            sets.Add(SymbolChars);
        }

        return options.AvoidAmbiguous ? [.. sets.Select(static s => string.Concat(s.Where(static c => !Ambiguous.Contains(c, StringComparison.Ordinal))))] : sets;
    }
}
