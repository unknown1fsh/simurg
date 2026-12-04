using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SsayCare.Core.Primitives;
using SsayCare.Ipc.Client;
using SsayCare.Ipc.Protocol;

namespace SsayCare.Client.Tests;

public sealed class SettingsDriftWatcherTests
{
    private readonly IEngineGateway _engine = Substitute.For<IEngineGateway>();
    private readonly List<string> _notes = [];

    [Fact]
    public async Task Notifies_once_per_distinct_drift_set_and_stays_quiet_without_drift()
    {
        var watcher = new SettingsDriftWatcher(_engine, new Notes(_notes));
        Returns([]);
        (await watcher.CheckAsync(CancellationToken.None)).Should().Be(0);

        Returns([Item("A", "0")]);
        await watcher.CheckAsync(CancellationToken.None);
        await watcher.CheckAsync(CancellationToken.None);

        Returns([Item("A", "0"), Item("B", null)]);
        await watcher.CheckAsync(CancellationToken.None);

        _notes.Should().HaveCount(2);
    }

    [Fact]
    public async Task Unreachable_engine_is_silent()
    {
        _engine.SendAsync<SettingsDriftResult>(Arg.Any<IpcCommand>(), null, Arg.Any<CancellationToken>())
            .ThrowsAsync(new EngineCommandException("engine.unavailable", "no pipe"));

        (await new SettingsDriftWatcher(_engine, new Notes(_notes)).CheckAsync(CancellationToken.None)).Should().BeNull();
        _notes.Should().BeEmpty();
    }

    private void Returns(IReadOnlyList<DriftItem> items) =>
        _engine.SendAsync<SettingsDriftResult>(Arg.Any<IpcCommand>(), null, Arg.Any<CancellationToken>())
            .Returns(new SettingsDriftResult(items, 5));

    private static DriftItem Item(string target, string? current) =>
        new(ChangesetId.New(), new ActionId("privacy.policies.machine"), DateTimeOffset.UnixEpoch, target, "1", current);

    private sealed class Notes(List<string> notes) : IUserNotifier
    {
        public void Notify(string message) => notes.Add(message);
    }
}
