using SsayCare.Core.Actions;
using SsayCare.Core.Reports;

namespace SsayCare.Modules.Updates;

/// <summary>Güncellemeler modülü (ADR-0020 §3). winget güncellemeleri kullanıcı yetkisiyle istemcide çalışır; burada değildir.</summary>
public static class UpdatesModule
{
    public const string Drivers = "updates.drivers";
    public const string Status = "updates.status";

    public static IReadOnlyList<IActionProvider> Providers { get; } = [new DriverUpdateProvider()];

    public static IReadOnlyList<IReportProvider> Reports { get; } = [new UpdateStatusReport()];
}
