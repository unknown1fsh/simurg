using System.ComponentModel;
using System.Runtime.CompilerServices;
using SsayCare.Ipc.Protocol;
using SsayCare.Localization;

namespace SsayCare.Client;

/// <summary>
/// Tek tık hızlı temizlik (yüzen buton, tray, Kontrol Paneli). Kapsamı Engine belirler (<c>maintenance.quick-clean</c>:
/// yalnızca Safe). Burada yalnızca aynı süreçte eşzamanlı ikinci çalıştırma engellenir ve sonuç bildirilir.
/// <see cref="INotifyPropertyChanged"/> elle uygulanır: WinForms tray süreci MVVM kütüphanesi taşımaz (ADR-0017).
/// </summary>
public sealed class QuickCleanService(IEngineGateway engine, IUserNotifier? notifier = null) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsRunning
    {
        get;
        private set => Set(ref field, value);
    }

    public string? LastResult
    {
        get;
        private set => Set(ref field, value);
    }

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

        notifier?.Notify(LastResult);
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
