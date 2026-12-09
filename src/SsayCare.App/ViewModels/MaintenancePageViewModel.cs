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
/// Bir bakım kategorisinin sayfası (Temizlik, Optimizasyon): Analiz → Önizle → Uygula. Neyin değişeceğine, riskine ve
/// geri alınabilirliğine Engine karar verir; burada yalnızca kullanıcının seçimi toplanır ve sunulur.
/// </summary>
public sealed partial class MaintenancePageViewModel : PageViewModel, IDisposable
{
    private readonly IEngineGateway _engine;
    private readonly IDialogService _dialogs;
    private readonly ISettingsStore _settings;
    private readonly MaintenancePage _page;
    private CancellationTokenSource? _cancel;

    public MaintenancePageViewModel(IEngineGateway engine, IDialogService dialogs, ISettingsStore settings, MaintenancePage? page = null)
        : base((page ?? MaintenancePage.Cleaning).TitleKey)
    {
        _page = page ?? MaintenancePage.Cleaning;
        FooterNote = _page.FooterNoteKey is { } note ? Loc.Get(note) : null;
        _engine = engine;
        _dialogs = dialogs;
        _settings = settings;
        _settings.Changed += (_, _) => ApplyVisibility();
    }

    public ObservableCollection<MaintenanceActionViewModel> Actions { get; } = [];

    public ObservableCollection<string> Warnings { get; } = [];

    public ObservableCollection<string> PreviewLines { get; } = [];

    public ObservableCollection<string> Results { get; } = [];

    public string? FooterNote { get; }

    /// <summary>Analize iletilen ipucu (ör. kaldırılan programın adı); Engine doğrular, geçersizse reddeder.</summary>
    [ObservableProperty]
    public partial string? Hint { get; set; }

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
        foreach (var descriptor in catalog.Actions.Where(d => d.Category == _page.Category && (_page.Filter?.Invoke(d) ?? true)))
        {
            var action = new MaintenanceActionViewModel(descriptor, isAdmin, _page.IncludedByDefault(descriptor));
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
            var result = await _engine.SendAsync<AnalyzeResult>(new AnalyzeCommand(action.Descriptor.Id, new AnalyzeOptions(Hint: Hint)), Progress(), cancel.Token);
            action.SetAnalysis(result.Analysis);
            foreach (var warning in result.Analysis.Warnings)
            {
                Warnings.Add(Loc.Text(warning.Message));
            }
        }

