using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Core.Safety;

namespace SsayCare.Safety.RegistryBackup;

/// <summary>Anahtar ağacının anlık görüntüsünü alıp changeset klasörüne yazar. Sınırı aşan ağaç yedeklenmez (istisna).</summary>
public sealed class RegistryKeyBackup(IReadOnlyRegistry registry, RegistryBackupStore store) : IRegistryKeyBackup
{
    public Task<(string SnapshotFile, string AuditRegFile)> BackupAsync(ChangesetId changeset, RegistryKeyPath key, CancellationToken ct)
    {
        var snapshot = RegistrySnapshotter.Capture(registry, key);
        return store.SaveAsync(changeset, snapshot, ct);
    }
}
