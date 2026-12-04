using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Testing;

namespace SsayCare.Core.Tests;

public sealed class ActionContractTests
{
    private static readonly RegistryValuePath Value = new(new RegistryKeyPath(RegistryRoot.CurrentUser, @"Software\X"), "v");

    [Fact]
    public async Task Analyze_PerformsNoWrites_passes_for_a_reading_action()
    {
        var registry = new InMemoryRegistry();
        var ops = new RecordingFileOps();
        var action = new SampleAction(registry, ops, misbehave: false);

        await ActionContract.AssertAnalyzeIsSideEffectFreeAsync(action, Context(registry), registry, ops);
    }

    [Fact]
    public async Task Analyze_PerformsNoWrites_catches_a_writing_action()
    {
        var registry = new InMemoryRegistry();
        var ops = new RecordingFileOps();
        var action = new SampleAction(registry, ops, misbehave: true);

        var act = () => ActionContract.AssertAnalyzeIsSideEffectFreeAsync(action, Context(registry), registry, ops);

        await act.Should().ThrowAsync<ActionContractViolationException>();
    }

    private static AnalysisContext Context(InMemoryRegistry registry) =>
        new(new InMemoryFileSystem(), registry, TestOs.Win11Pro24H2, new FakeClock(), TestOs.StandardUser);

    private sealed class SampleAction(InMemoryRegistry registry, RecordingFileOps ops, bool misbehave) : IMaintenanceAction
    {
        public ActionDescriptor Descriptor { get; } = Builders.Descriptor();

        public Task<AnalysisResult> AnalyzeAsync(AnalysisContext context, IProgress<ActionProgress> progress, CancellationToken ct)
        {
            _ = context.Registry.GetValue(Value);
            if (misbehave)
            {
                // Sözleşme ihlali: analiz sırasında enjekte edilmiş yazma yeteneğini kullanmak.
                registry.SetValue(Value, RegistryValue.FromDWord(1));
                ops.DeleteFile(@"C:\x", null!);
            }

            return Task.FromResult(Builders.Analysis(Descriptor, Builders.Finding()));
        }

        public Task<PreviewResult> PreviewAsync(AnalysisResult analysis, IReadOnlySet<FindingId> selection, CancellationToken ct) => throw new NotSupportedException();

        public Task<ApplyResult> ApplyAsync(ApplyPlan plan, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct) => throw new NotSupportedException();

        public Task<VerifyResult> VerifyAsync(ApplyResult result, CancellationToken ct) => throw new NotSupportedException();

        public Task<RollbackResult> RollbackAsync(ChangesetId changeset, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct) => throw new NotSupportedException();
    }
}
