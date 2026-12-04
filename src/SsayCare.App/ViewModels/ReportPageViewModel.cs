using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client;
using SsayCare.Core.Primitives;
using SsayCare.Core.Reports;
using SsayCare.Ipc.Protocol;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>
/// Salt okuma raporu (Güvenlik durumu, Uygulama izinleri, Tarayıcı koruması). Hiçbir şey değiştirmez; "Ayarları aç"
/// yalnızca Windows'un kendi ayar sayfasını açar ve bağlantı istemcide de izin listesiyle denetlenir (ADR-0019).
/// </summary>
public sealed partial class ReportPageViewModel(IEngineGateway engine, ISettingsLinkLauncher links, string titleKey, string reportId)
    : PageViewModel(titleKey)
{
    public string ReportId { get; } = reportId;

    public ObservableCollection<ReportSectionViewModel> Sections { get; } = [];

    [ObservableProperty]
    public partial string? Summary { get; set; }

    [ObservableProperty]
    public partial ReportStatus? OverallStatus { get; set; }

    public override Task OnShownAsync() => Sections.Count == 0 && !IsBusy ? RefreshAsync() : Task.CompletedTask;

    [RelayCommand]
    private Task RefreshAsync() => RunAsync(async () =>
    {
        var report = (await engine.SendAsync<ReportResult>(new GetReportCommand(new ActionId(ReportId)), null, CancellationToken.None)).Report;
        Sections.Clear();
        foreach (var section in report.Sections)
        {
            Sections.Add(new ReportSectionViewModel(section, OpenLink));
        }

        OverallStatus = report.Status;
        Summary = Loc.Format("report.summary", Loc.Get("report-status." + report.Status), report.GeneratedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
    });

    private void OpenLink(string uri)
    {
        if (!RemedyLinks.IsAllowed(uri) || !links.Open(uri))
        {
            ErrorText = Loc.Get("report.link-failed");
        }
    }
}

public sealed class ReportSectionViewModel(ReportSection section, Action<string> open)
{
    public string Title { get; } = Loc.Text(section.Title);

    public ReportStatus Status { get; } = section.Status;

    public string StatusText { get; } = Loc.Get("report-status." + section.Status);

    public IReadOnlyList<ReportItemViewModel> Items { get; } = section.Items.Select(i => new ReportItemViewModel(i, open)).ToList();
}

public sealed partial class ReportItemViewModel(ReportItem item, Action<string> open)
{
    public string Title { get; } = Loc.Text(item.Title);

    public ReportStatus Status { get; } = item.Status;

    public string StatusText { get; } = Loc.Get("report-status." + item.Status);

    public string? Detail { get; } = item.Detail is { } d ? Loc.Text(d) : null;

    public string? Remedy { get; } = item.Remedy is { } r ? Loc.Text(r) : null;

    public bool HasLink { get; } = RemedyLinks.IsAllowed(item.RemedyUri);

    [RelayCommand]
    private void OpenLink()
    {
        if (item.RemedyUri is { } uri)
        {
            open(uri);
        }
    }
}
