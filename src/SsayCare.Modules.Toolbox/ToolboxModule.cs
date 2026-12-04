using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Modules.Toolbox.Leftovers;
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

    internal static IReadOnlyList<RepairDefinition> Repairs { get; } =
    [
        new(Sfc, RepairTool.SystemFileCheck, RiskLevel.Safe, Reversibility.Irreversible, RequiresReboot: false),
        new(Dism, RepairTool.ComponentStoreRepair, RiskLevel.Safe, Reversibility.Irreversible, RequiresReboot: false),
        new(ChkdskScan, RepairTool.DiskScan, RiskLevel.Safe, Reversibility.Irreversible, RequiresReboot: false, PerVolume: true),
        new(ChkdskSchedule, RepairTool.DiskCheckAtRestart, RiskLevel.Low, Reversibility.Irreversible, RequiresReboot: true, PerVolume: true),
        new(WindowsUpdateReset, RepairTool.WindowsUpdateReset, RiskLevel.Moderate, Reversibility.ReversibleViaRestorePoint, RequiresReboot: false),
        new(NetworkReset, RepairTool.NetworkReset, RiskLevel.Moderate, Reversibility.ReversibleViaRestorePoint, RequiresReboot: true),
        new(PrintQueue, RepairTool.PrintQueueClear, RiskLevel.Low, Reversibility.Irreversible, RequiresReboot: false),
    ];

    public static IReadOnlyList<IActionProvider> Providers { get; } =
    [
        .. Repairs.Select(static r => new RepairProvider(r)),
        new LeftoverProvider(LeftoversUser, ActionScope.CurrentUser),
        new LeftoverProvider(LeftoversMachine, ActionScope.Machine),
    ];
}
