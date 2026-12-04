using SsayCare.Core.Actions;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Optimization.Registry;

/// <summary>Registry tabanlı bir optimizasyon eyleminin kataloğa kayıtlı tanımı.</summary>
internal sealed class RegistryActionProvider : IActionProvider
{
    private readonly IRegistryPlanner _planner;

    public RegistryActionProvider(string id, ActionScope scope, RiskLevel risk, IRegistryPlanner planner, OsRequirement? compatibility = null, bool requiresReboot = false)
    {
        _planner = planner;
        Descriptor = new ActionDescriptor(
            new ActionId(id),
            ActionCategory.Optimization,
            new LocalizedText(OptimizationText.Title(id)),
            new LocalizedText(OptimizationText.Description(id)),
            risk,
            Reversibility.FullyReversible,
            scope,
            requiresReboot,
            requiresRestorePoint: risk >= RiskLevel.Moderate,
            compatibility ?? OsRequirement.Windows10V22H2OrLater);
    }

    public ActionDescriptor Descriptor { get; }

    public IMaintenanceAction Create(ActionEnvironment environment) => new RegistryChangeAction(Descriptor, environment, _planner);
}
