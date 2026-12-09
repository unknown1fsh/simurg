using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client.Automation;
using SsayCare.Localization;
using SsayCare.Rules;

namespace SsayCare.App.ViewModels;

public sealed record ProfileRow(MaintenanceProfile Profile, string Name, string Actions);

/// <summary>
/// Profiller ve zamanlanmış bakım (ADR-0021 §5-6). Profil çalıştırmak onay ister ve yalnızca varsayılan, Low ve altı
/// bulguları uygular; gerisi "gözden geçir" olarak listelenir. Zamanlanmış görev yalnızca Hızlı Temizlik çalıştırır.
/// </summary>
public sealed partial class AutomationViewModel(ProfileStore store, ProfileRunner runner, ScheduledMaintenance scheduler, IDialogService dialogs)
    : PageViewModel("automation.tab")
{
    public ObservableCollection<ProfileRow> Profiles { get; } = [];

    public ObservableCollection<string> RunLines { get; } = [];

    public IReadOnlyList<Choice<ScheduleTrigger>> Triggers { get; } =
    [
        new(ScheduleTrigger.Daily, Loc.Get("automation.trigger.daily")),
        new(ScheduleTrigger.Weekly, Loc.Get("automation.trigger.weekly")),
        new(ScheduleTrigger.Monthly, Loc.Get("automation.trigger.monthly")),
        new(ScheduleTrigger.Logon, Loc.Get("automation.trigger.logon")),
        new(ScheduleTrigger.Idle, Loc.Get("automation.trigger.idle")),
    ];

    public IReadOnlyList<Choice<DayOfWeek>> Days { get; } =
        [.. Enum.GetValues<DayOfWeek>().Select(static d => new Choice<DayOfWeek>(d, CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(d)))];

    public IReadOnlyList<int> Hours { get; } = [.. Enumerable.Range(0, 24)];

    [ObservableProperty]
    public partial ScheduleTrigger Trigger { get; set; } = ScheduleTrigger.Weekly;

    [ObservableProperty]
    public partial DayOfWeek Day { get; set; } = DayOfWeek.Sunday;

    [ObservableProperty]
    public partial int Hour { get; set; } = 12;

    [ObservableProperty]
    public partial bool ShutDownAfter { get; set; }

    [ObservableProperty]
    public partial string? ScheduleText { get; set; }

    public bool IsWeekly => Trigger == ScheduleTrigger.Weekly;

    public bool HasHour => Trigger is ScheduleTrigger.Daily or ScheduleTrigger.Weekly or ScheduleTrigger.Monthly;

    public override Task OnShownAsync() => RunAsync(async () =>
    {
        LoadProfiles();
        await RefreshScheduleAsync();
    });

    [RelayCommand]
    private Task RunProfileAsync(ProfileRow row) => RunAsync(async () =>
    {
        if (!dialogs.Confirm(Loc.Format("automation.run-confirm", row.Name, row.Profile.Actions.Count)))
        {
            return;
        }

        var result = await runner.RunAsync(row.Profile, null, CancellationToken.None);
        RunLines.Clear();
        foreach (var item in result.Items)
        {
            RunLines.Add(Loc.Format("automation.outcome." + item.Outcome, ActionName(item.Action.Value), Loc.Bytes(item.BytesFreed), item.Findings ?? 0, item.ErrorCode ?? string.Empty));
        }

        StatusText = Loc.Format("automation.run-done", row.Name, Loc.Bytes(result.BytesFreed));
    }, "automation.running");

    [RelayCommand]
    private Task ImportAsync() => RunAsync(async () =>
    {
        var picked = dialogs.PickFiles();
        if (picked.Count == 0)
        {
            return;
        }

        var count = await Task.Run(() => store.Import(picked[0]));
        LoadProfiles();
        StatusText = Loc.Format("automation.imported", count);
    });

    [RelayCommand]
    private Task ExportAsync() => RunAsync(async () =>
    {
        if (dialogs.PickSaveFile("ssaycare-profiles.json") is not { } path)
        {
            return;
        }

        await Task.Run(() => store.Export(path));
        StatusText = Loc.Get("automation.exported");
    });

    [RelayCommand]
    private Task ScheduleAsync() => RunAsync(async () =>
    {
        var code = await scheduler.ScheduleAsync(new ScheduleOptions(Trigger, Day, Hour, ShutDownAfter && HasHour), CancellationToken.None);
        StatusText = code == 0 ? null : Loc.Format("automation.schedule.failed", code);
        await RefreshScheduleAsync();
    });

    [RelayCommand]
    private Task UnscheduleAsync() => RunAsync(async () =>
    {
        await scheduler.RemoveAsync(CancellationToken.None);
        await RefreshScheduleAsync();
    });

    partial void OnTriggerChanged(ScheduleTrigger value)
    {
        OnPropertyChanged(nameof(IsWeekly));
        OnPropertyChanged(nameof(HasHour));
    }

    private async Task RefreshScheduleAsync() =>
        ScheduleText = Loc.Get(await scheduler.IsScheduledAsync(CancellationToken.None) ? "automation.schedule.on" : "automation.schedule.off");

    private void LoadProfiles()
    {
        Profiles.Clear();
        foreach (var profile in store.All())
        {
            var name = profile.Name ?? Loc.Get(profile.NameKey);
            var actions = string.Join(", ", profile.Actions.Select(static a => ActionName(a.Value)));
            Profiles.Add(new ProfileRow(profile, name, actions));
        }
    }

    private static string ActionName(string id) => Loc.Has(id + ".title", CultureInfo.CurrentUICulture) ? Loc.Get(id + ".title") : id;
}
