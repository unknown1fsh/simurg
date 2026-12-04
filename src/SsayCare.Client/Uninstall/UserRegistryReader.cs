using Microsoft.Win32;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;

namespace SsayCare.Client.Uninstall;

/// <summary>
/// İstemci sürecinin kendi registry görünümü (64-bit, HKCU = bu kullanıcı), salt okuma. Engine'in kayıpsız uygulaması
/// Platform katmanındadır; istemci yalnızca envanter için okur ve ham baytlara ihtiyaç duymaz.
/// </summary>
public sealed class UserRegistryReader : IReadOnlyRegistry
{
    public bool KeyExists(RegistryKeyPath key)
    {
        using var k = Open(key);
        return k is not null;
    }

    public RegistryValue? GetValue(RegistryValuePath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        using var key = Open(path.Key);
        if (key?.GetValue(path.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not { } value)
        {
            return null;
        }

        return key.GetValueKind(path.Name) switch
        {
            RegistryValueKind.String => RegistryValue.FromString((string)value),
            RegistryValueKind.ExpandString => RegistryValue.FromString((string)value, expand: true),
            RegistryValueKind.DWord => RegistryValue.FromDWord(unchecked((uint)(int)value)),
            RegistryValueKind.QWord => RegistryValue.FromQWord(unchecked((ulong)(long)value)),
            RegistryValueKind.MultiString => RegistryValue.FromMultiString((string[])value),
            RegistryValueKind.Binary => RegistryValue.FromBinary((byte[])value),
            _ => null,
        };
    }

    public IReadOnlyList<string> GetValueNames(RegistryKeyPath key)
    {
        using var k = Open(key);
        return k?.GetValueNames() ?? [];
    }

    public IReadOnlyList<string> GetSubKeyNames(RegistryKeyPath key)
    {
        using var k = Open(key);
        return k?.GetSubKeyNames() ?? [];
    }

    private static RegistryKey? Open(RegistryKeyPath key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var hive = key.Root switch
        {
            RegistryRoot.LocalMachine => RegistryHive.LocalMachine,
            RegistryRoot.CurrentUser => RegistryHive.CurrentUser,
            RegistryRoot.Users => RegistryHive.Users,
            RegistryRoot.ClassesRoot => RegistryHive.ClassesRoot,
            _ => throw new ArgumentOutOfRangeException(nameof(key)),
        };
        using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        try
        {
            return key.SubKey.Length == 0 ? RegistryKey.OpenBaseKey(hive, RegistryView.Registry64) : root.OpenSubKey(key.SubKey, writable: false);
        }
        catch (System.Security.SecurityException)
        {
            return null;
        }
    }
}
