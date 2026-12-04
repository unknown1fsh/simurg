using SsayCare.Core.Ports;
using SsayCare.Core.Registry;

namespace SsayCare.Testing;

/// <summary>Bellek içi registry. Yazma çağrıları sayılır; anlık görüntü ile karşılaştırma yapılabilir.</summary>
public sealed class InMemoryRegistry : IRegistry
{
    private readonly Dictionary<RegistryKeyPath, Dictionary<string, RegistryValue>> _keys = [];

    public int WriteCount { get; private set; }

    public bool KeyExists(RegistryKeyPath key) => _keys.ContainsKey(key);

    public RegistryValue? GetValue(RegistryValuePath path) =>
        _keys.TryGetValue(path.Key, out var values) && values.TryGetValue(path.Name, out var value) ? value : null;

    public IReadOnlyList<string> GetValueNames(RegistryKeyPath key) =>
        _keys.TryGetValue(key, out var values) ? values.Keys.ToList() : [];

    public IReadOnlyList<string> GetSubKeyNames(RegistryKeyPath key) =>
        _keys.Keys
            .Where(k => k.Root == key.Root && !k.Equals(key) && k.IsSameOrDescendantOf(key))
            .Select(k => k.SubKey[(key.SubKey.Length == 0 ? 0 : key.SubKey.Length + 1)..].Split('\\')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public void CreateKey(RegistryKeyPath key)
    {
        WriteCount++;
        EnsureKey(key);
    }

    public void SetValue(RegistryValuePath path, RegistryValue value)
    {
        WriteCount++;
        EnsureKey(path.Key)[path.Name] = value;
    }

    public bool DeleteValue(RegistryValuePath path)
    {
        WriteCount++;
        return _keys.TryGetValue(path.Key, out var values) && values.Remove(path.Name);
    }

    public bool DeleteKeyTree(RegistryKeyPath key)
    {
        WriteCount++;
        var victims = _keys.Keys.Where(k => k.IsSameOrDescendantOf(key)).ToList();
        foreach (var victim in victims)
        {
            _keys.Remove(victim);
        }

        return victims.Count > 0;
    }

    /// <summary>Tüm durumun derin kopyası (Apply → Rollback eşitlik testleri için).</summary>
    public IReadOnlyDictionary<string, string> Snapshot() =>
        _keys.SelectMany(k => k.Value.Count == 0
                ? [new KeyValuePair<string, string>(k.Key.ToString().ToUpperInvariant(), "<key>")]
                : k.Value.Select(v => new KeyValuePair<string, string>(
                    $"{k.Key.ToString().ToUpperInvariant()}::{v.Key}",
                    $"{v.Value.Type}:{Convert.ToHexString(v.Value.Span)}")))
            .ToDictionary(p => p.Key, p => p.Value);

    private Dictionary<string, RegistryValue> EnsureKey(RegistryKeyPath key)
    {
        // Ara anahtarlar da oluşur (gerçek registry davranışı).
        var parts = key.SubKey.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var current = new RegistryKeyPath(key.Root, string.Empty);
        foreach (var part in parts)
        {
            current = current.Child(part);
            if (!_keys.ContainsKey(current))
            {
                _keys[current] = new Dictionary<string, RegistryValue>(StringComparer.OrdinalIgnoreCase);
            }
        }

        if (!_keys.TryGetValue(key, out var values))
        {
            values = new Dictionary<string, RegistryValue>(StringComparer.OrdinalIgnoreCase);
            _keys[key] = values;
        }

        return values;
    }
}
