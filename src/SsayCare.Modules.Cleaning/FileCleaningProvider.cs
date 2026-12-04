using SsayCare.Core.Actions;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Cleaning;

/// <summary>Bir dosya temizlik eyleminin kataloğa kayıtlı tanımı.</summary>
internal sealed class FileCleaningProvider : IActionProvider
{
    private readonly Func<ActionEnvironment, IReadOnlyFileSystem, IReadOnlyList<CleaningTarget>> _targets;
    private readonly CleanupMode _mode;

    public FileCleaningProvider(string id, ActionScope scope, RiskLevel risk, CleanupMode mode, Func<ActionEnvironment, IReadOnlyFileSystem, IReadOnlyList<CleaningTarget>> targets, ActionCategory category = ActionCategory.Cleaning)
    {
        _targets = targets;
        _mode = mode;
        Descriptor = new ActionDescriptor(
            new ActionId(id),
            category,
            new LocalizedText(CleaningText.Title(id)),
            new LocalizedText(CleaningText.Description(id)),
            risk,
            mode == CleanupMode.Delete ? Reversibility.Irreversible : Reversibility.ReversibleViaQuarantine,
            scope,
            requiresReboot: false,
            requiresRestorePoint: risk >= RiskLevel.Moderate,
            OsRequirement.Windows10V22H2OrLater);
    }

    public ActionDescriptor Descriptor { get; }

    public IMaintenanceAction Create(ActionEnvironment environment) =>
        new FileCleaningAction(Descriptor, environment, ResolveTargets);

    private IReadOnlyList<CleaningTarget> ResolveTargets(ActionEnvironment environment, IReadOnlyFileSystem fileSystem)
    {
        var targets = _targets(environment, fileSystem);
        var mismatch = targets.FirstOrDefault(t => t.Mode != _mode || t.Risk > Descriptor.Risk);
        if (mismatch is not null)
        {
            // Tanım, eylemin beyan ettiği geri alınabilirlik/risk ile çelişemez.
            throw new InvalidOperationException($"{Descriptor.Id}: target '{mismatch.Key}' does not match the action's mode or risk.");
        }

        return targets;
    }
}
