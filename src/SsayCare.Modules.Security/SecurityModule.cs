using SsayCare.Core.Reports;

namespace SsayCare.Modules.Security;

/// <summary>Güvenlik modülünün raporları (ADR-0019). Antivirüs değildir; yalnızca durum ve sertleştirme önerisi.</summary>
public static class SecurityModule
{
    public const string Status = "security.status";

    public static IReadOnlyList<IReportProvider> Reports { get; } = [new SecurityStatusReport()];
}
