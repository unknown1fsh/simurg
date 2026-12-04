using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client.Repair;
using SsayCare.Client.Uninstall;
using SsayCare.Core.Actions;
using SsayCare.Core.Inventory;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>Kullanıcı oturumuna ait onarımlar (ADR-0020 §1): sabit komutlar, kullanıcı yetkisiyle.</summary>
public sealed partial class UserRepairsViewModel(UserRepairs repairs) : ToolViewModel("toolbox.tab.quick-repairs")
{
    public IReadOnlyList<UserRepairOption> Options { get; } =
        [.. Enum.GetValues<UserRepair>().Select(static r => new UserRepairOption(r, Loc.Get($"toolbox.user-repair.{r}.title"), Loc.Get($"toolbox.user-repair.{r}.description")))];

    private bool CanStart() => !IsRunning;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task RunRepairAsync(UserRepairOption? option) => RunToolAsync(async ct =>
    {
        if (option is null)
        {
            return;
        }

        var lines = new GuardedProgress<string>(line => Output = line);
        var code = await repairs.RunAsync(option.Repair, lines, ct);
        lines.Complete();
        Output = code == 0 ? Loc.Format("toolbox.user-repair.done", option.Title) : Loc.Format("toolbox.user-repair.failed", option.Title, code);
    });

    protected override void OnRunningChanged() => RunRepairCommand.NotifyCanExecuteChanged();
}

public sealed record UserRepairOption(UserRepair Repair, string Title, string Description);

/// <summary>
/// Kaldırıcı (ADR-0020 §4): programın kendi kaldırıcısı kullanıcı adına başlatılır; Windows gerekirse UAC sorar.
/// Kaldırma doğrulanınca (program listeden çıktı) artık taraması programın adıyla Engine'de çalışır.
/// </summary>
public sealed partial class UninstallerViewModel(ProgramUninstaller uninstaller, MaintenancePageViewModel leftovers, IDialogService dialogs)
    : ToolViewModel("toolbox.tab.uninstall")
{
    private List<InstalledProgramViewModel> _all = [];

    public ObservableCollection<InstalledProgramViewModel> Programs { get; } = [];

    public MaintenancePageViewModel Leftovers { get; } = leftovers;

    [ObservableProperty]
    public partial string? Filter { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UninstallCommand))]
    public partial InstalledProgramViewModel? SelectedProgram { get; set; }

    /// <summary>Program adını Engine'in kabul ettiği ipucu biçimine indirger; geriye bir şey kalmazsa <c>null</c>.</summary>
    public static string? HintFor(string displayName)
    {
        ArgumentNullException.ThrowIfNull(displayName);
        var hint = string.Join(' ', NotAllowed().Replace(displayName, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        hint = hint.Length > AnalysisHint.MaxLength ? hint[..AnalysisHint.MaxLength].TrimEnd() : hint;
        return AnalysisHint.IsValid(hint) ? hint : null;
    }

    public override Task OnShownAsync()
    {
        if (_all.Count == 0)
        {
            Load();
        }

        return Leftovers.OnShownAsync();
    }

    [RelayCommand]
    private void Load()
    {
        _all = [.. uninstaller.ListPrograms().OrderBy(static p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase).Select(static p => new InstalledProgramViewModel(p))];
        ApplyFilter();
    }

    private bool CanUninstall() => SelectedProgram is not null && !IsRunning;

    [RelayCommand(CanExecute = nameof(CanUninstall))]
    private Task UninstallAsync() => RunToolAsync(async ct =>
    {
        var program = SelectedProgram!;
        if (!dialogs.Confirm(Loc.Format("toolbox.uninstall.confirm", program.Name)))
        {
            return;
        }

        Output = Loc.Format("toolbox.uninstall.running", program.Name);
        var outcome = await uninstaller.UninstallAsync(program.Program, ct);
        Output = Loc.Format("toolbox.uninstall.outcome." + outcome, program.Name);
        if (outcome != UninstallOutcome.Removed)
        {
            return;
        }

        Load();
        if (HintFor(program.Name) is { } hint)
        {
            Leftovers.Hint = hint;
            await Leftovers.OnShownAsync();
            await Leftovers.AnalyzeCommand.ExecuteAsync(null);
        }
    });

    partial void OnFilterChanged(string? value) => ApplyFilter();

    protected override void OnRunningChanged() => UninstallCommand.NotifyCanExecuteChanged();

    private void ApplyFilter()
    {
        Programs.Clear();
        foreach (var program in _all.Where(p => string.IsNullOrWhiteSpace(Filter)
                     || p.Name.Contains(Filter, StringComparison.CurrentCultureIgnoreCase)
                     || (p.Publisher?.Contains(Filter, StringComparison.CurrentCultureIgnoreCase) ?? false)))
        {
            Programs.Add(program);
        }
    }

    [GeneratedRegex(@"[^\p{L}\p{Nd} ._\-]+")]
    private static partial Regex NotAllowed();
}

public sealed class InstalledProgramViewModel(InstalledProgram program)
{
    public InstalledProgram Program { get; } = program;

    public string Name { get; } = program.DisplayName;

    public string? Publisher { get; } = program.Publisher;

    public string Details { get; } = string.Join(" · ", new[]
    {
        program.Publisher,
        program.DisplayVersion,
        program.EstimatedSizeBytes is { } size ? Loc.Bytes(size) : null,
        Loc.Get("toolbox.uninstall.scope." + program.Scope),
    }.Where(static s => !string.IsNullOrWhiteSpace(s)));
}
