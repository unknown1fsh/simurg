using SsayCare.Core.Compatibility;
using SsayCare.Core.Primitives;

namespace SsayCare.Core.Actions.Registry;

/// <summary>Registry tabanlı bir eylemin kataloğa kayıtlı tanımı (ADR-0018, ADR-0019).</summary>
public sealed class RegistryActionProvider : IActionProvider
{
    private readonly IRegistryPlanner _planner;

    /// <param name="requiresRestorePoint">Belirtilmezse risk <see cref="RiskLevel.Moderate"/> ve üstündeyse gerekir.</param>
    public RegistryActionProvider(
        ActionId id,
        ActionCategory category,
        LocalizedText title,
        LocalizedText description,
        ActionScope scope,
        RiskLevel risk,
        IRegistryPlanner planner,
        OsRequirement? compatibility = null,
        bool requiresReboot = false,
        bool? requiresRestorePoint = null)
    {
        ArgumentNullException.ThrowIfNull(planner);
        _planner = planner;
        Descriptor = new ActionDescriptor(
            id,
            category,
            title,
            description,
            risk,
            Reversibility.FullyReversible,
            scope,
            requiresReboot,
            requiresRestorePoint ?? risk >= RiskLevel.Moderate,
            compatibility ?? OsRequirement.Windows10V22H2OrLater);
    }

    public ActionDescriptor Descriptor { get; }

    public IMaintenanceAction Create(ActionEnvironment environment) => new RegistryChangeAction(Descriptor, environment, _planner);
}
