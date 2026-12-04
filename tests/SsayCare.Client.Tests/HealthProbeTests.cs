using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SsayCare.Client.FloatingButton;
using SsayCare.Ipc.Client;
using SsayCare.Ipc.Protocol;

namespace SsayCare.Client.Tests;

public sealed class HealthProbeTests
{
    [Theory]
    [InlineData(0, true, HealthRing.Good)]
    [InlineData(1, true, HealthRing.Attention)]
    [InlineData(0, false, HealthRing.Attention)]
    public async Task Ring_reflects_measured_engine_state(int interrupted, bool protection, HealthRing expected)
    {
        var engine = Substitute.For<IEngineGateway>();
        engine.SendAsync<EngineStatusResult>(Arg.Any<IpcCommand>(), null, Arg.Any<CancellationToken>())
            .Returns(new EngineStatusResult("1", 10, interrupted));
        engine.SendAsync<RestorePointStatusResult>(Arg.Any<IpcCommand>(), null, Arg.Any<CancellationToken>())
            .Returns(new RestorePointStatusResult(new SsayCare.Core.Safety.RestorePointStatus(protection, null)));

        (await HealthProbe.ProbeAsync(engine, CancellationToken.None)).Should().Be(expected);
    }

    [Fact]
    public async Task Unreachable_engine_is_unknown_not_an_error()
    {
        var engine = Substitute.For<IEngineGateway>();
        engine.SendAsync<EngineStatusResult>(Arg.Any<IpcCommand>(), null, Arg.Any<CancellationToken>())
            .ThrowsAsync(new EngineCommandException("engine.unavailable", "no pipe"));

        (await HealthProbe.ProbeAsync(engine, CancellationToken.None)).Should().Be(HealthRing.Unknown);
    }
}
