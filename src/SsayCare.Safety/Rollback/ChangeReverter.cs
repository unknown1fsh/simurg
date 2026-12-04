using SsayCare.Core.Changes;
using SsayCare.Core.Exceptions;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;
using SsayCare.Core.Safety;
using SsayCare.Safety.RegistryBackup;

namespace SsayCare.Safety.Rollback;

public interface IChangeReverter
{
    Task RevertAsync(ChangeEntry entry, CancellationToken ct);
}

/// <summary>Journal kayıtlarını önce-durumlarına döndürür. Geri almada da yazma politikaları uygulanır.</summary>
public sealed class ChangeReverter(
    IRegistry registry,
    IRegistryWritePolicy registryPolicy,
    RegistryBackupStore registryBackups,
    IQuarantine quarantine,
    IPathPolicy pathPolicy,
    IServiceManager services,
    IScheduledTaskManager tasks) : IChangeReverter
{
    public async Task RevertAsync(ChangeEntry entry, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entry);
        switch (entry.Record)
        {
            case RegistryValueSet set:
                EnsureRegistryAllowed(set.Path.Key, set.Path.Name);
                if (set.Before is null)
                {
                    registry.DeleteValue(set.Path);
                }
                else
                {
                    registry.SetValue(set.Path, set.Before);
                }

                break;

            case RegistryValueDeleted deleted:
                EnsureRegistryAllowed(deleted.Path.Key, deleted.Path.Name);
                registry.SetValue(deleted.Path, deleted.Before);
                break;

            case RegistryKeyCreated created:
                // Yalnızca boş kalmış anahtar silinir; korunan bir değer etkilenemez. Bu yüzden alt ağaç kuralı değil,
                // anahtarın kendi konumu denetlenir (oluştururken olduğu gibi).
                EnsureRegistryAllowed(created.Key, string.Empty);
                if (registry.KeyExists(created.Key) && !HasAnyValue(created.Key))
                {
                    registry.DeleteKeyTree(created.Key);
                }

                break;

            case RegistryKeyDeleted keyDeleted:
                EnsureRegistryAllowed(keyDeleted.Key, null);
                var snapshot = await registryBackups.LoadAsync(entry.Changeset, keyDeleted.SnapshotFile, ct).ConfigureAwait(false);
                RegistrySnapshotter.Restore(registry, snapshot);
                break;

            case FileQuarantined quarantined:
                var manifest = await quarantine.FindManifestAsync(quarantined.QuarantinePath, ct).ConfigureAwait(false)
                               ?? throw new QuarantineException($"Manifest for '{quarantined.QuarantinePath}' not found.");
                var parent = Path.GetDirectoryName(quarantined.OriginalPath)!;
                var status = await quarantine.RestoreAsync(manifest, new PathAuthorization(pathPolicy, [parent]), ct).ConfigureAwait(false);
                if (status != QuarantineRestoreStatus.Restored)
                {
                    throw new QuarantineException($"Restore of '{quarantined.OriginalPath}' failed: {status}.");
                }

                break;

            case ServiceStartTypeChanged service:
                services.SetStartType(service.ServiceName, service.Before);
                break;

            case ScheduledTaskStateChanged task:
                tasks.SetEnabled(task.TaskPath, task.EnabledBefore);
                break;

            case FileDeleted:
                throw new InvalidOperationException("Direct deletions are irreversible.");

            case RestorePointCreated or MaintenanceRun:
                break;

            default:
                throw new NotSupportedException($"No reverter for {entry.Record.GetType().Name}.");
        }
    }

    private bool HasAnyValue(RegistryKeyPath key) =>
        registry.GetValueNames(key).Count > 0 || registry.GetSubKeyNames(key).Any(name => HasAnyValue(key.Child(name)));

    private void EnsureRegistryAllowed(RegistryKeyPath key, string? valueName)
    {
        if (registryPolicy.Evaluate(key, valueName) is { } reason)
        {
            throw new RegistryPolicyException(key.ToString(), reason);
        }
    }
}
