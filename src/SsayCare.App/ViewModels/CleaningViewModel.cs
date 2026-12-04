using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client;
using SsayCare.Client.Settings;
using SsayCare.Core.Actions;
using SsayCare.Core.Findings;
using SsayCare.Core.Primitives;
using SsayCare.Ipc.Protocol;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>
/// Temizlik sayfası: Analiz → Önizle → Uygula. Hangi dosyanın silineceğine, riskine ve geri alınabilirliğine Engine
/// karar verir; burada yalnızca kullanıcının seçimi toplanır ve sunulur.
/// </summary>
public sealed partial class CleaningViewModel : PageViewModel, IDisposable
{
    private readonly IEngineGateway _engine;
    private readonly IDialogService _dialogs;
    private readonly ISettingsStore _settings;
    private CancellationTokenSource? _cancel;

    public CleaningViewModel(IEngineGateway engine, IDialogService dialogs, ISettingsStore settings)
        : base("nav.cleaning")
    {
        _engine = engine;
        _dialogs = dialogs;
        _settings = settings;
        _settings.Changed += (_, _) => ApplyVisibility();
    }

    public ObservableCollection<CleaningActionViewModel> Actions { get; } = [];

    public ObservableCollection<string> Warnings { get; } = [];

    public ObservableCollection<string> PreviewLines { get; } = [];

    public ObservableCollection<string> Results { get; } = [];

    [ObservableProperty]
    public partial string? HiddenNotice { get; set; }

    [ObservableProperty]
    public partial string? SelectionSummary { get; set; }

    [ObservableProperty]
    public partial string? PreviewTitle { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviewCommand), nameof(ApplyCommand))]
    public partial bool HasFindings { get; set; }

    public override async Task OnShownAsync()
    {
        if (Actions.Count == 0 && !IsBusy)
        {
            await LoadCatalogAsync();
        }
    }

    [RelayCommand]
    private Task LoadCatalogAsync() => RunAsync(async () =>
    {
        var catalog = await _engine.SendAsync<CatalogResult>(new GetCatalogCommand(), null, CancellationToken.None);
        Actions.Clear();
        var isAdmin = _engine.Session?.IsAdministrator ?? false;
        foreach (var descriptor in catalog.Actions.Where(static d => d.Category == ActionCategory.Cleaning))
        {
            var action = new CleaningActionViewModel(descriptor, isAdmin);
            action.SelectionChanged += (_, _) => UpdateSelection();
            Actions.Add(action);
        }

        ApplyVisibility();
    });

    [RelayCommand]
    private Task AnalyzeAsync() => RunAsync(async () =>
    {
        ResetResults();
        using var cancel = BeginOperation();
        foreach (var action in Actions.Where(static a => a.IsVisible && a.IsIncluded && a.CanRun))
        {
            action.SetAnalysis(null);
            var result = await _engine.SendAsync<AnalyzeResult>(new AnalyzeCommand(action.Descriptor.Id, new AnalyzeOptions()), Progress(), cancel.Token);
            action.SetAnalysis(result.Analysis);
            foreach (var warning in result.Analysis.Warnings)
            {
                Warnings.Add(Loc.Text(warning.Message));
            }
        }

        UpdateSelection();
        if (!HasFindings)
        {
            StatusText = Loc.Get("cleaning.nothing-found");
        }
    }, "cleaning.analyzing");

    [RelayCommand(CanExecute = nameof(HasFindings))]
    private Task PreviewAsync() => RunAsync(async () =>
    {
        using var cancel = BeginOperation();
        await LoadPreviewAsync(cancel.Token);
    });

    /// <summary>
    /// Önizleme her uygulamadan önce yeniden alınır: kullanıcı ne silineceğini görmeden kalıcı silme onayı istenmez
    /// ve onay metnindeki sayı Engine'in gerçek planından gelir.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasFindings))]
    private Task ApplyAsync() => RunAsync(async () =>
    {
        using var cancel = BeginOperation();
        var permanent = await LoadPreviewAsync(cancel.Token);
        if (permanent > 0 && !_dialogs.Confirm(Loc.Format("dialog.irreversible", permanent)))
        {
            return;
        }

        StatusText = Loc.Get("cleaning.applying");
        Results.Clear();
        long freed = 0;
        foreach (var action in Actions.Where(static a => a.Analysis is not null && a.SelectedFindingIds.Count > 0).ToList())
        {
            var irreversible = action.Descriptor.Reversibility == Reversibility.Irreversible;
            try
            {
                var applied = await _engine.SendAsync<ApplyCommandResult>(
                    new ApplyCommand(action.Analysis!.Id, action.SelectedFindingIds, new ApplyOptions(AcknowledgeIrreversible: irreversible)),
                    Progress(),
                    cancel.Token);
                freed += applied.Result.TotalBytesFreed;
                foreach (var item in applied.Result.Items.Where(static i => i.Message is not null))
                {
                    Results.Add($"{action.Title}: {Loc.Text(item.Message!)}");
                }
            }
            catch (Ipc.Client.EngineCommandException ex)
            {
                // Bir eylemin reddi (ör. geri yükleme noktası alınamadı) diğerlerini durdurmaz; her biri ayrı changeset.
                Results.Add($"{action.Title}: {Client.ErrorText.For(ex)}");
            }

            action.SetAnalysis(null);
        }

        UpdateSelection();
        PreviewLines.Clear();
        PreviewTitle = null;
        StatusText = Loc.Format("cleaning.freed", Loc.Bytes(freed));
    });

    [RelayCommand]
    private void Cancel() => _cancel?.Cancel();

    public void Dispose() => _cancel?.Dispose();

    private async Task<int> LoadPreviewAsync(CancellationToken ct)
    {
        PreviewLines.Clear();
        int total = 0, listed = 0, permanent = 0;
        foreach (var action in Actions.Where(static a => a.Analysis is not null && a.SelectedFindingIds.Count > 0))
        {
            var preview = (await _engine.SendAsync<PreviewCommandResult>(new PreviewCommand(action.Analysis!.Id, action.SelectedFindingIds), null, ct)).Preview;
            total += preview.TotalItems;
            listed += preview.Items.Count;
            permanent += preview.Items.Count(static i => i.Operation == PreviewOperation.DeleteFile)
                         + (preview.IsTruncated && action.Descriptor.Reversibility == Reversibility.Irreversible ? preview.TotalItems - preview.Items.Count : 0);
            foreach (var item in preview.Items)
            {
                PreviewLines.Add($"{Loc.Get("preview." + item.Operation)}  {item.Target}");
            }
        }

        PreviewTitle = Loc.Format("cleaning.preview.title", total)
                       + (listed < total ? "  " + Loc.Format("cleaning.preview.truncated", listed, total) : string.Empty);
        return permanent;
    }

    private CancellationTokenSource BeginOperation()
    {
        _cancel = new CancellationTokenSource();
        return _cancel;
    }

    private Progress<ActionProgress> Progress() =>
        new(p => StatusText = p.Total > 0 ? $"{p.Completed:N0} / {p.Total:N0}" : StatusText);

    private void ResetResults()
    {
        Warnings.Clear();
        PreviewLines.Clear();
        Results.Clear();
        PreviewTitle = null;
    }

    private void ApplyVisibility()
    {
        var expert = _settings.Current.ExpertMode;
        var hidden = 0;
        foreach (var action in Actions)
        {
            action.IsVisible = expert || action.Descriptor.Risk < RiskLevel.Moderate;
            hidden += action.IsVisible ? 0 : 1;
        }

        HiddenNotice = hidden > 0 ? Loc.Format("cleaning.simple-mode-hidden", hidden) : null;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        var findings = Actions.Where(static a => a.IsVisible).SelectMany(static a => a.Findings).ToList();
        HasFindings = findings.Any(static f => f.IsSelected);
        SelectionSummary = findings.Count == 0
            ? null
            : Loc.Format("cleaning.total-selected", Loc.Bytes(findings.Where(static f => f.IsSelected).Sum(static f => f.Bytes)));
    }
}

