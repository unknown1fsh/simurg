using SsayCare.Core.Actions;
using SsayCare.Core.Exceptions;
using SsayCare.Testing;

namespace SsayCare.Core.Tests;

public sealed class ActionDescriptorTests
{
    [Theory]
    [InlineData(RiskLevel.Moderate)]
    [InlineData(RiskLevel.High)]
    [InlineData(RiskLevel.Expert)]
    public void ModerateOrAbove_RequiresRestorePoint(RiskLevel risk)
    {
        var act = () => Builders.Descriptor(risk: risk, requiresRestorePoint: false);
        act.Should().Throw<InvalidActionDescriptorException>();

        Builders.Descriptor(risk: risk, requiresRestorePoint: true).RequiresRestorePoint.Should().BeTrue();
    }

    [Fact]
    public void ReversibleViaRestorePoint_requires_restore_point()
    {
        var act = () => Builders.Descriptor(reversibility: Reversibility.ReversibleViaRestorePoint);
        act.Should().Throw<InvalidActionDescriptorException>();
    }

    [Fact]
    public void Irreversible_above_safe_requires_restore_point()
    {
        var act = () => Builders.Descriptor(risk: RiskLevel.Low, reversibility: Reversibility.Irreversible);
        act.Should().Throw<InvalidActionDescriptorException>();
    }

    [Fact]
    public void Irreversible_safe_action_is_allowed_without_restore_point() =>
        Builders.Descriptor(reversibility: Reversibility.Irreversible).Risk.Should().Be(RiskLevel.Safe);
}
