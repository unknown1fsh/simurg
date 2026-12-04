using Microsoft.Win32;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Registry;

namespace SsayCare.Platform.Registry;

/// <summary>
/// Kayıpsız (ham bayt) registry erişimi; 64-bit görünüm sabittir, WOW6432Node yalnızca açık yolla erişilir.
/// <see cref="RegistryRoot.CurrentUser"/> verilen SID'e (<c>HKU\{SID}</c>) çözülür; servis kendi HKCU'sunu kullanmaz.
/// </summary>
public sealed class WindowsRegistry : IRegistry
{
    private readonly string? _currentUserSid;

    /// <param name="currentUserSid">Engine'de çağıranın SID'i; kullanıcı sürecinde <c>null</c> (HKCU kullanılır).</param>
    public WindowsRegistry(string? currentUserSid = null)
    {
        if (currentUserSid is not null && !currentUserSid.StartsWith("S-1-", StringComparison.Ordinal))
        {
            throw new ArgumentException("Invalid SID.", nameof(currentUserSid));
        }

        _currentUserSid = currentUserSid;
    }

    public bool KeyExists(RegistryKeyPath key)
    {
        using var k = Open(key, writable: false);
        return k is not null;
    }

    public RegistryValue? GetValue(RegistryValuePath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        using var key = Open(path.Key, writable: false);
        if (key is null)
        {
            return null;
        }

        uint size = 0;
        var status = PInvoke.RegQueryValueEx(key.Handle, path.Name, out var type, [], ref size);
        if (status == WIN32_ERROR.ERROR_FILE_NOT_FOUND)
        {
            return null;
        }

        // Değer okuma ile boyut sorgusu arasında büyüyebilir; birkaç kez dene.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (status is not (WIN32_ERROR.ERROR_SUCCESS or WIN32_ERROR.ERROR_MORE_DATA))
            {
                throw new IOException($"RegQueryValueEx failed for {path}: {status}.");
            }

            var buffer = new byte[size];
            status = PInvoke.RegQueryValueEx(key.Handle, path.Name, out type, buffer, ref size);
            if (status == WIN32_ERROR.ERROR_SUCCESS)
            {
                return new RegistryValue((RegistryValueType)type, buffer.AsSpan(0, (int)size).ToArray());
            }

            if (status == WIN32_ERROR.ERROR_FILE_NOT_FOUND)
            {
                return null;
            }
        }

        throw new IOException($"RegQueryValueEx kept growing for {path}.");
    }

    public IReadOnlyList<string> GetValueNames(RegistryKeyPath key)
    {
        using var k = Open(key, writable: false);
        return k?.GetValueNames() ?? [];
    }

    public IReadOnlyList<string> GetSubKeyNames(RegistryKeyPath key)
    {
        using var k = Open(key, writable: false);
        return k?.GetSubKeyNames() ?? [];
    }

    public void CreateKey(RegistryKeyPath key)
    {
        ArgumentNullException.ThrowIfNull(key);
        using var root = OpenRoot(key.Root);
        using var created = root.CreateSubKey(key.SubKey, writable: false);
    }

    public void SetValue(RegistryValuePath path, RegistryValue value)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(value);
        using var root = OpenRoot(path.Key.Root);
        using var key = root.CreateSubKey(path.Key.SubKey, writable: true);
        var status = PInvoke.RegSetValueEx(key.Handle, path.Name, (REG_VALUE_TYPE)value.Type, value.Span);
        if (status != WIN32_ERROR.ERROR_SUCCESS)
        {
            throw new IOException($"RegSetValueEx failed for {path}: {status}.");
        }
    }

    public bool DeleteValue(RegistryValuePath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        using var key = Open(path.Key, writable: true);
        if (key is null || !key.GetValueNames().Contains(path.Name, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        key.DeleteValue(path.Name, throwOnMissingValue: false);
        return true;
    }

    public bool DeleteKeyTree(RegistryKeyPath key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.SubKey.Length == 0)
        {
            throw new InvalidOperationException("Refusing to delete a registry root.");
        }

        if (!KeyExists(key))
        {
            return false;
        }

        using var root = OpenRoot(key.Root);
        root.DeleteSubKeyTree(key.SubKey, throwOnMissingSubKey: false);
        return true;
    }

    private RegistryKey? Open(RegistryKeyPath key, bool writable)
    {
        ArgumentNullException.ThrowIfNull(key);
        var root = OpenRoot(key.Root);
        if (key.SubKey.Length == 0)
        {
            return root;
        }

        using (root)
        {
            return root.OpenSubKey(key.SubKey, writable);
        }
    }

    private RegistryKey OpenRoot(RegistryRoot root)
    {
        switch (root)
        {
            case RegistryRoot.LocalMachine:
                return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            case RegistryRoot.Users:
                return RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64);
            case RegistryRoot.ClassesRoot:
                return RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry64);
            case RegistryRoot.CurrentUser when _currentUserSid is null:
                return RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            case RegistryRoot.CurrentUser:
                using (var users = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64))
                {
                    return users.OpenSubKey(_currentUserSid, writable: true)
                           ?? throw new IOException($"User hive for {_currentUserSid} is not loaded.");
                }

            default:
                throw new ArgumentOutOfRangeException(nameof(root));
        }
    }
}
