using SsayCare.Core.Actions;
using SsayCare.Modules.Optimization.ContextMenu;
using SsayCare.Modules.Optimization.Disk;
using SsayCare.Modules.Optimization.Registry;
using SsayCare.Modules.Optimization.Services;
using SsayCare.Modules.Optimization.Startup;
using SsayCare.Modules.Optimization.Tweaks;

namespace SsayCare.Modules.Optimization;

/// <summary>Optimizasyon modülünün Engine kataloğuna kaydettiği eylemler (ADR-0018).</summary>
public static class OptimizationModule
{
    public const string StartupUser = "optimization.startup.user";
    public const string StartupMachine = "optimization.startup.machine";
    public const string TweaksUser = "optimization.tweaks.user";
    public const string TweaksMachine = "optimization.tweaks.machine";
    public const string GpuScheduling = "optimization.tweaks.gpu-scheduling";
    public const string ContextMenuUser = "optimization.context-menu.user";
    public const string ContextMenuMachine = "optimization.context-menu.machine";
    public const string ServicesSafe = "optimization.services.safe";
    public const string ServicesBalanced = "optimization.services.balanced";
    public const string DiskOptimize = "optimization.disk.optimize";

    public static IReadOnlyList<IActionProvider> Providers { get; } =
    [
        new RegistryActionProvider(StartupUser, ActionScope.CurrentUser, RiskLevel.Low, new StartupPlanner(ActionScope.CurrentUser)),
        new RegistryActionProvider(StartupMachine, ActionScope.Machine, RiskLevel.Low, new StartupPlanner(ActionScope.Machine)),
        new RegistryActionProvider(TweaksUser, ActionScope.CurrentUser, RiskLevel.Low, new TweakPlanner([.. TweakCatalog.All.Where(static t => t.Scope == ActionScope.CurrentUser)])),
        new RegistryActionProvider(TweaksMachine, ActionScope.Machine, RiskLevel.Low, new TweakPlanner([.. TweakCatalog.All.Where(static t => t.Scope == ActionScope.Machine)])),
        new RegistryActionProvider(GpuScheduling, ActionScope.Machine, RiskLevel.Low, new TweakPlanner([TweakCatalog.GpuScheduling]), requiresReboot: true),
        new RegistryActionProvider(ContextMenuUser, ActionScope.CurrentUser, RiskLevel.Low, new ContextMenuPlanner(ActionScope.CurrentUser)),
        new RegistryActionProvider(ContextMenuMachine, ActionScope.Machine, RiskLevel.Low, new ContextMenuPlanner(ActionScope.Machine)),
        new ServiceProfileProvider(ServicesSafe, ServiceCatalog.Safe),
        new ServiceProfileProvider(ServicesBalanced, ServiceCatalog.Balanced),
        new DiskOptimizeProvider(DiskOptimize),
    ];
}
