using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Exceptions;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Safety.Journal;
using SsayCare.Testing;

namespace SsayCare.Safety.Tests;

public sealed class SqliteChangeJournalTests : IDisposable
{
    private static readonly ChangeRecord Sample = new RegistryValueSet(
        new RegistryValuePath(new RegistryKeyPath(RegistryRoot.CurrentUser, @"Software\X"), "v"), null, RegistryValue.FromDWord(1));

    private readonly TempDirectory _temp = new();
    private readonly FakeClock _clock = new();

    private string DbPath => _temp.Combine("journal.db");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    private Task<SqliteChangeJournal> OpenAsync() => SqliteChangeJournal.OpenAsync(DbPath, _clock, CancellationToken.None);

    private static ChangesetInfo Info() => new(new ActionId("test.sample.action"), AnalysisId.New(), ActionScope.CurrentUser, "S-1-5-21-1");

    [Fact]
    public async Task Prepared_record_is_durable_before_apply()
    {
        var journal = await OpenAsync();
        var cs = await journal.BeginChangesetAsync(Info(), CancellationToken.None);
        await journal.PrepareAsync(cs, Sample, CancellationToken.None);

        // Çökme benzetimi: süreç değişikliği yapmadan ölür; yeni bir örnek kaydı görmeli.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var reopened = await OpenAsync();

        var entries = await reopened.GetEntriesAsync(cs, CancellationToken.None);
        entries.Should().ContainSingle().Which.State.Should().Be(ChangeState.Prepared);
        entries[0].Record.Should().Be(Sample);
        (await reopened.FindInterruptedAsync(CancellationToken.None)).Should().ContainSingle(s => s.Id == cs);
    }

    [Fact]
    public async Task Commit_marks_applied_and_completion_clears_interrupted()
    {
        var journal = await OpenAsync();
        var cs = await journal.BeginChangesetAsync(Info(), CancellationToken.None);
        await using (var change = await journal.PrepareAsync(cs, Sample, CancellationToken.None))
        {
            await change.CommitAsync(CancellationToken.None);
        }

        await journal.CompleteChangesetAsync(cs, ChangesetOutcome.Completed, CancellationToken.None);

        (await journal.GetEntriesAsync(cs, CancellationToken.None)).Single().State.Should().Be(ChangeState.Applied);
        (await journal.FindInterruptedAsync(CancellationToken.None)).Should().BeEmpty();
        (await journal.GetChangesetAsync(cs, CancellationToken.None))!.Outcome.Should().Be(ChangesetOutcome.Completed);
    }

    [Fact]
    public async Task Disposing_without_commit_marks_not_applied()
    {
        var journal = await OpenAsync();
        var cs = await journal.BeginChangesetAsync(Info(), CancellationToken.None);
        await using (await journal.PrepareAsync(cs, Sample, CancellationToken.None))
        {
        }

        (await journal.GetEntriesAsync(cs, CancellationToken.None)).Single().State.Should().Be(ChangeState.NotApplied);
    }

    [Fact]
    public async Task Fail_records_error()
    {
        var journal = await OpenAsync();
        var cs = await journal.BeginChangesetAsync(Info(), CancellationToken.None);
        await using (var change = await journal.PrepareAsync(cs, Sample, CancellationToken.None))
        {
            await change.FailAsync("boom", CancellationToken.None);
        }

        var entry = (await journal.GetEntriesAsync(cs, CancellationToken.None)).Single();
        entry.State.Should().Be(ChangeState.Failed);
        entry.Error.Should().Be("boom");
    }

    [Fact]
    public async Task Illegal_transitions_are_rejected()
    {
        var journal = await OpenAsync();
        var cs = await journal.BeginChangesetAsync(Info(), CancellationToken.None);
        var change = await journal.PrepareAsync(cs, Sample, CancellationToken.None);

        var act = () => journal.SetEntryStateAsync(change.EntryId, ChangeState.RolledBack, null, CancellationToken.None);
        await act.Should().ThrowAsync<IllegalStateTransitionException>();

        await journal.SetEntryStateAsync(change.EntryId, ChangeState.NotApplied, null, CancellationToken.None);
        var again = () => journal.SetEntryStateAsync(change.EntryId, ChangeState.Applied, null, CancellationToken.None);
        await again.Should().ThrowAsync<IllegalStateTransitionException>();
    }

    [Fact]
    public async Task Completed_changeset_rejects_new_entries_and_only_allows_rollback_outcomes()
    {
        var journal = await OpenAsync();
        var cs = await journal.BeginChangesetAsync(Info(), CancellationToken.None);
        await journal.CompleteChangesetAsync(cs, ChangesetOutcome.Completed, CancellationToken.None);

        var prepare = () => journal.PrepareAsync(cs, Sample, CancellationToken.None);
        await prepare.Should().ThrowAsync<JournalException>();

        var recomplete = () => journal.CompleteChangesetAsync(cs, ChangesetOutcome.Failed, CancellationToken.None);
        await recomplete.Should().ThrowAsync<IllegalStateTransitionException>();

        await journal.CompleteChangesetAsync(cs, ChangesetOutcome.RolledBack, CancellationToken.None);
    }

    [Fact]
    public async Task Sequences_are_ordered_per_changeset_and_listing_is_newest_first()
    {
        var journal = await OpenAsync();
        var first = await journal.BeginChangesetAsync(Info(), CancellationToken.None);
        _clock.Advance(TimeSpan.FromMinutes(1));
        var second = await journal.BeginChangesetAsync(Info(), CancellationToken.None);
        await journal.PrepareAsync(second, Sample, CancellationToken.None);
        await journal.PrepareAsync(second, new FileDeleted(@"C:\t\a", 1), CancellationToken.None);

        (await journal.GetEntriesAsync(second, CancellationToken.None)).Select(e => e.Sequence).Should().Equal(1, 2);
        var list = await journal.ListChangesetsAsync(10, CancellationToken.None);
        list.Select(s => s.Id).Should().Equal(second, first);
        list[0].EntryCount.Should().Be(2);
    }

    [Fact]
    public async Task Unknown_changeset_is_rejected()
    {
        var journal = await OpenAsync();
        var act = () => journal.PrepareAsync(ChangesetId.New(), Sample, CancellationToken.None);
        await act.Should().ThrowAsync<JournalException>();
    }
}
