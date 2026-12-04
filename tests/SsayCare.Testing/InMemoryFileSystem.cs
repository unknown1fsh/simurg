using SsayCare.Core.Ports;

namespace SsayCare.Testing;

/// <summary>Bellek içi salt okuma dosya sistemi; testler girdileri doğrudan ekler.</summary>
public sealed class InMemoryFileSystem : IReadOnlyFileSystem
{
    private readonly Dictionary<string, FileSystemEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _contents = new(StringComparer.OrdinalIgnoreCase);

    public InMemoryFileSystem AddFile(string path, long length, FileAttributes attributes = FileAttributes.Normal, DateTimeOffset? lastWrite = null)
    {
        AddParents(path);
        var time = lastWrite ?? new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        _entries[path] = new FileSystemEntry(path, false, length, attributes, time, time);
        return this;
    }

    public InMemoryFileSystem AddDirectory(string path, FileAttributes attributes = FileAttributes.Directory, DateTimeOffset? lastWrite = null)
    {
        AddParents(path);
        var time = lastWrite ?? new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        _entries[path] = new FileSystemEntry(path, true, 0, attributes | FileAttributes.Directory, time, time);
        return this;
    }

    public InMemoryFileSystem AddTextFile(string path, string content)
    {
        AddFile(path, content.Length);
        _contents[path] = content;
        return this;
    }

    public InMemoryFileSystem Remove(string path)
    {
        _entries.Remove(path);
        _contents.Remove(path);
        return this;
    }

    public FileSystemEntry? GetEntry(string path) => _entries.GetValueOrDefault(path.TrimEnd('\\'));

    public string? ReadSmallTextFile(string path, int maxBytes) =>
        _contents.TryGetValue(path, out var content) && content.Length <= maxBytes ? content : null;

    public IEnumerable<FileSystemEntry> EnumerateEntries(string directory)
    {
        var prefix = directory.TrimEnd('\\') + "\\";
        return _entries.Values
            .Where(e => e.FullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                        !e.FullPath[prefix.Length..].Contains('\\', StringComparison.Ordinal))
            .ToList();
    }

    private void AddParents(string path)
    {
        var parent = Path.GetDirectoryName(path);
        while (!string.IsNullOrEmpty(parent) && !_entries.ContainsKey(parent) && Path.GetPathRoot(parent) != parent)
        {
            var time = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
            _entries[parent] = new FileSystemEntry(parent, true, 0, FileAttributes.Directory, time, time);
            parent = Path.GetDirectoryName(parent);
        }
    }
}
