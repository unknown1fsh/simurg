using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Primitives;
using SsayCare.Ipc.Protocol;

namespace SsayCare.Ipc.Tests;

public sealed class MessageSerializationTests
{
    public static TheoryData<IpcCommand> Commands() =>
    [
        new HelloCommand(1, "1.0"),
        new GetEngineStatusCommand(),
        new GetRestorePointStatusCommand(),
        new ListChangesetsCommand(50),
        new ListInterruptedCommand(),
        new AnalyzeCommand(new ActionId("cleaning.system.user-temp"), new AnalyzeOptions()),
        new PreviewCommand(AnalysisId.New(), [new FindingId("f1")]),
        new ApplyCommand(AnalysisId.New(), [new FindingId("f1"), new FindingId("f2")], new ApplyOptions(AcknowledgeIrreversible: true)),
        new RollbackCommand(ChangesetId.New()),
    ];

    [Theory]
    [MemberData(nameof(Commands))]
    public void Every_command_round_trips(IpcCommand command)
    {
        var message = new RequestMessage(Guid.NewGuid(), command);

        var back = (RequestMessage)IpcJsonContext.Deserialize(IpcJsonContext.Serialize(message));

        back.CorrelationId.Should().Be(message.CorrelationId);
        back.Command.GetType().Should().Be(command.GetType());
        IpcJsonContext.Serialize(back).Should().Equal(IpcJsonContext.Serialize(message));
    }

    [Theory]
    [InlineData("""{"$type":"request","CorrelationId":"00000000-0000-0000-0000-000000000001","Command":{"$command":"process.run","Path":"cmd.exe"}}""")]
    [InlineData("""{"$type":"request","CorrelationId":"00000000-0000-0000-0000-000000000001","Command":{"$command":"engine.status","Path":"C:\\Windows"}}""")]
    [InlineData("""{"$type":"request","CorrelationId":"00000000-0000-0000-0000-000000000001","Command":{"$command":"action.analyze","Action":"C:\\Windows\\System32","Options":{}}}""")]
    [InlineData("""{"$type":"request","CorrelationId":"00000000-0000-0000-0000-000000000001","Command":{"$command":"action.preview","Analysis":"00000000-0000-0000-0000-000000000001","Selection":["..\\..\\x"]}}""")]
    [InlineData("""{"$type":"response","CorrelationId":"00000000-0000-0000-0000-000000000001","Result":null,"Error":null,"Extra":1}""")]
    [InlineData("""not json""")]
    [InlineData("""{"$type":"shell","Command":"x"}""")]
    public void Malformed_or_out_of_schema_messages_are_rejected(string json)
    {
        var act = () => IpcJsonContext.Deserialize(Encoding.UTF8.GetBytes(json));
        act.Should().Throw<IpcProtocolException>();
    }

    [Fact]
    public void Excessive_nesting_is_rejected()
    {
        var json = $$$"""{"$type":"request","CorrelationId":"00000000-0000-0000-0000-000000000001","Command":{"$command":"engine.status","x":{{{new string('[', 100)}}}{{{new string(']', 100)}}}}}""";
        var act = () => IpcJsonContext.Deserialize(Encoding.UTF8.GetBytes(json));
        act.Should().Throw<IpcProtocolException>();
    }
}
