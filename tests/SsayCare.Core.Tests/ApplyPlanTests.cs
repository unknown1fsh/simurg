using SsayCare.Core.Actions;
using SsayCare.Core.Exceptions;
using SsayCare.Core.Primitives;
using SsayCare.Testing;

namespace SsayCare.Core.Tests;

public sealed class ApplyPlanTests
{
    [Fact]
    public void Selection_must_come_from_the_analysis()
    {
        var descriptor = Builders.Descriptor();
        var analysis = Builders.Analysis(descriptor, Builders.Finding("f1"));

        var act = () => ApplyPlan.Create(descriptor, analysis, [new FindingId("injected")], ChangesetId.New(), new ApplyOptions());

        act.Should().Throw<InvalidApplyPlanException>().WithMessage("*not produced by this analysis*");
    }

    [Fact]
    public void Analysis_of_another_action_is_rejected()
    {
        var descriptor = Builders.Descriptor();
        var other = Builders.Descriptor(id: "test.other.action");
        var analysis = Builders.Analysis(other, Builders.Finding("f1"));

        var act = () => ApplyPlan.Create(descriptor, analysis, [new FindingId("f1")], ChangesetId.New(), new ApplyOptions());

        act.Should().Throw<InvalidApplyPlanException>();
    }

    [Fact]
    public void Empty_selection_is_rejected()
    {
        var descriptor = Builders.Descriptor();
        var analysis = Builders.Analysis(descriptor, Builders.Finding("f1"));

        var act = () => ApplyPlan.Create(descriptor, analysis, [], ChangesetId.New(), new ApplyOptions());

        act.Should().Throw<InvalidApplyPlanException>();
    }

    [Fact]
    public void Irreversible_RequiresExplicitConsent()
    {
        var descriptor = Builders.Descriptor(risk: RiskLevel.High, reversibility: Reversibility.Irreversible, requiresRestorePoint: true);
        var analysis = Builders.Analysis(descriptor, Builders.Finding("f1", RiskLevel.High, selected: false));

        var withoutConsent = () => ApplyPlan.Create(descriptor, analysis, [new FindingId("f1")], ChangesetId.New(), new ApplyOptions());
        withoutConsent.Should().Throw<InvalidApplyPlanException>();

        var plan = ApplyPlan.Create(descriptor, analysis, [new FindingId("f1")], ChangesetId.New(), new ApplyOptions(AcknowledgeIrreversible: true));
        plan.SelectedFindings.Should().ContainSingle();
    }
}
