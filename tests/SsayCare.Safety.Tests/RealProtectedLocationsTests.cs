using SsayCare.Core.Safety;
using SsayCare.Platform.FileSystem;
using SsayCare.Platform.Registry;
using SsayCare.Safety.Paths;
using SsayCare.Testing;

namespace SsayCare.Safety.Tests;

/// <summary>Bu makinenin gerçek korunan konumlarıyla salt okuma doğrulama.</summary>
public sealed class RealProtectedLocationsTests
{
    private static ProtectedLocations Real() =>
        new ProtectedLocationsProvider(_ => new WindowsRegistry(), _ => ProtectedLocationsProvider.ResolveKnownFolders(null))
            .GetFor(TestOs.StandardUser);

    [Fact]
    public void Real_locations_are_canonicalizable()
    {
        var act = () => new PathPolicy(Real());
        act.Should().NotThrow();
    }

    [Fact]
    public void Real_documents_and_system32_are_protected()
    {
        var locations = Real();
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);

        locations.DeniedSubtrees.Should().Contain(p => string.Equals(p, documents, StringComparison.OrdinalIgnoreCase));
        locations.DeniedSubtrees.Should().Contain(p => string.Equals(p, system32, StringComparison.OrdinalIgnoreCase));

        var policy = new PathPolicy(locations);
        var userTemp = Path.GetTempPath().TrimEnd('\\');
        policy.Evaluate(Path.Combine(userTemp, "a.tmp"), [userTemp]).Allowed.Should().BeTrue();
    }
}
