using CommunityToolkit.Mvvm.ComponentModel;
using SsayCare.App.Services;
using SsayCare.Client;
using SsayCare.Client.Settings;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>Sol navigasyondaki her sayfanın tabanı: başlık, meşguliyet ve kullanıcı dilinde hata metni.</summary>
public abstract partial class PageViewModel(string titleKey) : ObservableObject
{
    public string Title { get; } = Loc.Get(titleKey);

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string? StatusText { get; set; }

    [ObservableProperty]
    public partial string? ErrorText { get; set; }

    /// <summary>Sayfa her gösterildiğinde çağrılır; uzun işler yapmaz, yalnızca durumu tazeler.</summary>
    public virtual Task OnShownAsync() => Task.CompletedTask;

    /// <summary>Sayfa ekrandan çıktığında çağrılır: periyodik örnekleme burada durur (CLAUDE.md §6.8).</summary>
    public virtual void OnHidden()
    {
    }

    /// <summary>Engine çağrısını hata metnine çeviren ortak sarmalayıcı: istisna UI'a sızmaz, kullanıcıya anlamlı sonuç döner.</summary>
    protected async Task RunAsync(Func<Task> work, string? busyTextKey = null)
    {
        ArgumentNullException.ThrowIfNull(work);
        IsBusy = true;
        ErrorText = null;
        StatusText = busyTextKey is null ? null : Loc.Get(busyTextKey);
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
            StatusText = Loc.Get("outcome.Cancelled");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorText = Client.ErrorText.For(ex);
        }
        finally
        {
            IsBusy = false;
            if (busyTextKey is not null && StatusText == Loc.Get(busyTextKey))
            {
                StatusText = null;
            }
        }
    }
}

/// <summary>Henüz uygulanmamış bölümler (Faz 2+): boş vaat yok, sadece hangi sürümde geleceği.</summary>
public sealed class ComingSoonViewModel(string titleKey) : PageViewModel(titleKey)
{
    public string Message { get; } = Loc.Get("page.coming-soon");
}

/// <summary>Sekmeli sayfa (Gizlilik): her sekme kendi sayfa modelidir ve yalnızca gösterildiğinde yüklenir.</summary>
public sealed partial class TabbedPageViewModel(string titleKey, IReadOnlyList<PageViewModel> tabs) : PageViewModel(titleKey)
{
    public IReadOnlyList<PageViewModel> Tabs { get; } = tabs;

    [ObservableProperty]
    public partial PageViewModel? SelectedTab { get; set; } = tabs.Count > 0 ? tabs[0] : null;

    public override Task OnShownAsync() => SelectedTab?.OnShownAsync() ?? Task.CompletedTask;

    public override void OnHidden() => SelectedTab?.OnHidden();

    partial void OnSelectedTabChanging(PageViewModel? value) => SelectedTab?.OnHidden();

    partial void OnSelectedTabChanged(PageViewModel? value)
    {
        if (value is not null)
        {
            _ = value.OnShownAsync();
        }
    }
}