        UpdateSelection();
        if (!HasFindings)
        {
            StatusText = Loc.Get(_page.NothingFoundKey);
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
        int applied = 0;
        var reboot = false;
        foreach (var action in Actions.Where(static a => a.Analysis is not null && a.SelectedFindingIds.Count > 0).ToList())
        {
            var irreversible = action.Descriptor.Reversibility == Reversibility.Irreversible;
            try
            {
                var result = await _engine.SendAsync<ApplyCommandResult>(
                    new ApplyCommand(action.Analysis!.Id, action.SelectedFindingIds, new ApplyOptions(AcknowledgeIrreversible: irreversible)),
                    Progress(),
                    cancel.Token);
                freed += result.Result.TotalBytesFreed;
                var count = result.Result.Items.Count(static i => i.Status == ItemStatus.Applied);
                applied += count;
                reboot |= count > 0 && action.Descriptor.RequiresReboot;
                foreach (var item in result.Result.Items.Where(static i => i.Message is not null))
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
        StatusText = _page.ShowsBytes
            ? Loc.Format("cleaning.freed", Loc.Bytes(freed))
            : Loc.Format("optimization.page.applied", applied) + (reboot ? " " + Loc.Get("optimization.page.reboot") : string.Empty);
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
        var selected = findings.Where(static f => f.IsSelected).ToList();
        SelectionSummary = findings.Count == 0
            ? null
            : _page.ShowsBytes
                ? Loc.Format("cleaning.total-selected", Loc.Bytes(selected.Sum(static f => f.Bytes)))
                : Loc.Format("optimization.page.selected", selected.Count);
    }
}

/// <summary>Katalogdaki bir bakım eylemi ve son analizinin bulguları.</summary>
public sealed partial class MaintenanceActionViewModel : ObservableObject
{
    public MaintenanceActionViewModel(ActionDescriptor descriptor, bool callerIsAdministrator, bool includedByDefault)
    {
        Descriptor = descriptor;
        Title = Loc.Text(descriptor.Title);
        Description = Loc.Text(descriptor.Description);
        Badges = $"{Presentation.Risk(descriptor.Risk)} · {Presentation.Scope(descriptor.Scope)} · {Presentation.Reversibility(descriptor.Reversibility)}";
        CanRun = descriptor.Scope == ActionScope.CurrentUser || callerIsAdministrator;
        RequiresAdminNotice = CanRun ? null : Loc.Get("cleaning.requires-admin");
        IsIncluded = CanRun && includedByDefault;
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

/// <summary>Bir bakım sayfasının kategoriye özgü sunum farkları; akış ve güvenlik kuralları ortaktır.</summary>
/// <param name="IncludedByDefault">Analize varsayılan dahil edilen eylemler. Analiz yan etkisizdir; uygulama yine seçim ister.</param>
/// <param name="ShowsBytes">Kazanç disk alanıysa bayt, değilse değişiklik sayısı gösterilir.</param>
public sealed record MaintenancePage(
    ActionCategory Category,
    string TitleKey,
    string NothingFoundKey,
    bool ShowsBytes,
    string? FooterNoteKey,
    Func<ActionDescriptor, bool> IncludedByDefault,
    Func<ActionDescriptor, bool>? Filter = null)
{
    public static MaintenancePage Cleaning { get; } =
        new(ActionCategory.Cleaning, "nav.cleaning", "cleaning.nothing-found", true, "cleaning.estimate-note", static d => d.Risk == RiskLevel.Safe);

    /// <summary>Servis profilleri (Moderate) birbirinin üst kümesidir; varsayılan analize alınmaz, kullanıcı birini seçer.</summary>
    public static MaintenancePage Optimization { get; } =
        new(ActionCategory.Optimization, "nav.optimization", "optimization.page.nothing-found", false, "optimization.page.note", static d => d.Risk <= RiskLevel.Low);

    /// <summary>İz silme ve gizlilik politikaları. Kısıtlayıcı politika (Moderate) varsayılan analize alınmaz.</summary>
    public static MaintenancePage Privacy { get; } =
        new(ActionCategory.Privacy, "privacy.tab.cleanup", "privacy.page.nothing-found", false, "privacy.page.note", static d => d.Risk <= RiskLevel.Low);

    /// <summary>Sürücü güncellemeleri. Tarama Windows Update'e sorar; yalnızca kullanıcı "Analiz et" dediğinde çalışır.</summary>
    public static MaintenancePage Drivers { get; } =
        new(ActionCategory.Updates, "updates.tab.drivers", "updates.page.nothing-found", false, "updates.page.note", static _ => true);

    /// <summary>Onarım merkezi. Hiçbiri varsayılan analize alınmaz: her biri ayrı bir Windows aracını çalıştırır.</summary>
    public static MaintenancePage Repairs { get; } =
        new(ActionCategory.Toolbox, "toolbox.tab.repair", "toolbox.page.nothing-found", false, "toolbox.page.note", static _ => false,
            static d => d.Id.Value.StartsWith("toolbox.repair.", StringComparison.Ordinal));

    /// <summary>Sistem zayıflatma (ADR-0024 §1); her araç ayrı seçilir.</summary>
    public static MaintenancePage Slimming { get; } =
        new(ActionCategory.Toolbox, "slimming.tab", "slimming.nothing-found", false, "slimming.note", static _ => false,
            static d => d.Id.Value.StartsWith("toolbox.slim.", StringComparison.Ordinal));

    /// <summary>Doğrulanabilir yetim registry kayıtları (ADR-0024 §2).</summary>
    public static MaintenancePage Registry { get; } =
        new(ActionCategory.Toolbox, "registry.tab", "registry.nothing-found", false, "registry.note", static _ => true,
            static d => d.Id.Value.StartsWith("toolbox.registry.", StringComparison.Ordinal));

    /// <summary>Kaldırma artıkları: yalnızca bir ipucuyla (program adı) bulgu üretir.</summary>
    public static MaintenancePage Leftovers { get; } =
        new(ActionCategory.Toolbox, "toolbox.leftovers.page", "toolbox.leftovers.nothing-found", true, "toolbox.leftovers.note", static _ => true,
            static d => d.Id.Value.StartsWith("toolbox.leftovers.", StringComparison.Ordinal));
}
