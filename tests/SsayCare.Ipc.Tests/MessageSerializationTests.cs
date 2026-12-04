using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Findings;
using SsayCare.Core.Primitives;
using SsayCare.Core.Safety;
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
        new GetCatalogCommand(),
        new QuickCleanCommand(),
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

    [Fact]
    public void Results_carrying_localized_text_round_trip()
    {
        // Regresyon: LocalizedText iki public kurucuyla geri okunamıyordu; yalnızca istekler test edildiği için kaçmıştı.
        var descriptor = new ActionDescriptor(
            new ActionId("cleaning.system.user-temp"),
            ActionCategory.Cleaning,
            new LocalizedText("action.title"),
            new LocalizedText("action.description", "a", "b"),
            RiskLevel.Safe,
            Reversibility.Irreversible,
            ActionScope.CurrentUser,
            requiresReboot: false,
            requiresRestorePoint: false,
            OsRequirement.Windows10V22H2OrLater);
        IpcResult[] results =
        [
            new CatalogResult([descriptor]),
            new RestorePointStatusResult(new RestorePointStatus(true, null, LatestKnown: false)),
            new HelloResult(1, "1.0", "PC\\user", false),
            new EngineStatusResult("1.0", 3, 0),
            new ChangesetListResult([]),
            new AnalyzeResult(new AnalysisResult(
                AnalysisId.New(),
                descriptor.Id,
                DateTimeOffset.UnixEpoch,
                [new Finding(new FindingId("f1"), new LocalizedText("t"), new LocalizedText("w", "x"), RiskLevel.Safe, new BytesGain(10, Certainty.Estimated), [new Evidence(EvidenceKind.Measurement, "2", new LocalizedText("n"))], true)],
                [new AnalysisWarning(new LocalizedText("warn", "chrome"), "chrome")])),
            new PreviewCommandResult(new PreviewResult(AnalysisId.New(), [new PreviewItem(new FindingId("f1"), PreviewOperation.DeleteFile, @"C:\x", RiskLevel.Safe)], 5, false, false)),
            new ApplyCommandResult(new ApplyResult(ChangesetId.New(), [new ItemOutcome(new FindingId("f1"), ItemStatus.Applied, @"C:\x", new LocalizedText("m", "1"), 42)]), null),
            new RollbackCommandResult(new RollbackResult(ChangesetId.New(), 1, 0, 0, [])),
            new QuickCleanResult([new QuickCleanItem(descriptor.Id, null, 0, 0, [new AnalysisWarning(new LocalizedText("w"))])], 0),
        ];

        foreach (var result in results)
        {
            var message = new ResponseMessage(Guid.NewGuid(), result, null);
            var back = (ResponseMessage)IpcJsonContext.Deserialize(IpcJsonContext.Serialize(message));
            IpcJsonContext.Serialize(back).Should().Equal(IpcJsonContext.Serialize(message));
        }

        var catalog = (CatalogResult)((ResponseMessage)IpcJsonContext.Deserialize(IpcJsonContext.Serialize(new ResponseMessage(Guid.NewGuid(), results[0], null)))).Result!;
        catalog.Actions.Single().Description.Should().Be(new LocalizedText("action.description", "a", "b"));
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
