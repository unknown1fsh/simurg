using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client.Tools;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>Kapatma zamanlayıcısı, Geri Dönüşüm Kutusu ve sistem geri yükleme kısayolları.</summary>
public sealed partial class SystemToolsViewModel(PowerTimer power, IShellTools shell, IDialogService dialogs) : ToolViewModel("tools.tab")
{
    private const int AlreadyPending = 1190;

    public IReadOnlyList<Choice<PowerTimerAction>> PowerActions { get; } =
        [.. Enum.GetValues<PowerTimerAction>().Select(static a => new Choice<PowerTimerAction>(a, Loc.Get("tools.power." + a)))];

    public IReadOnlyList<int> Minutes { get; } = [5, 15, 30, 60, 90, 120, 180, 360];

    [ObservableProperty]
    public partial PowerTimerAction PowerAction { get; set; }

    [ObservableProperty]
    public partial int DelayMinutes { get; set; } = 60;

    [ObservableProperty]
    public partial string? RecycleBinText { get; set; }

    public override Task OnShownAsync() => RunAsync(RefreshBinAsync);

    [RelayCommand]
    private Task StartPowerTimerAsync() => RunAsync(async () =>
    {
        var action = Loc.Get("tools.power." + PowerAction);
        if (!dialogs.Confirm(Loc.Format("tools.power.confirm", action, DelayMinutes)))
        {
            return;
        }

        var code = await power.StartAsync(PowerAction, DelayMinutes, Loc.Format("tools.power.message", action, DelayMinutes), CancellationToken.None);
        Output = code switch
        {
            0 => Loc.Format("tools.power.started", action, DateTime.Now.AddMinutes(DelayMinutes).ToString("t", CultureInfo.CurrentCulture)),
            AlreadyPending => Loc.Get("tools.power.pending"),
            _ => Loc.Format("tools.power.failed", code),
        };
    });

    [RelayCommand]
    private Task CancelPowerTimerAsync() => RunAsync(async () =>
        Output = Loc.Get(await power.CancelAsync(CancellationToken.None) == 0 ? "tools.power.cancelled" : "tools.power.none"));

    [RelayCommand]
    private Task EmptyRecycleBinAsync() => RunAsync(async () =>
    {
        // Onayı Windows sorar; kabuk penceresi UI iş parçacığını ister.
        shell.EmptyRecycleBin();
        await RefreshBinAsync();
    });

    [RelayCommand]
    private void OpenSystemProtection() => Output = shell.OpenSystemProtection() ? null : Loc.Get("toolbox.sandbox.failed");

    [RelayCommand]
    private void OpenSystemRestore() => Output = shell.OpenSystemRestore() ? null : Loc.Get("toolbox.sandbox.failed");

    private async Task RefreshBinAsync() =>
        RecycleBinText = await Task.Run(shell.RecycleBinSize) is { } size
            ? Loc.Format("tools.bin.size", size.Items, Loc.Bytes(size.Bytes))
            : Loc.Get("tools.bin.unknown");
}

public sealed partial class PasswordGeneratorViewModel : PageViewModel
{
    private readonly Action<string> _copySecret;

    public PasswordGeneratorViewModel(Action<string> copySecret)
        : base("password.tab")
    {
        _copySecret = copySecret;
        Generate();
    }

    public static double MinLength => PasswordGenerator.MinLength;

    public static double MaxLength => PasswordGenerator.MaxLength;

    [ObservableProperty]
    public partial int Length { get; set; } = 20;

    [ObservableProperty]
    public partial bool Upper { get; set; } = true;

    [ObservableProperty]
    public partial bool Digits { get; set; } = true;

    [ObservableProperty]
    public partial bool Symbols { get; set; } = true;

    [ObservableProperty]
    public partial bool AvoidAmbiguous { get; set; } = true;

