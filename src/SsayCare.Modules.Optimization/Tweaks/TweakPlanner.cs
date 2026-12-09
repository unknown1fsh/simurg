using SsayCare.Core.Actions;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Findings;
using SsayCare.Core.Primitives;
using SsayCare.Core.Actions.Registry;

namespace SsayCare.Modules.Optimization.Tweaks;

/// <summary>Katalogdaki, bu sistemle uyumlu ve henüz uygulanmamış ayarları bulgu yapar.</summary>
internal sealed class TweakPlanner(IReadOnlyList<TweakDefinition> tweaks) : IRegistryPlanner
{
    public IReadOnlyList<PlannedChange> Plan(AnalysisContext context, ActionEnvironment environment, ICollection<AnalysisWarning> warnings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var changes = new List<PlannedChange>();
        foreach (var tweak in tweaks)
        {
            if (tweak.Compatibility.Evaluate(context.Os) != CompatibilityStatus.Supported)
            {
                continue;
            }

            var current = tweak.Values.Select(v => (v.Path, Target: v.Value, Current: context.Registry.GetValue(v.Path))).ToList();
            if (tweak.AppliesOnlyIfPresent && current.Any(static c => c.Current is null))
            {
                continue;
            }

            if (tweak.OnlyFrom is { } from && current.Any(c => !Equals(c.Current, from)))
            {
                continue;
            }

            var edits = current
                .Where(static c => !Equals(c.Current, c.Target))
                .Select(static c => new RegistryEdit(c.Path, c.Current, c.Target))
                .ToList();
            if (edits.Count == 0)
            {
                continue;
            }

            var finding = new Finding(
                new FindingId("tweak:" + tweak.Key),
                new LocalizedText(OptimizationText.TweakTitle(tweak.Key)),
                new LocalizedText(OptimizationText.TweakWhy(tweak.Key)),
                RiskLevel.Low,
                new NoGain(),
                [.. edits.Select(static e => new Evidence(EvidenceKind.RegistryValue, e.Path.ToString()))],
                selectedByDefault: false);
            changes.Add(new PlannedChange(finding, edits));
        }

        return changes;
    }
}
