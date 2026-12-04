using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client.Rules;
using SsayCare.Localization;
using SsayCare.Rules;

namespace SsayCare.App.ViewModels;

/// <summary>
/// Topluluk kuralları (ADR-0021 §2): winapp2.ini içe aktarılır, yalnızca kullanıcı profilindeki dosya anahtarları alınır.
/// Kurallar Temizlik sekmesinde "İçe aktarılan kurallar" eylemi olarak, Moderate ve karantinalı çalışır.
/// </summary>
public sealed partial class RulesViewModel(ImportedRulesStore store, IDialogService dialogs) : PageViewModel("rules.tab")
{
    private const int ShownRules = 200;

    public ObservableCollection<string> RuleNames { get; } = [];

    public ObservableCollection<string> SkipLines { get; } = [];

    [ObservableProperty]
    public partial string? Summary { get; set; }

    public override Task OnShownAsync()
    {
        Show(store.Load());
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task ImportAsync() => RunAsync(async () =>
    {
        var picked = dialogs.PickFiles();
        if (picked.Count == 0)
        {
            return;
        }

        var path = picked[0];
        var result = await Task.Run(() => store.ImportWinapp2(path));
        Show(result.Pack);
        SkipLines.Clear();
        foreach (var group in result.Skipped.GroupBy(static s => s.Reason).OrderByDescending(static g => g.Count()))
        {
            SkipLines.Add(Loc.Format("rules.skipped", group.Count(), Loc.Get("rules.skip." + group.Key)));
        }

        StatusText = Loc.Format("rules.imported", result.SectionsImported, result.Pack.Rules.Count, result.Skipped.Count, result.RegistryKeysIgnored);
    });

    [RelayCommand]
    private void Clear()
    {
        if (!dialogs.Confirm(Loc.Get("rules.clear-confirm")))
        {
            return;
        }

        store.Clear();
        SkipLines.Clear();
        StatusText = null;
        Show(RulePack.Empty);
    }

    private void Show(RulePack pack)
    {
        RuleNames.Clear();
        foreach (var name in pack.Rules.Select(static r => r.Name ?? r.Id).Distinct().Take(ShownRules))
        {
            RuleNames.Add(name);
        }

        Summary = pack.Rules.Count == 0 ? Loc.Get("rules.none") : Loc.Format("rules.count", pack.Rules.Count);
    }
}
