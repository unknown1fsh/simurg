using CommunityToolkit.Mvvm.ComponentModel;
using SsayCare.Ipc.Protocol;
using SsayCare.Localization;

namespace SsayCare.App.Services;

/// <summary>
/// Yüzen buton, tray ve Kontrol Paneli'nin paylaştığı tek tık hızlı temizlik. Kapsamı Engine belirler
/// (<c>maintenance.quick-clean</c>: yalnızca Safe); burada yalnızca eşzamanlı ikinci çalıştırma engellenir ve sonuç bildirilir.
/// </summary>
public sealed partial class QuickCleanService(IEngineGateway engine, IUserNotifier notifier) : ObservableObject
{
    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    [ObservableProperty]
    public partial string? LastResult { get; private set; }

    public async Task RunAsync()
    {
        if (IsRunning)
        {
            return;
        }

        IsRunning = true;
        LastResult = Loc.Get("fab.quick-clean.running");
        try
        {
            var result = await engine.SendAsync<QuickCleanResult>(new QuickCleanCommand(), null, CancellationToken.None);
            LastResult = result.BytesFreed > 0
                ? Loc.Format("fab.quick-clean.done", Loc.Bytes(result.BytesFreed))
                : Loc.Get("fab.quick-clean.none");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LastResult = ErrorText.For(ex);
        }
        finally
        {
            IsRunning = false;
        }

        notifier.Notify(LastResult);
    }
}
