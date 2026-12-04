using SsayCare.Ipc.Client;
using SsayCare.Localization;

namespace SsayCare.App.Services;

/// <summary>Onay ve bilgi diyalogları; ViewModel'ler pencere görmez (testte sahte uygulanır).</summary>
public interface IDialogService
{
    bool Confirm(string message);
}

/// <summary>Kısa bildirim (tray balonu). Bildirim yoksa sessizce yutulur; hiçbir iş akışı bildirime bağlı değildir.</summary>
public interface IUserNotifier
{
    void Notify(string message);
}

/// <summary>Hata kodlarını kullanıcı dilinde, aksiyon önerili metne çevirir (CLAUDE.md §8).</summary>
public static class ErrorText
{
    public static string For(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is EngineCommandException engine)
        {
            var key = "error." + engine.Code;
            var text = Loc.Get(key);
            return text == key ? Loc.Format("error.unknown", engine.Code) : text;
        }

        return Loc.Format("error.unknown", exception.GetType().Name);
    }
}
