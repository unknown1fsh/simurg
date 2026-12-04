using SsayCare.Core.Actions;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Findings;
using SsayCare.Core.Primitives;

namespace SsayCare.Testing;

public static class Builders
{
    public static ActionDescriptor Descriptor(
        string id = "test.sample.action",
        RiskLevel risk = RiskLevel.Safe,
        Reversibility reversibility = Reversibility.FullyReversible,
        ActionScope scope = ActionScope.CurrentUser,
        bool requiresRestorePoint = false) =>
        new(
            new ActionId(id),
            ActionCategory.Cleaning,
            new LocalizedText("test.title"),
            new LocalizedText("test.description"),
            risk,
            reversibility,
            scope,
            requiresReboot: false,
            requiresRestorePoint,
            OsRequirement.Windows10V22H2OrLater);

    public static Finding Finding(string id = "f1", RiskLevel risk = RiskLevel.Safe, bool selected = true) =>
        new(
            new FindingId(id),
            new LocalizedText("finding.title"),
            new LocalizedText("finding.why"),
            risk,
            new BytesGain(1024, Certainty.Measured),
            [new Evidence(EvidenceKind.FilePath, "C:\\x")],
            selected);

    public static AnalysisResult Analysis(ActionDescriptor descriptor, params Finding[] findings) =>
        new(AnalysisId.New(), descriptor.Id, DateTimeOffset.UnixEpoch, findings, []);
}
