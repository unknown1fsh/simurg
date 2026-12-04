using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SsayCare.App.Services;

public interface ISettingsStore
{
    AppSettings Current { get; }

    event EventHandler<AppSettings>? Changed;

    void Save(AppSettings settings);
}

/// <summary>
/// Ayarları JSON olarak saklar. Yazma atomiktir (geçici dosya + değiştir): yarım yazılmış dosya bırakılmaz.
/// Bozuk/okunamayan dosya varsayılanlarla açılır ve kenara alınır; uygulama açılışı asla ayar dosyası yüzünden düşmez.
/// </summary>
public sealed class SettingsStore : ISettingsStore
{
    private readonly string _path;

    public SettingsStore(string path)
    {
        _path = path;
        Current = Load(path);
    }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SsayCare", "settings.json");

    public AppSettings Current { get; private set; }

    public event EventHandler<AppSettings>? Changed;

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings = settings with { FloatingButton = settings.FloatingButton.Normalize() };
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(settings, SettingsJsonContext.Default.AppSettings));
        File.Move(temp, _path, overwrite: true);
        Current = settings;
        Changed?.Invoke(this, settings);
    }

    private static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new AppSettings();
            }

            var loaded = JsonSerializer.Deserialize(File.ReadAllBytes(path), SettingsJsonContext.Default.AppSettings) ?? new AppSettings();
            return loaded with { FloatingButton = (loaded.FloatingButton ?? new FloatingButtonSettings()).Normalize() };
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            TryMoveAside(path);
            return new AppSettings();
        }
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
