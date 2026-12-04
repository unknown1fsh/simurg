using System.Globalization;
using System.Text;
using SsayCare.Core.Registry;

namespace SsayCare.Safety.RegistryBackup;

/// <summary>
/// İnsan okunur <c>.reg</c> (Windows Registry Editor Version 5.00) yazıcı/okuyucu. Denetim kopyasıdır;
/// geri almanın otoritesi yapılandırılmış anlık görüntüdür (ADR-0009). Kayıpsızlık için emin olunamayan
/// metin değerleri <c>hex(N)</c> olarak yazılır.
/// </summary>
public static class RegFile
{
    public const string Header = "Windows Registry Editor Version 5.00";

    public static Encoding Encoding { get; } = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);

    public static string Write(RegistrySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var sb = new StringBuilder();
        sb.Append(Header).Append("\r\n\r\n");
        foreach (var key in snapshot.Keys)
        {
            var path = key.RelativePath.Length == 0 ? snapshot.Root.ToString() : $"{snapshot.Root}\\{key.RelativePath}";
            sb.Append('[').Append(path).Append("]\r\n");
            foreach (var value in key.Values)
            {
                sb.Append(value.Name.Length == 0 ? "@" : Quote(value.Name)).Append('=').Append(FormatData(value.Value)).Append("\r\n");
            }

            sb.Append("\r\n");
        }

        return sb.ToString();
    }

    public static IReadOnlyList<(RegistryValuePath Path, RegistryValue Value)> Parse(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var result = new List<(RegistryValuePath, RegistryValue)>();
        RegistryKeyPath? current = null;

        foreach (var line in JoinContinuations(content))
        {
            if (line.Length == 0 || line == Header || line.StartsWith(';'))
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                current = ParseKey(line[1..^1]);
                continue;
            }

            if (current is null)
            {
                throw new FormatException("Value outside of a key section.");
            }

            var (name, rest) = ParseName(line);
            if (!rest.StartsWith('='))
            {
                throw new FormatException($"Malformed value line: {line}");
            }

            result.Add((new RegistryValuePath(current, name), ParseData(rest[1..])));
        }

        return result;
    }

    private static string FormatData(RegistryValue value)
    {
        var data = value.Span;
        switch (value.Type)
        {
            case RegistryValueType.DWord when data.Length == 4:
                return "dword:" + BitConverter.ToUInt32(data).ToString("x8", CultureInfo.InvariantCulture);
            case RegistryValueType.Sz when TryDecodeSimpleString(data, out var text):
                return Quote(text);
            case RegistryValueType.Binary:
                return "hex:" + Hex(data);
            default:
                return $"hex({((int)value.Type).ToString("x", CultureInfo.InvariantCulture)}):" + Hex(data);
        }
    }

    // Yalnızca tek sonlandırıcılı, gömülü null/satır sonu içermeyen metinler tırnaklı yazılır.
    private static bool TryDecodeSimpleString(ReadOnlySpan<byte> data, out string text)
    {
        text = string.Empty;
        if (data.Length < 2 || data.Length % 2 != 0 || data[^1] != 0 || data[^2] != 0)
        {
            return false;
        }

        text = Encoding.Unicode.GetString(data[..^2]);
        return !text.Contains('\0', StringComparison.Ordinal) && !text.Contains('\r', StringComparison.Ordinal) && !text.Contains('\n', StringComparison.Ordinal)
               && Encoding.Unicode.GetBytes(text + "\0").AsSpan().SequenceEqual(data);
    }

    private static string Hex(ReadOnlySpan<byte> data)
    {
        var sb = new StringBuilder(data.Length * 3);
        for (var i = 0; i < data.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }

            sb.Append(data[i].ToString("x2", CultureInfo.InvariantCulture));
        }

        return sb.ToString();
    }

    private static string Quote(string s) => "\"" + s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private static IEnumerable<string> JoinContinuations(string content)
    {
        var pending = new StringBuilder();
        foreach (var raw in content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = pending.Length > 0 ? raw.TrimStart() : raw;
            if (line.EndsWith('\\') && !line.StartsWith('"'))
            {
                pending.Append(line[..^1]);
                continue;
            }

            pending.Append(line);
            yield return pending.ToString().TrimEnd();
            pending.Clear();
        }
    }

    private static RegistryKeyPath ParseKey(string path)
    {
        var separator = path.IndexOf('\\', StringComparison.Ordinal);
        var rootName = separator < 0 ? path : path[..separator];
        var sub = separator < 0 ? string.Empty : path[(separator + 1)..];
        var root = rootName.ToUpperInvariant() switch
        {
            "HKEY_LOCAL_MACHINE" => RegistryRoot.LocalMachine,
            "HKEY_CURRENT_USER" => RegistryRoot.CurrentUser,
            "HKEY_USERS" => RegistryRoot.Users,
            "HKEY_CLASSES_ROOT" => RegistryRoot.ClassesRoot,
            _ => throw new FormatException($"Unknown registry root '{rootName}'."),
        };
        return new RegistryKeyPath(root, sub);
    }

    private static (string Name, string Remainder) ParseName(string line)
    {
        if (line.StartsWith('@'))
        {
            return (string.Empty, line[1..]);
        }

        var (name, consumed) = ReadQuoted(line);
        return (name, line[consumed..]);
    }

    private static (string Value, int Consumed) ReadQuoted(string s)
    {
        if (!s.StartsWith('"'))
        {
            throw new FormatException($"Expected quoted string: {s}");
        }

        var sb = new StringBuilder();
        for (var i = 1; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '\\' && i + 1 < s.Length)
            {
                sb.Append(s[++i]);
            }
            else if (c == '"')
            {
                return (sb.ToString(), i + 1);
            }
            else
            {
                sb.Append(c);
            }
        }

        throw new FormatException($"Unterminated string: {s}");
    }

    private static RegistryValue ParseData(string data)
    {
        if (data.StartsWith('"'))
        {
            return RegistryValue.FromString(ReadQuoted(data).Value);
        }

        if (data.StartsWith("dword:", StringComparison.OrdinalIgnoreCase))
        {
            return RegistryValue.FromDWord(uint.Parse(data[6..], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        }

        if (data.StartsWith("hex:", StringComparison.OrdinalIgnoreCase))
        {
            return new RegistryValue(RegistryValueType.Binary, ParseHex(data[4..]));
        }

        if (data.StartsWith("hex(", StringComparison.OrdinalIgnoreCase))
        {
            var close = data.IndexOf("):", StringComparison.Ordinal);
            var type = int.Parse(data[4..close], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return new RegistryValue((RegistryValueType)type, ParseHex(data[(close + 2)..]));
        }

        throw new FormatException($"Unsupported value data: {data}");
    }

    private static byte[] ParseHex(string s) =>
        s.Length == 0 ? [] : s.Split(',').Select(static b => byte.Parse(b.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
}
