using SsayCare.Core.Compatibility;
using SsayCare.Testing;

namespace SsayCare.Core.Tests;

public sealed class OsRequirementTests
{
    [Fact]
    public void Win11_requirement_rejects_win10() =>
        OsRequirement.Windows11V23H2OrLater.Evaluate(TestOs.Win10Home22H2).Should().Be(CompatibilityStatus.BuildTooOld);

    [Fact]
    public void Baseline_requirement_accepts_win11() =>
        OsRequirement.Windows10V22H2OrLater.Evaluate(TestOs.Win11Pro24H2).Should().Be(CompatibilityStatus.Supported);

    [Fact]
    public void Max_build_is_enforced() =>
        new OsRequirement(19045, 22631, EditionSet.All, ArchitectureSet.All).Evaluate(TestOs.Win11Pro24H2)
            .Should().Be(CompatibilityStatus.BuildTooNew);

    [Fact]
    public void Edition_mismatch_is_rejected() =>
        new OsRequirement(19045, null, EditionSet.Pro | EditionSet.Enterprise, ArchitectureSet.All).Evaluate(TestOs.Win10Home22H2)
            .Should().Be(CompatibilityStatus.EditionNotSupported);

    [Fact]
    public void Architecture_mismatch_is_rejected() =>
        new OsRequirement(19045, null, EditionSet.All, ArchitectureSet.Arm64).Evaluate(TestOs.Win11Pro24H2)
            .Should().Be(CompatibilityStatus.ArchitectureNotSupported);

    [Theory]
    [InlineData(WindowsEdition.Server, CompatibilityStatus.ServerNotSupported)]
    [InlineData(WindowsEdition.Unknown, CompatibilityStatus.EditionNotSupported)]
    public void Unknown_and_server_editions_are_conservatively_unsupported(WindowsEdition edition, CompatibilityStatus expected) =>
        OsRequirement.Windows10V22H2OrLater.Evaluate(TestOs.Win11Pro24H2 with { Edition = edition }).Should().Be(expected);
}
