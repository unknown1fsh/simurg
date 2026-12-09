namespace SsayCare.Modules.Optimization;

/// <summary>Sunum katmanındaki .resx anahtarları. Engine dil bağımsızdır.</summary>
internal static class OptimizationText
{
    public const string PolicyDenied = Core.Actions.Registry.RegistryActionText.PolicyDenied;
    public const string ChangedSinceAnalysis = Core.Actions.Registry.RegistryActionText.ChangedSinceAnalysis;
    public const string WriteFailed = Core.Actions.Registry.RegistryActionText.WriteFailed;
    public const string NotPersisted = Core.Actions.Registry.RegistryActionText.NotPersisted;
    public const string ServiceProtected = "optimization.result.service-protected";
    public const string ServiceLocked = "optimization.result.service-locked";
    public const string ToolFailed = "optimization.result.tool-failed";
    public const string ActiveDependents = "optimization.warning.active-dependents";

    public const string StartupFinding = "optimization.startup.finding";
    public const string StartupWhyMissing = "optimization.startup.why.missing";
    public const string StartupWhyUnsigned = "optimization.startup.why.unsigned";
    public const string StartupWhyInvalid = "optimization.startup.why.invalid";
    public const string StartupWhySigned = "optimization.startup.why.signed";
    public const string StartupWhyShortcut = "optimization.startup.why.shortcut";
    public const string StartupWhyUnresolved = "optimization.startup.why.unresolved";
    public const string StartupImpactNotMeasured = "optimization.startup.impact-not-measured";

    public const string ContextMenuFinding = "optimization.context-menu.finding";
    public const string ContextMenuWhy = "optimization.context-menu.why";

    public const string ThirdPartyServiceWhy = "optimization.services.third-party.why";
    public const string TaskFinding = "optimization.startup.tasks.finding";
    public const string TaskWhy = "optimization.startup.tasks.why";
    public const string ServiceFinding = "optimization.services.finding";

    public const string DiskFinding = "optimization.disk.finding";
    public const string DiskWhyHdd = "optimization.disk.why.hdd";
    public const string DiskWhySsd = "optimization.disk.why.ssd";
    public const string DiskHealth = "optimization.disk.health";
    public const string DiskUnknownMedia = "optimization.disk.warning.unknown-media";
    public const string DiskUnhealthy = "optimization.disk.warning.unhealthy";

    public static string Title(string id) => id + ".title";

    public static string Description(string id) => id + ".description";

    public static string Signature(Core.Ports.SignatureState state) => "optimization.signature." + state;

    public static string TweakTitle(string key) => "optimization.tweak." + key + ".title";

    public static string TweakWhy(string key) => "optimization.tweak." + key + ".why";

    public static string ServiceWhy(string service) => "optimization.service." + service.ToLowerInvariant() + ".why";

    /// <summary>Çevrilecek argüman olarak başlangıç tipi adı.</summary>
    public static string StartType(Core.Registry.ServiceStartType type) => Core.Primitives.LocalizedText.ResourceArg("service-start." + type);
}
