using System.Text.Json;
using System.Text.Json.Serialization;

namespace SsayCare.Client.Settings;

public interface ISettingsStore
{
    AppSettings Current { get; }

    event EventHandler<AppSettings>? Changed;

    /// <summary>Dosyadaki en güncel ayarlara <paramref name="change"/> uygulanır ve kaydedilir (süreçler arası oku-değiştir-yaz).</summary>
    void Update(Func<AppSettings, AppSettings> change);
}

/// <summary>
/// Ayarları JSON olarak saklar. İki süreç (ana pencere ve tray) aynı dosyaya yazar (ADR-0017):
/// <list type="bullet">
/// <item>Her yazma oturum genelindeki mutex altında dosyayı yeniden okur, değişikliği uygular, atomik yazar
/// (geçici dosya + değiştir). Biri diğerinin değişikliğini ezmez, yarım yazılmış dosya kalmaz.</item>
/// <item>Diğer sürecin yazdığı değişiklik <see cref="WatchForExternalChanges"/> ile alınır ve <see cref="Changed"/> olarak yayılır.</item>
/// <item>Bozuk/okunamayan dosya açılışta varsayılanlarla açılır ve kenara alınır. Uygulama ayar dosyası yüzünden düşmez.</item>
/// </list>
/// </summary>
public sealed class SettingsStore : ISettingsStore, IDisposable
{
    public const string DefaultLockName = @"Local\SsayCare.Settings";

    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ReloadDelay = TimeSpan.FromMilliseconds(150);

    private readonly string _path;
    private readonly string _lockName;
    private FileSystemWatcher? _watcher;
    private Timer? _reloadTimer;
    private SynchronizationContext? _context;

    public SettingsStore(string path, string lockName = DefaultLockName)
    {
        _path = path;
        _lockName = lockName;
        Current = Load(path);
    }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SsayCare", "settings.json");

    public AppSettings Current { get; private set; }

    public event EventHandler<AppSettings>? Changed;

    public void Update(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        AppSettings updated;
        using (var mutex = new Mutex(false, _lockName))
        {
            var owned = Acquire(mutex);
            try
            {
                var latest = TryRead(_path) ?? Current;
                updated = Normalize(change(latest));
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var temp = _path + ".tmp";
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(updated, SettingsJsonContext.Default.AppSettings));
                File.Move(temp, _path, overwrite: true);
            }
            finally
            {
                if (owned)
                {
                    mutex.ReleaseMutex();
                }
            }
        }

        Publish(updated);
    }

    /// <summary>
    /// Başka sürecin yazdığı değişiklikleri izler. Olaylar çağıranın eşitleme bağlamında (UI iş parçacığı) yayılır.
    /// Kendi yazdığımız değişiklik değer eşitliği sayesinde ikinci kez yayılmaz.
    /// </summary>
    public void WatchForExternalChanges()
    {
        if (_watcher is not null)
        {
            return;
        }

        _context = SynchronizationContext.Current;
        var directory = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(directory);
        _reloadTimer = new Timer(_ => Post(Reload), null, Timeout.Infinite, Timeout.Infinite);
        _watcher = new FileSystemWatcher(directory, Path.GetFileName(_path))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
        };
        _watcher.Changed += (_, _) => ScheduleReload();
        _watcher.Created += (_, _) => ScheduleReload();
        _watcher.Renamed += (_, _) => ScheduleReload();
        _watcher.EnableRaisingEvents = true;
    }

    /// <summary>Dosyayı yeniden okur; değiştiyse <see cref="Changed"/> yayılır. Okunamazsa mevcut değer korunur.</summary>
    public void Reload()
    {
        if (TryRead(_path) is { } latest)
        {
            Publish(latest);
        }
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _reloadTimer?.Dispose();
    }

    private void ScheduleReload() => _reloadTimer?.Change(ReloadDelay, Timeout.InfiniteTimeSpan);

    private void Post(Action action)
    {
        if (_context is null)
        {
            action();
        }
        else
        {
            _context.Post(_ => action(), null);
        }
    }

    private void Publish(AppSettings settings)
    {
        if (settings == Current)
        {
            return;
        }

        Current = settings;
        Changed?.Invoke(this, settings);
    }

    private static bool Acquire(Mutex mutex)
    {
        try
        {
            // Zaman aşımında kilitsiz devam edilir: ayar yazımı kullanıcı eylemidir, takılı kalmamalı. En kötü durumda son yazan kazanır.
            return mutex.WaitOne(LockTimeout);
        }
        catch (AbandonedMutexException)
        {
            // Diğer süreç kilitliyken öldü; yazma atomik olduğu için dosya tutarlıdır, kilit artık bizde.
            return true;
        }
    }

    private static AppSettings Normalize(AppSettings settings) =>
        settings with { FloatingButton = (settings.FloatingButton ?? new FloatingButtonSettings()).Normalize() };

    private static AppSettings? TryRead(string path)
    {
        try
        {
            return File.Exists(path) ? Normalize(JsonSerializer.Deserialize(File.ReadAllBytes(path), SettingsJsonContext.Default.AppSettings) ?? new AppSettings()) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static AppSettings Load(string path)
    {
        if (!File.Exists(path))
        {
            return new AppSettings();
        }

        if (TryRead(path) is { } loaded)
        {
            return loaded;
        }

        TryMoveAside(path);
        return new AppSettings();
    }

    private static void TryMoveAside(string path)
    {
        try
        {
            File.Move(path, path + ".corrupt", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Kenara alınamadıysa bir sonraki kayıt üzerine yazar.
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