/// <summary>Katalogdaki bir temizlik eylemi ve son analizinin bulguları.</summary>
public sealed partial class CleaningActionViewModel : ObservableObject
{
    public CleaningActionViewModel(ActionDescriptor descriptor, bool callerIsAdministrator)
    {
        Descriptor = descriptor;
        Title = Loc.Text(descriptor.Title);
        Description = Loc.Text(descriptor.Description);
        Badges = $"{Presentation.Risk(descriptor.Risk)} · {Presentation.Scope(descriptor.Scope)} · {Presentation.Reversibility(descriptor.Reversibility)}";
        CanRun = descriptor.Scope == ActionScope.CurrentUser || callerIsAdministrator;
        RequiresAdminNotice = CanRun ? null : Loc.Get("cleaning.requires-admin");
        IsIncluded = CanRun && descriptor.Risk == RiskLevel.Safe;
    }

    public event EventHandler? SelectionChanged;

    public ActionDescriptor Descriptor { get; }

    public string Title { get; }

    public string Description { get; }

    public string Badges { get; }

    public RiskLevel Risk => Descriptor.Risk;

    public bool CanRun { get; }

    public string? RequiresAdminNotice { get; }

    public ObservableCollection<FindingViewModel> Findings { get; } = [];

    public AnalysisResult? Analysis { get; private set; }

    public IReadOnlyList<FindingId> SelectedFindingIds => Findings.Where(static f => f.IsSelected).Select(static f => f.Id).ToList();

    [ObservableProperty]
    public partial bool IsIncluded { get; set; }

    [ObservableProperty]
    public partial bool IsVisible { get; set; } = true;

    public void SetAnalysis(AnalysisResult? analysis)
    {
        Analysis = analysis;
        Findings.Clear();
        foreach (var finding in analysis?.Findings ?? [])
        {
            var vm = new FindingViewModel(finding);
            vm.PropertyChanged += (_, _) => SelectionChanged?.Invoke(this, EventArgs.Empty);
            Findings.Add(vm);
        }
    }
}

public sealed partial class FindingViewModel(Finding finding) : ObservableObject
{
    public FindingId Id { get; } = finding.Id;

    public string Title { get; } = Loc.Text(finding.Title);

    public string Why { get; } = Loc.Text(finding.Why);

    public string Gain { get; } = Presentation.Gain(finding.Gain);

    public long Bytes { get; } = Presentation.Bytes(finding.Gain);

    public RiskLevel Risk { get; } = finding.Risk;

    public string RiskText { get; } = Presentation.Risk(finding.Risk);

    public IReadOnlyList<string> Details { get; } = finding.Evidence
        .Select(static e => e.Note is null ? e.Subject : $"{Loc.Text(e.Note)}: {e.Subject}")
        .ToList();

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = finding.SelectedByDefault;
}
