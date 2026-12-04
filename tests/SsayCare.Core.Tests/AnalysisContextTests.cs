using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Testing;

namespace SsayCare.Core.Tests;

public sealed class AnalysisContextTests
{
    [Fact]
    public void Registry_view_cannot_be_cast_back_to_writable_registry()
    {
        var ctx = new AnalysisContext(new InMemoryFileSystem(), new InMemoryRegistry(), TestOs.Win11Pro24H2, new FakeClock(), TestOs.StandardUser);

        ctx.Registry.Should().NotBeAssignableTo<IRegistry>();
        ctx.FileSystem.Should().NotBeAssignableTo<ISecureFileOps>();
    }
}
