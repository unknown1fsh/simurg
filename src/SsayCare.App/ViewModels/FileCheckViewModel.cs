using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client.VirusTotal;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>
/// Dosya denetimi (CLAUDE.md §6.6, ADR-0020 §6): dosyanın SHA-256'sı yerelde hesaplanır; kullanıcı kendi anahtarını
/// girdiyse ve tıklarsa yalnızca karma VirusTotal'a sorulur. Oturumdaki ilk sorgudan önce ne gönderileceği söylenir.
/// </summary>
public sealed partial class FileCheckViewModel(VirusTotalClient virusTotal, IApiKeyVault vault, IDialogService dialogs)
    : ToolViewModel("toolbox.tab.file-check")
{
    private bool _consented;

    [ObservableProperty]
    public partial string? KeyInput { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LookupCommand))]
    public partial bool HasKey { get; set; }

    [ObservableProperty]
    public partial string? FilePath { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LookupCommand))]
    public partial string? Sha256 { get; set; }

    [ObservableProperty]
    public partial string? Verdict { get; set; }

    [ObservableProperty]
    public partial string? Permalink { get; set; }

    public override Task OnShownAsync()
    {
        HasKey = vault.HasKey;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void SaveKey()
    {
        var key = KeyInput?.Trim();
        if (!DpapiApiKeyVault.IsValidFormat(key))
        {
            ErrorText = Loc.Get("toolbox.file-check.key-invalid");
            return;
        }

        vault.Save(key!);
        KeyInput = null;
        ErrorText = null;
        HasKey = true;
        Output = Loc.Get("toolbox.file-check.key-saved");
    }

    [RelayCommand]
    private void ClearKey()
    {
        vault.Clear();
        HasKey = false;
        Output = Loc.Get("toolbox.file-check.key-cleared");
    }

    [RelayCommand]
    private Task PickFileAsync() => RunToolAsync(async ct =>
    {
        var picked = dialogs.PickFiles();
        if (picked.Count == 0)
        {
            return;
        }

        var path = picked[0];
        FilePath = path;
        Sha256 = null;
        Verdict = null;
        Permalink = null;
        Output = Loc.Get("toolbox.file-check.hashing");
        Sha256 = await Task.Run(() => VirusTotalClient.Sha256(path), ct);
        Output = null;
    });

    private bool CanLookup() => HasKey && Sha256 is not null && !IsRunning;

    [RelayCommand(CanExecute = nameof(CanLookup))]
    private Task LookupAsync() => RunToolAsync(async ct =>
    {
        if (!_consented && !dialogs.Confirm(Loc.Get("toolbox.file-check.consent")))
        {
            return;
        }

        _consented = true;
        var result = vault.Read() is { } key
            ? await virusTotal.LookupAsync(Sha256!, key, ct)
            : new LookupResult(LookupStatus.InvalidKey);
        Verdict = Describe(result);
        Permalink = result.Permalink?.ToString();
    });

    protected override void OnRunningChanged() => LookupCommand.NotifyCanExecuteChanged();

    private static string Describe(LookupResult result) => result.Status switch
    {
        LookupStatus.Found => Loc.Format(
            "toolbox.file-check.found",
            result.Malicious,
            result.Suspicious,
            result.Malicious + result.Suspicious + result.Harmless + result.Undetected,
            result.LastAnalysis?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? "—"),
        LookupStatus.RateLimited => Loc.Format("toolbox.file-check.rate-limited", (int)Math.Ceiling((result.RetryAfter ?? TimeSpan.FromMinutes(1)).TotalSeconds)),
        _ => Loc.Get("toolbox.file-check." + result.Status),
    };
}
