using SsayCare.Core.Exceptions;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;

namespace SsayCare.Safety.RegistryBackup;

/// <summary>Bir anahtar ağacının kayıpsız anlık görüntüsü. İlk anahtar kökün kendisidir (<c>RelativePath = ""</c>).</summary>
public sealed record RegistrySnapshot(RegistryKeyPath Root, IReadOnlyList<RegistrySnapshotKey> Keys)
{
    public int ValueCount => Keys.Sum(static k => k.Values.Count);
}

public sealed record RegistrySnapshotKey(string RelativePath, IReadOnlyList<RegistrySnapshotValue> Values);

public sealed record RegistrySnapshotValue(string Name, RegistryValue Value);

public static class RegistrySnapshotter
{
    public const int DefaultMaxValues = 10_000;
    public const int DefaultMaxKeys = 10_000;

    public static RegistrySnapshot Capture(IReadOnlyRegistry registry, RegistryKeyPath root, int maxValues = DefaultMaxValues, int maxKeys = DefaultMaxKeys)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(root);
        if (!registry.KeyExists(root))
        {
            throw new RegistryPolicyException(root.ToString(), "key does not exist");
        }

        var keys = new List<RegistrySnapshotKey>();
        var pending = new Queue<string>();
        pending.Enqueue(string.Empty);
        var values = 0;

        while (pending.Count > 0)
        {
            var relative = pending.Dequeue();
            var key = relative.Length == 0 ? root : new RegistryKeyPath(root.Root, $"{root.SubKey}\\{relative}");

            var captured = new List<RegistrySnapshotValue>();
            foreach (var name in registry.GetValueNames(key))
            {
                var value = registry.GetValue(new RegistryValuePath(key, name));
                if (value is not null)
                {
                    captured.Add(new RegistrySnapshotValue(name, value));
                }
            }

            values += captured.Count;
            keys.Add(new RegistrySnapshotKey(relative, captured));
            if (values > maxValues || keys.Count > maxKeys)
            {
                // Çok büyük ağaçlar güvenilir biçimde yedeklenemez; işlem reddedilir (SAFETY.md §5).
                throw new RegistryPolicyException(root.ToString(), $"tree exceeds backup limits ({maxValues} values / {maxKeys} keys)");
            }

            foreach (var child in registry.GetSubKeyNames(key))
            {
                pending.Enqueue(relative.Length == 0 ? child : $"{relative}\\{child}");
            }
        }

        return new RegistrySnapshot(root, keys);
    }

    /// <summary>Anlık görüntüdeki anahtar ve değerleri yeniden oluşturur. Sonradan eklenenleri silmez.</summary>
    public static void Restore(IRegistry registry, RegistrySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(snapshot);
        foreach (var key in snapshot.Keys)
        {
            var path = key.RelativePath.Length == 0
                ? snapshot.Root
                : new RegistryKeyPath(snapshot.Root.Root, $"{snapshot.Root.SubKey}\\{key.RelativePath}");
            registry.CreateKey(path);
            foreach (var value in key.Values)
            {
                registry.SetValue(new RegistryValuePath(path, value.Name), value.Value);
            }
        }
    }
}
