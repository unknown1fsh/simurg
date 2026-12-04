using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SsayCare.App.ViewModels;

/// <summary>
/// Bu süreçte (kullanıcı yetkisiyle) çalışan araç sekmelerinin tabanı: tek seferde bir iş, iptal ve canlı çıktı satırı.
/// </summary>
public abstract partial class ToolViewModel(string titleKey) : PageViewModel(titleKey)
{
    private CancellationTokenSource? _cancel;

    [ObservableProperty]
    public partial string? Output { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsRunning { get; set; }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Cancel() => _cancel?.Cancel();

    protected Task RunToolAsync(Func<CancellationToken, Task> work) => RunAsync(async () =>
    {
        using var cancel = new CancellationTokenSource();
        _cancel = cancel;
        IsRunning = true;
        OnRunningChanged();
        try
        {
            await work(cancel.Token);
        }
        finally
        {
            IsRunning = false;
            _cancel = null;
            OnRunningChanged();
        }
    });

    /// <summary>İş başladığında ve bittiğinde komutların CanExecute durumunu tazelemek için.</summary>
    protected virtual void OnRunningChanged()
    {
    }
}

/// <summary>
/// <see cref="Progress{T}"/> bağlam yoksa iletileri iş parçacığı havuzuna dağıtır; geciken bir ileti iş bittikten sonra
/// son sonucu ezmesin diye <see cref="Complete"/> sonrası gelenler bırakılır.
/// </summary>
public sealed class GuardedProgress<T> : IProgress<T>
{
    private readonly Lock _gate = new();
    private readonly IProgress<T> _inner;
    private bool _finished;

    public GuardedProgress(Action<T> report)
    {
        _inner = new Progress<T>(value =>
        {
            lock (_gate)
            {
                if (!_finished)
                {
                    report(value);
                }
            }
        });
    }

    public void Report(T value) => _inner.Report(value);

    public void Complete()
    {
        lock (_gate)
        {
            _finished = true;
        }
    }
}
