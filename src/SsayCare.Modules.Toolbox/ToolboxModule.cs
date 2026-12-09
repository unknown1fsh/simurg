using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;
using SsayCare.Modules.Toolbox.Leftovers;
using SsayCare.Modules.Toolbox.RegistryCleaning;
using SsayCare.Modules.Toolbox.Repair;

namespace SsayCare.Modules.Toolbox;

/// <summary>Araç Kutusu modülünün Engine kataloğuna kaydettiği eylemler (ADR-0020).</summary>
public static class ToolboxModule
{
    public const string Sfc = "toolbox.repair.sfc";
    public const string Dism = "toolbox.repair.dism";
    public const string ChkdskScan = "toolbox.repair.chkdsk-scan";
    public const string ChkdskSchedule = "toolbox.repair.chkdsk-schedule";
    public const string WindowsUpdateReset = "toolbox.repair.windows-update";
    public const string NetworkReset = "toolbox.repair.network";
    public const string PrintQueue = "toolbox.repair.print-queue";
    public const string LeftoversUser = "toolbox.leftovers.user";
    public const string LeftoversMachine = "toolbox.leftovers.machine";

    /// <summary>Sistem zayıflatma (ADR-0024 §1): Windows'un kendi araçlarıyla yer açma.</summary>
    public const string SlimComponents = "toolbox.slim.component-store";
    public const string SlimUpdates = "toolbox.slim.update-downloads";
    public const string SlimDelivery = "toolbox.slim.delivery-optimization";
    public const string HibernationOff = "toolbox.slim.hibernation-off";
    public const string HibernationOn = "toolbox.slim.hibernation-on";

    /// <summary>Doğrulanabilir yetim registry kayıtları (ADR-0024 §2).</summary>
    public const string RegistryUser = "toolbox.registry.user";
    public const string RegistryMachine = "toolbox.registry.machine";

    private static readonly RegistryValuePath HibernateEnabled =
        new(new RegistryKeyPath(RegistryRoot.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power"), "HibernateEnabled");

    internal static IReadOnlyList<RepairDefinition> Repairs { get; } =
    [
        new(Sfc, RepairTool.SystemFileCheck, RiskLevel.Safe, Reversibility.Irreversible, RequiresReboot: false),
        new(Dism, RepairTool.ComponentStoreRepair, RiskLevel.Safe, Reversibility.Irreversible, RequiresReboot: false),
        new(ChkdskScan, RepairTool.DiskScan, RiskLevel.Safe, Reversibility.Irreversible, RequiresReboot: false, PerVolume: true),
        new(ChkdskSchedule, RepairTool.DiskCheckAtRestart, RiskLevel.Low, Reversibility.Irreversible, RequiresReboot: true, PerVolume: true),
        new(WindowsUpdateReset, RepairTool.WindowsUpdateReset, RiskLevel.Moderate, Reversibility.ReversibleViaRestorePoint, RequiresReboot: false),
        new(NetworkReset, RepairTool.NetworkReset, RiskLevel.Moderate, Reversibility.ReversibleViaRestorePoint, RequiresReboot: true),
        new(PrintQueue, RepairTool.PrintQueueClear, RiskLevel.Low, Reversibility.Irreversible, RequiresReboot: false),
        new(SlimUpdates, RepairTool.UpdateDownloadsClear, RiskLevel.Safe, Reversibility.Irreversible, RequiresReboot: false),
        new(SlimDelivery, RepairTool.DeliveryOptimizationClear, RiskLevel.Safe, Reversibility.Irreversible, RequiresReboot: false),
        new(SlimComponents, RepairTool.ComponentStoreCleanup, RiskLevel.Low, Reversibility.Irreversible, RequiresReboot: false),
        new(HibernationOff, RepairTool.HibernationOff, RiskLevel.Low, Reversibility.Irreversible, RequiresReboot: false, AppliesWhen: static c => Equals(c.Registry.GetValue(HibernateEnabled), RegistryValue.FromDWord(1))),
        new(HibernationOn, RepairTool.HibernationOn, RiskLevel.Low, Reversibility.Irreversible, RequiresReboot: false, AppliesWhen: static c => Equals(c.Registry.GetValue(HibernateEnabled), RegistryValue.FromDWord(0))),
    ];

    public static IReadOnlyList<IActionProvider> Providers { get; } =
    [
        .. Repairs.Select(static r => new RepairProvider(r)),
        new LeftoverProvider(LeftoversUser, ActionScope.CurrentUser),
        new LeftoverProvider(LeftoversMachine, ActionScope.Machine),
        new RegistryOrphanProvider(RegistryUser, ActionScope.CurrentUser),
        new RegistryOrphanProvider(RegistryMachine, ActionScope.Machine),
    ];
}
