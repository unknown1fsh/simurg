using SsayCare.Core.Actions;
using SsayCare.Core.Actions.Registry;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Findings;
using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Privacy.Policies;

/// <summary>
/// Katalogdaki, bu sistemle uyumlu ve henüz uygulanmamış politikaları bulgu yapar. Önerilen girdiler varsayılan seçilidir.
/// Windows bir politikayı sonradan geri çevirirse (güncelleme, başka araç) analiz onu yeniden bulgu olarak gösterir.
/// </summary>
internal sealed class PolicyPlanner(IReadOnlyList<PolicyDefinition> policies) : IRegistryPlanner
{
    public IReadOnlyList<PlannedChange> Plan(AnalysisContext context, ActionEnvironment environment, ICollection<AnalysisWarning> warnings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var changes = new List<PlannedChange>();
        foreach (var policy in policies)
        {
            ct.ThrowIfCancellationRequested();
            if (policy.Compatibility.Evaluate(context.Os) != CompatibilityStatus.Supported)
            {
                continue;
            }

            var edits = policy.Values
                .Select(v => (v.Path, Target: v.Value, Current: context.Registry.GetValue(v.Path)))
                .Where(static c => !Equals(c.Current, c.Target))
                .Select(static c => new RegistryEdit(c.Path, c.Current, c.Target))
                .ToList();
            if (edits.Count == 0)
            {
                continue;
            }

            var finding = new Finding(
                new FindingId("policy:" + policy.Key),
                new LocalizedText(PrivacyText.PolicyFinding, [LocalizedText.ResourceArg(PrivacyText.PolicyTitle(policy.Key)), PrivacyText.Badge(policy.Badge)]),
                new LocalizedText(PrivacyText.PolicyWhy(policy.Key)),
                policy.Badge == PolicyBadge.NotRecommended ? RiskLevel.Moderate : RiskLevel.Low,
                new NoGain(),
                [.. edits.Select(static e => new Evidence(EvidenceKind.RegistryValue, e.Path.ToString()))],
                selectedByDefault: policy.Badge == PolicyBadge.Recommended);
            changes.Add(new PlannedChange(finding, edits));
        }

        return changes;
    }
}
