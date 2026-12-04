using System.Text.Json;
using SsayCare.Core.Primitives;

namespace SsayCare.Safety.RegistryBackup;

/// <summary>Changeset klasöründe registry anlık görüntüsü (otorite) ve .reg denetim kopyası tutar.</summary>
public sealed class RegistryBackupStore(string changesetsRoot)
{
    private const string Folder = "registry";

    public async Task<(string SnapshotFile, string AuditRegFile)> SaveAsync(ChangesetId changeset, RegistrySnapshot snapshot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var directory = Path.Combine(changesetsRoot, changeset.ToString(), Folder);
        Directory.CreateDirectory(directory);

        var index = Directory.EnumerateFiles(directory, "*.json").Count() + 1;
        var name = index.ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
        var snapshotRelative = Path.Combine(Folder, name + ".json");
        var regRelative = Path.Combine(Folder, name + ".reg");

        await WriteAtomicallyAsync(
            Path.Combine(changesetsRoot, changeset.ToString(), snapshotRelative),
            stream => JsonSerializer.SerializeAsync(stream, snapshot, SafetyJsonContext.Default.RegistrySnapshot, ct)).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(changesetsRoot, changeset.ToString(), regRelative), RegFile.Write(snapshot), RegFile.Encoding, ct).ConfigureAwait(false);

        return (snapshotRelative, regRelative);
    }

    public async Task<RegistrySnapshot> LoadAsync(ChangesetId changeset, string snapshotRelative, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(snapshotRelative);
        if (Path.IsPathRooted(snapshotRelative) || snapshotRelative.Split('\\', '/').Contains(".."))
        {
            throw new ArgumentException("Snapshot path must be relative to the changeset.", nameof(snapshotRelative));
        }

        var path = Path.Combine(changesetsRoot, changeset.ToString(), snapshotRelative);
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync(stream, SafetyJsonContext.Default.RegistrySnapshot, ct).ConfigureAwait(false)
               ?? throw new InvalidDataException($"Empty snapshot: {path}");
    }

    private static async Task WriteAtomicallyAsync(string path, Func<Stream, Task> write)
    {
        var temp = path + ".tmp";
        await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            await write(stream).ConfigureAwait(false);
        }

        File.Move(temp, path, overwrite: false);
    }
}
