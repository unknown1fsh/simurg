using SsayCare.Core.Actions;
using SsayCare.Core.Exceptions;
using SsayCare.Testing;

namespace SsayCare.Core.Tests;

public sealed class FindingTests
{
    [Theory]
    [InlineData(RiskLevel.Moderate)]
    [InlineData(RiskLevel.High)]
    [InlineData(RiskLevel.Expert)]
    public void RiskAboveLow_NotSelectedByDefault(RiskLevel risk)
    {
        var act = () => Builders.Finding(risk: risk, selected: true);
        act.Should().Throw<InvalidFindingException>();

        Builders.Finding(risk: risk, selected: false).SelectedByDefault.Should().BeFalse();
    }

    [Theory]
    [InlineData(RiskLevel.Safe)]
    [InlineData(RiskLevel.Low)]
    public void Safe_and_low_findings_may_be_preselected(RiskLevel risk) =>
        Builders.Finding(risk: risk, selected: true).SelectedByDefault.Should().BeTrue();
}