    [ObservableProperty]
    public partial string Password { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? StrengthText { get; set; }

    /// <summary>Parola sayfadan ayrılınca bellekte görünür kalmaz; dönünce yenisi üretilir.</summary>
    public override void OnHidden() => Password = string.Empty;

    public override Task OnShownAsync()
    {
        Generate();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void Generate()
    {
        var options = new PasswordOptions(Length, Upper, Digits, Symbols, AvoidAmbiguous);
        Password = PasswordGenerator.Generate(options);
        StrengthText = Loc.Format("password.strength", PasswordGenerator.EntropyBits(options));
    }

    [RelayCommand]
    private void Copy()
    {
        _copySecret(Password);
        StatusText = Loc.Get("password.copied");
    }

    partial void OnLengthChanged(int value) => Generate();

    partial void OnUpperChanged(bool value) => Generate();

    partial void OnDigitsChanged(bool value) => Generate();

    partial void OnSymbolsChanged(bool value) => Generate();

    partial void OnAvoidAmbiguousChanged(bool value) => Generate();
}

public sealed record SiteNotificationRow(SiteNotification Site, string Name, string Source);

/// <summary>Bildirim gönderebilen siteler; "Engelle" tarayıcının kendi ayarını yazar (ADR-0024 §5).</summary>
public sealed partial class SiteNotificationsViewModel(SiteNotifications notifications) : PageViewModel("site-notifications.tab")
{
    public ObservableCollection<SiteNotificationRow> Sites { get; } = [];

    public override Task OnShownAsync() => RunAsync(async () =>
    {
        StatusText = null;
        await RefreshAsync();
    });

    [RelayCommand]
    private Task BlockAsync(SiteNotificationRow row) => RunAsync(async () =>
    {
        var outcome = await Task.Run(() => notifications.BlockSite(row.Site));
        await RefreshAsync();
        StatusText = Loc.Format("site-notifications.outcome." + outcome, row.Name, row.Site.Browser.Name);
    });

    private async Task RefreshAsync()
    {
        var sites = await Task.Run(notifications.List);
        Sites.Clear();
        foreach (var site in sites)
        {
            Sites.Add(new SiteNotificationRow(site, site.Site, $"{site.Browser.Name} · {site.Profile}"));
        }

        if (Sites.Count == 0)
        {
            StatusText = Loc.Get("site-notifications.none");
        }
    }
}

public sealed record DetailRow(string Name, string Value);

/// <summary>İşletim sistemi bilgileri. Ürün anahtarı yalnızca istenince gösterilir ve kopyaya/dosyaya girmez.</summary>
public sealed partial class SystemDetailsViewModel(Func<IReadOnlyList<SystemDetail>> read, Func<string?> readKey, Action<string> copy, IDialogService dialogs)
    : PageViewModel("monitoring.system.tab")
{
    public ObservableCollection<DetailRow> Rows { get; } = [];

    [ObservableProperty]
    public partial string? ProductKey { get; set; }

    public override Task OnShownAsync() => RunAsync(async () =>
    {
        var details = await Task.Run(read);
        Rows.Clear();
        foreach (var detail in details)
        {
            Rows.Add(new DetailRow(Loc.Get("monitoring.system." + detail.Key), detail.Value));
        }
    });

    public override void OnHidden() => ProductKey = null;

    [RelayCommand]
    private void ShowProductKey() => ProductKey = readKey() ?? Loc.Get("monitoring.system.key.missing");

    [RelayCommand]
    private void Copy()
    {
        copy(AsText());
        StatusText = Loc.Get("monitoring.system.copied");
    }

    [RelayCommand]
    private Task ExportAsync() => RunAsync(async () =>
    {
        if (dialogs.PickSaveFile("simurg-system.txt") is { } path)
        {
            await File.WriteAllTextAsync(path, AsText());
            StatusText = Loc.Format("cli.written", path);
        }
    });

    private string AsText() => string.Join(Environment.NewLine, Rows.Select(static r => $"{r.Name}: {r.Value}"));
}

public sealed partial class ActivityTimelineViewModel(Func<CancellationToken, Task<IReadOnlyList<Activity>>> read) : PageViewModel("monitoring.activity.tab")
{
    private IReadOnlyList<Activity> _all = [];

    public ObservableCollection<DetailRow> Rows { get; } = [];

    /// <summary><c>null</c> = tümü.</summary>
    public IReadOnlyList<Choice<ActivityKind?>> Kinds { get; } =
    [
        new(null, Loc.Get("monitoring.activity.all")),
        .. Enum.GetValues<ActivityKind>().Select(static k => new Choice<ActivityKind?>(k, Loc.Get("monitoring.activity." + k))),
    ];

    [ObservableProperty]
    public partial Choice<ActivityKind?>? Kind { get; set; }

    public override Task OnShownAsync() => RunAsync(async () =>
    {
        _all = await read(CancellationToken.None);
        Kind ??= Kinds[0];
        Show();
    });

    partial void OnKindChanged(Choice<ActivityKind?>? value) => Show();

    private void Show()
    {
        Rows.Clear();
        foreach (var a in _all.Where(a => Kind?.Value is null || a.Kind == Kind.Value))
        {
            var kind = Loc.Get("monitoring.activity." + a.Kind);
            Rows.Add(new DetailRow(a.When?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? Loc.Get("monitoring.activity.no-date"), a.Subject is null ? kind : $"{kind}: {a.Subject}"));
        }
    }
}
