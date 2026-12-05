using System.Globalization;
using System.Net;
using System.Text;
using SsayCare.Core;
using SsayCare.Core.Health;
using SsayCare.Core.Reports;
using SsayCare.Localization;

namespace SsayCare.Client.Reports;

/// <summary>
/// Tek dosyalık HTML raporu (ADR-0021 §7). Dış kaynak yoktur (script, font, görsel); CSP her şeyi kapatır, yalnızca satır
/// içi stil açıktır. Tüm metin HTML-kaçışlıdır: rapor öğeleri dosya adı, servis adı gibi sistemden gelen değerler taşır.
/// </summary>
public static class HtmlReport
{
    private const string Style = """
        body{font-family:Segoe UI,system-ui,sans-serif;margin:2rem;max-width:60rem;color:#1b1b1b}
        h1{font-size:1.6rem}h2{font-size:1.2rem;margin-top:1.6rem}
        table{border-collapse:collapse;width:100%}td,th{border-bottom:1px solid #ddd;padding:.35rem .5rem;text-align:left;vertical-align:top}
        .s{font-weight:600;white-space:nowrap}.Good{color:#0f7b0f}.Info{color:#005fb8}.Warning{color:#9d5d00}.Bad{color:#c42b1c}.Unknown{color:#666}
        .muted{color:#666}
        """;

    public static string Render(Report report, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        culture ??= CultureInfo.CurrentUICulture;
        var html = Begin(report.Id.Value, culture);
        html.Append("<h1>").Append(Encode(report.Id.Value)).Append("</h1>");
        html.Append("<p class=\"muted\">").Append(Encode(report.GeneratedAt.ToLocalTime().ToString("g", culture)))
            .Append(" · ").Append(Status(report.Status, culture)).Append("</p>");
        foreach (var section in report.Sections)
        {
            html.Append("<h2>").Append(Encode(Loc.Text(section.Title, culture))).Append("</h2><table>");
            foreach (var item in section.Items)
            {
                html.Append("<tr><td>").Append(Status(item.Status, culture)).Append("</td><td>").Append(Encode(Loc.Text(item.Title, culture)));
                if (item.Detail is not null)
                {
                    html.Append("<br><span class=\"muted\">").Append(Encode(Loc.Text(item.Detail, culture))).Append("</span>");
                }

                if (item.Remedy is not null)
                {
                    html.Append("<br>→ ").Append(Encode(Loc.Text(item.Remedy, culture)));
                }

                html.Append("</td></tr>");
            }

            html.Append("</table>");
        }

        return End(html);
    }

    public static string Render(HealthScore score, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(score);
        culture ??= CultureInfo.CurrentUICulture;
        var html = Begin(Loc.Get("dashboard.health", culture), culture);
        html.Append("<h1>").Append(Encode(Loc.Get("dashboard.health", culture))).Append(": ")
            .Append(score.Value.ToString(culture)).Append(" / 100</h1>");
        html.Append("<p class=\"muted\">").Append(Encode(score.At.ToLocalTime().ToString("g", culture))).Append("</p><table>");
        foreach (var d in score.Deductions)
        {
            html.Append("<tr><td class=\"s ").Append(d.Status).Append("\">−").Append(d.Points.ToString(culture)).Append("</td><td>")
                .Append(Encode(Loc.Text(d.Title, culture))).Append("<br><span class=\"muted\">").Append(Encode(d.Source)).Append("</span></td></tr>");
        }

        html.Append("</table>");
        foreach (var u in score.Unknown)
        {
            html.Append("<p class=\"Unknown\">").Append(Encode(Loc.Format("dashboard.health.unknown", culture, Loc.Text(u, culture)))).Append("</p>");
        }

        return End(html);
    }

    private static StringBuilder Begin(string title, CultureInfo culture) =>
        new StringBuilder("<!DOCTYPE html><html lang=\"").Append(Encode(culture.TwoLetterISOLanguageName)).Append("\"><head><meta charset=\"utf-8\">")
            .Append("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\">")
            .Append("<title>").Append(Encode(AppInfo.ProductName + " · " + title)).Append("</title><style>").Append(Style).Append("</style></head><body>");

    private static string End(StringBuilder html) =>
        html.Append("<p class=\"muted\">").Append(Encode(AppInfo.ProductName)).Append("</p></body></html>").ToString();

    private static string Status(ReportStatus status, CultureInfo culture) =>
        $"<span class=\"s {status}\">{Encode(Loc.Get("report-status." + status, culture))}</span>";

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
