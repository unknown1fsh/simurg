using SsayCare.Core.Compatibility;
using SsayCare.Platform.Os;
using SsayCare.Platform.Registry;

namespace SsayCare.Platform.Tests;

public sealed class OsInfoProviderTests
{
    [Theory]
    [InlineData("Core", "Client", WindowsEdition.Home)]
    [InlineData("CoreSingleLanguage", "Client", WindowsEdition.Home)]
    [InlineData("Professional", "Client", WindowsEdition.Pro)]
    [InlineData("ProfessionalWorkstation", "Client", WindowsEdition.Pro)]
    [InlineData("Enterprise", "Client", WindowsEdition.Enterprise)]
    [InlineData("EnterpriseS", "Client", WindowsEdition.Enterprise)]
    [InlineData("IoTEnterprise", "Client", WindowsEdition.Enterprise)]
    [InlineData("Education", "Client", WindowsEdition.Education)]
    [InlineData("ServerDatacenter", "Server", WindowsEdition.Server)]
    [InlineData("Strange", "Client", WindowsEdition.Unknown)]
    [InlineData(null, null, WindowsEdition.Unknown)]
    public void Editions_are_mapped(string? editionId, string? installationType, WindowsEdition expected) =>
        OsInfoProvider.MapEdition(editionId, installationType).Should().Be(expected);

    [Fact]
    public void Reads_this_machine()
    {
        var os = new OsInfoProvider(new WindowsRegistry()).GetOsInfo();

        os.Build.Should().BeGreaterThanOrEqualTo(19045);
        os.Architecture.Should().BeOneOf(CpuArchitecture.X64, CpuArchitecture.Arm64);
        os.Edition.Should().NotBe(WindowsEdition.Unknown);
    }
}
