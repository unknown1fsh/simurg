using System.Text;
using System.Text.Json.Serialization;

namespace SsayCare.Core.Registry;

public enum RegistryRoot
{
    LocalMachine,

    /// <summary>Çağıran kullanıcının hive'ı. Engine'de <c>HKU\{SID}</c>'ye çözülür; servisin kendi HKCU'su asla kullanılmaz.</summary>
    CurrentUser,
    Users,
    ClassesRoot,
}

/// <summary>Değerler Win32 REG_* sabitleriyle aynıdır.</summary>
public enum RegistryValueType
{
    None = 0,
    Sz = 1,
    ExpandSz = 2,
    Binary = 3,
    DWord = 4,
    MultiSz = 7,
    QWord = 11,
}

public sealed record RegistryKeyPath
{
    [JsonConstructor]
    public RegistryKeyPath(RegistryRoot root, string subKey)
    {
        ArgumentNullException.ThrowIfNull(subKey);
        var normalized = subKey.Replace('/', '\\').Trim('\\');
        if (normalized.Contains('\0', StringComparison.Ordinal) || normalized.Contains("\\\\", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Invalid registry sub key '{subKey}'.", nameof(subKey));
        }

        if (normalized.Length > 0 && normalized.Split('\\').Any(static s => s.Trim().Length == 0))
        {
            throw new ArgumentException($"Invalid registry sub key '{subKey}'.", nameof(subKey));
        }

        Root = root;
        SubKey = normalized;
    }

    public RegistryRoot Root { get; }

    public string SubKey { get; }

    public RegistryKeyPath Child(string name) => new(Root, SubKey.Length == 0 ? name : $"{SubKey}\\{name}");

    public bool IsSameOrDescendantOf(RegistryKeyPath other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Root == other.Root &&
               (SubKey.Equals(other.SubKey, StringComparison.OrdinalIgnoreCase) ||
                other.SubKey.Length == 0 ||
                SubKey.StartsWith(other.SubKey + "\\", StringComparison.OrdinalIgnoreCase));
    }

    public bool Equals(RegistryKeyPath? other) =>
        other is not null && Root == other.Root && SubKey.Equals(other.SubKey, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() => HashCode.Combine(Root, StringComparer.OrdinalIgnoreCase.GetHashCode(SubKey));

    public override string ToString() => $"{RootName(Root)}\\{SubKey}";

    private static string RootName(RegistryRoot root) => root switch
    {
        RegistryRoot.LocalMachine => "HKEY_LOCAL_MACHINE",
        RegistryRoot.CurrentUser => "HKEY_CURRENT_USER",
        RegistryRoot.Users => "HKEY_USERS",
        RegistryRoot.ClassesRoot => "HKEY_CLASSES_ROOT",
        _ => throw new ArgumentOutOfRangeException(nameof(root)),
    };
}

/// <summary>Bir registry değerinin yolu. Boş <see cref="Name"/> varsayılan değerdir.</summary>
public sealed record RegistryValuePath(RegistryKeyPath Key, string Name)
{
    public override string ToString() => $"{Key}\\[{(Name.Length == 0 ? "(Default)" : Name)}]";
}

/// <summary>Ham registry değeri. Geri almanın otoritesi bu ham bayttır; dönüştürme kaybı yoktur.</summary>
public sealed class RegistryValue : IEquatable<RegistryValue>
{
    private readonly byte[] _data;

    [JsonConstructor]
    public RegistryValue(RegistryValueType type, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Type = type;
        _data = (byte[])data.Clone();
    }

    public RegistryValueType Type { get; }

    public byte[] Data => (byte[])_data.Clone();

    [JsonIgnore]
    public ReadOnlySpan<byte> Span => _data;

    public static RegistryValue FromDWord(uint value) => new(RegistryValueType.DWord, BitConverter.GetBytes(value));

    public static RegistryValue FromQWord(ulong value) => new(RegistryValueType.QWord, BitConverter.GetBytes(value));

    public static RegistryValue FromString(string value, bool expand = false) =>
        new(expand ? RegistryValueType.ExpandSz : RegistryValueType.Sz, Encoding.Unicode.GetBytes(value + "\0"));

    public static RegistryValue FromMultiString(IEnumerable<string> values) =>
        new(RegistryValueType.MultiSz, Encoding.Unicode.GetBytes(string.Concat(values.Select(static v => v + "\0")) + "\0"));

    public static RegistryValue FromBinary(byte[] value) => new(RegistryValueType.Binary, value);

    public bool Equals(RegistryValue? other) =>
        other is not null && Type == other.Type && _data.AsSpan().SequenceEqual(other._data);

    public override bool Equals(object? obj) => Equals(obj as RegistryValue);

    public override int GetHashCode() => HashCode.Combine(Type, _data.Length);

    public override string ToString() => $"{Type} ({_data.Length} bytes)";
}

public enum ServiceStartType
{
    Boot,
    System,
    Automatic,
    AutomaticDelayed,
    Manual,
    Disabled,
}
