using SsayCare.Client;
using SsayCare.Client.Settings;

namespace SsayCare.Tray;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Oturum başına tek tray süreci; ikinci başlatma sessizce çıkar.
        using var instance = new Mutex(initiallyOwned: true, UiProcesses.TrayInstanceName, out var created);
        if (!created)
        {
            return;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => LogError(e.Exception);
        ApplicationConfiguration.Initialize();

        using var settings = new SettingsStore(SettingsStore.DefaultPath);
        UiCulture.Apply(settings.Current.Language);
        using var context = new TrayContext(settings);
        Application.Run(context);
    }

    /// <summary>Beklenmeyen UI hatası yerel log'a yazılır; tray süreci düşmez (yüzen buton kullanıcının tek erişim noktası olabilir).</summary>
    private static void LogError(Exception exception)
    {
        try
        {
            var log = Path.Combine(Path.GetDirectoryName(SettingsStore.DefaultPath)!, "tray-errors.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.AppendAllText(log, $"{DateTimeOffset.Now:O} {exception}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Log yazılamıyorsa yapılacak bir şey yok; süreç ayakta kalır.
        }
    }
}
