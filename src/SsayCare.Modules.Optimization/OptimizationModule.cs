using SsayCare.Core.Actions;
using SsayCare.Core.Primitives;
using SsayCare.Modules.Optimization.ContextMenu;
using SsayCare.Modules.Optimization.Disk;
using SsayCare.Core.Actions.Registry;
using SsayCare.Modules.Optimization.Services;
using SsayCare.Modules.Optimization.Startup;
using SsayCare.Modules.Optimization.Tweaks;

namespace SsayCare.Modules.Optimization;

/// <summary>Optimizasyon modülünün Engine kataloğuna kaydettiği eylemler (ADR-0018).</summary>
public static class OptimizationModule
{
    public const string StartupUser = "optimization.startup.user";
    public const string StartupMachine = "optimization.startup.machine";
    public const string StartupTasks = "optimization.startup.tasks";
    public const string TweaksUser = "optimization.tweaks.user";
    public const string TweaksMachine = "optimization.tweaks.machine";
    public const string GpuScheduling = "optimization.tweaks.gpu-scheduling";
    public const string ContextMenuUser = "optimization.context-menu.user";
    public const string ContextMenuMachine = "optimization.context-menu.machine";
    public const string ServicesSafe = "optimization.services.safe";
    public const string ServicesBalanced = "optimization.services.balanced";
    public const string ServicesThirdParty = "optimization.services.third-party";
    public const string DiskOptimize = "optimization.disk.optimize";

    public static IReadOnlyList<IActionProvider> Providers { get; } =
    [
        Registry(StartupUser, ActionScope.CurrentUser, RiskLevel.Low, new StartupPlanner(ActionScope.CurrentUser)),
        Registry(StartupMachine, ActionScope.Machine, RiskLevel.Low, new StartupPlanner(ActionScope.Machine)),
        new ScheduledTaskProvider(StartupTasks),
        Registry(TweaksUser, ActionScope.CurrentUser, RiskLevel.Low, new TweakPlanner([.. TweakCatalog.All.Where(static t => t.Scope == ActionScope.CurrentUser)])),
        Registry(TweaksMachine, ActionScope.Machine, RiskLevel.Low, new TweakPlanner([.. TweakCatalog.All.Where(static t => t.Scope == ActionScope.Machine)])),
        Registry(GpuScheduling, ActionScope.Machine, RiskLevel.Low, new TweakPlanner([TweakCatalog.GpuScheduling]), requiresReboot: true),
        Registry(ContextMenuUser, ActionScope.CurrentUser, RiskLevel.Low, new ContextMenuPlanner(ActionScope.CurrentUser)),
        Registry(ContextMenuMachine, ActionScope.Machine, RiskLevel.Low, new ContextMenuPlanner(ActionScope.Machine)),
        new ServiceProfileProvider(ServicesSafe, ServiceCatalog.Safe),
        new ServiceProfileProvider(ServicesBalanced, ServiceCatalog.Balanced),
        new ServiceProfileProvider(ServicesThirdParty, ThirdPartyServices.Find),
        new DiskOptimizeProvider(DiskOptimize),
    ];

    private static RegistryActionProvider Registry(string id, ActionScope scope, RiskLevel risk, IRegistryPlanner planner, bool requiresReboot = false) =>
        new(new ActionId(id), ActionCategory.Optimization, new LocalizedText(OptimizationText.Title(id)), new LocalizedText(OptimizationText.Description(id)), scope, risk, planner, requiresReboot: requiresReboot);
}
