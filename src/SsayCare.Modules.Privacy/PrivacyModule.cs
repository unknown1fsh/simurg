using SsayCare.Core.Actions;
using SsayCare.Core.Actions.Registry;
using SsayCare.Core.Primitives;
using SsayCare.Core.Reports;
using SsayCare.Modules.Privacy.Policies;
using SsayCare.Modules.Privacy.Reports;
using SsayCare.Modules.Privacy.Traces;

namespace SsayCare.Modules.Privacy;

/// <summary>Gizlilik modülünün Engine kataloğuna kaydettiği eylemler ve raporlar (ADR-0019).</summary>
public static class PrivacyModule
{
    public const string RegistryTraces = "privacy.traces.registry";
    public const string PoliciesUser = "privacy.policies.user";
    public const string PoliciesMachine = "privacy.policies.machine";
    public const string PoliciesRestrictive = "privacy.policies.restrictive";
    public const string PermissionsReport = "privacy.permissions";
    public const string BrowserProtectionReport = "privacy.browser-protection";

    /// <summary>Sapma algılamanın izlediği eylemler: uygulanan değerler kalıcı olmalıdır.</summary>
    public static IReadOnlyList<string> PolicyActions { get; } = [PoliciesUser, PoliciesMachine, PoliciesRestrictive];

    public static IReadOnlyList<IActionProvider> Providers { get; } =
    [
        Registry(RegistryTraces, ActionScope.CurrentUser, RiskLevel.Low, new RegistryTracePlanner()),
        Registry(PoliciesUser, ActionScope.CurrentUser, RiskLevel.Low, new PolicyPlanner([.. PolicyCatalog.All.Where(static p => p.Scope == ActionScope.CurrentUser)])),
        Registry(PoliciesMachine, ActionScope.Machine, RiskLevel.Low, new PolicyPlanner([.. PolicyCatalog.All.Where(static p => p.Scope == ActionScope.Machine && p.Badge != PolicyBadge.NotRecommended)])),
        Registry(PoliciesRestrictive, ActionScope.Machine, RiskLevel.Moderate, new PolicyPlanner([.. PolicyCatalog.All.Where(static p => p.Badge == PolicyBadge.NotRecommended)])),
    ];

    public static IReadOnlyList<IReportProvider> Reports { get; } = [new PermissionAuditReport(), new Reports.BrowserProtectionReport()];

    private static RegistryActionProvider Registry(string id, ActionScope scope, RiskLevel risk, IRegistryPlanner planner) =>
        new(new ActionId(id), ActionCategory.Privacy, new LocalizedText(PrivacyText.Title(id)), new LocalizedText(PrivacyText.Description(id)), scope, risk, planner);
}
