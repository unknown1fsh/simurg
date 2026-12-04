using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client;
using SsayCare.Client.Settings;
using SsayCare.Core.Changes;
using SsayCare.Core.Primitives;
using SsayCare.Ipc.Protocol;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>
/// Geri Al zaman çizelgesi (CLAUDE.md §5.8). Geri alınamayan adımlar (kalıcı silinen önbellek) açıkça söylenir;
/// "Geri al" düğmesi bunu gizleyip her şeyi geri getiriyormuş gibi davranmaz.
/// </summary>
public sealed partial class HistoryViewModel(IEngineGateway engine, IDialogService dialogs) : PageViewModel("nav.history")
{
    public ObservableCollection<ChangesetViewModel> Changesets { get; } = [];

    public string IrreversibleNotice { get; } = Loc.Get("history.irreversible");

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    public override Task OnShownAsync() => RefreshAsync();

    [RelayCommand]
    private Task RefreshAsync() => RunAsync(async () =>
    {
        var interrupted = (await engine.SendAsync<ChangesetListResult>(new ListInterruptedCommand(), null, CancellationToken.None)).Changesets;
        var recent = (await engine.SendAsync<ChangesetListResult>(new ListChangesetsCommand(100), null, CancellationToken.None)).Changesets;
        var interruptedIds = interrupted.Select(static c => c.Id).ToHashSet();

        Changesets.Clear();
        foreach (var summary in interrupted.Concat(recent.Where(c => !interruptedIds.Contains(c.Id))))
        {
            Changesets.Add(new ChangesetViewModel(summary, interruptedIds.Contains(summary.Id), RollbackAsync));
        }

        IsEmpty = Changesets.Count == 0;
    });

    private Task RollbackAsync(ChangesetViewModel changeset) => RunAsync(async () =>
    {
        if (!dialogs.Confirm($"{changeset.Title} — {changeset.When}\n{IrreversibleNotice}"))
        {
            return;
        }

        var result = (await engine.SendAsync<RollbackCommandResult>(new RollbackCommand(changeset.Id), null, CancellationToken.None)).Result;
        await RefreshAsync();
        StatusText = Loc.Format("history.rolled-back", result.RolledBack, result.Failed, result.NotReversible);
    });
}

public sealed class ChangesetViewModel
{
    public ChangesetViewModel(ChangesetSummary summary, bool interrupted, Func<ChangesetViewModel, Task> rollback)
    {
        ArgumentNullException.ThrowIfNull(summary);
        Id = summary.Id;
        var titleKey = summary.Action.Value + ".title";
        Title = Loc.Get(titleKey) is var title && title != titleKey ? title : summary.Action.Value;
        When = summary.StartedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        Outcome = interrupted
            ? Loc.Get("history.interrupted")
            : summary.Outcome is { } outcome ? Loc.Get("outcome." + outcome) : Loc.Get("outcome.Running");
        Entries = Loc.Format("history.entries", summary.EntryCount);
        IsInterrupted = interrupted;
        CanRollBack = interrupted || (summary.EntryCount > 0 && summary.Outcome is not (null or ChangesetOutcome.RolledBack));
        RollbackCommand = new AsyncRelayCommand(() => rollback(this), () => CanRollBack);
    }

    public ChangesetId Id { get; }

    public string Title { get; }

    public string When { get; }

    public string Outcome { get; }

    public string Entries { get; }

    public bool IsInterrupted { get; }

    public bool CanRollBack { get; }

    public IAsyncRelayCommand RollbackCommand { get; }
}
