using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Findings;
using SsayCare.Core.Primitives;
using SsayCare.Rules;
using SsayCare.Testing;

namespace SsayCare.Modules.Cleaning.Tests;

public sealed class FileCleaningActionTests : IAsyncLifetime
{
    private CleaningFixture _f = null!;

    public async ValueTask InitializeAsync() => _f = await CleaningFixture.CreateAsync();

    public ValueTask DisposeAsync() => _f.DisposeAsync();

    [Fact]
    public async Task Analyze_is_side_effect_free()
    {
        _f.File(@"profile\AppData\Local\Cache\a.tmp");
        var registry = new InMemoryRegistry();
        var ops = new RecordingFileOps();
        var action = Provider(CleanupMode.Delete, RiskLevel.Safe, "cache").Create(_f.Environment(ops));

        await ActionContract.AssertAnalyzeIsSideEffectFreeAsync(action, _f.AnalysisContext(registry), registry, ops);

        File.Exists(_f.Temp.Combine(@"profile\AppData\Local\Cache\a.tmp")).Should().BeTrue();
    }

    [Fact]
    public async Task Analyze_reports_measured_files_as_estimated_gain_with_evidence()
    {
        _f.File(@"profile\AppData\Local\Cache\a.tmp", "12345");
        _f.File(@"profile\AppData\Local\Cache\sub\b.tmp", "123");

        var analysis = await Provider(CleanupMode.Delete, RiskLevel.Safe, "cache").Create(_f.Environment())
            .AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);

        var finding = analysis.Findings.Should().ContainSingle().Subject;
        finding.Gain.Should().Be(new BytesGain(8, Certainty.Estimated));
        finding.Evidence.Should().Contain(e => e.Kind == EvidenceKind.Measurement && e.Subject == "2");
    }

    [Fact]
    public async Task Apply_deletes_old_files_and_journals_each_before_deleting()
    {
        var old = _f.File(@"profile\AppData\Local\Cache\old.tmp", "xx");
        var fresh = _f.File(@"profile\AppData\Local\Cache\fresh.tmp", "yy", age: TimeSpan.FromMinutes(5));
        var action = Provider(CleanupMode.Delete, RiskLevel.Safe, "cache", minimumAge: TimeSpan.FromDays(1)).Create(_f.Environment());

        var (_, result, changeset) = await _f.AnalyzeAndApplyAsync(action);

        File.Exists(old).Should().BeFalse();
        File.Exists(fresh).Should().BeTrue();
        result.TotalBytesFreed.Should().Be(2);
        var entries = await _f.Journal.GetEntriesAsync(changeset, CancellationToken.None);
        entries.Should().ContainSingle().Which.Should().Match<ChangeEntry>(e => e.Record is FileDeleted && e.State == ChangeState.Applied);
        (await action.VerifyAsync(result, CancellationToken.None)).Success.Should().BeTrue();
    }

    [Fact]
    public async Task Junction_inside_a_root_is_never_followed()
    {
        var outside = _f.File(@"outside\precious.doc");
        _f.File(@"profile\AppData\Local\Cache\a.tmp");
        Junctions.Create(_f.Temp.Combine(@"profile\AppData\Local\Cache\link"), _f.Temp.Combine("outside"));
        var action = Provider(CleanupMode.Delete, RiskLevel.Safe, "cache").Create(_f.Environment());

        var (analysis, _, _) = await _f.AnalyzeAndApplyAsync(action);

        File.Exists(outside).Should().BeTrue();
        analysis.Findings.Single().Evidence.Should().Contain(e => e.Kind == EvidenceKind.Measurement && e.Subject == "1");
    }

    [Fact]
    public async Task Excluded_folders_are_never_cleaned()
    {
        var kept = _f.File(@"profile\AppData\Local\Cache\keep\a.tmp");
        var cleaned = _f.File(@"profile\AppData\Local\Cache\b.tmp");
        _f.File(@"profile\AppData\Local\SsayCare\exclusions.txt", Path.GetDirectoryName(kept)!);

        await _f.AnalyzeAndApplyAsync(Provider(CleanupMode.Delete, RiskLevel.Safe, "cache").Create(_f.Environment()));

        File.Exists(kept).Should().BeTrue();
        File.Exists(cleaned).Should().BeFalse();
    }

    [Fact]
    public async Task An_unreadable_exclusion_list_stops_cleaning_with_a_warning()
    {
        _f.File(@"profile\AppData\Local\Cache\a.tmp");
        _f.File(@"profile\AppData\Local\SsayCare\exclusions.txt", new string('x', CleaningExclusions.MaxBytes + 1));

        var analysis = await Provider(CleanupMode.Delete, RiskLevel.Safe, "cache").Create(_f.Environment())
            .AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);

        analysis.Findings.Should().BeEmpty();
        analysis.Warnings.Should().ContainSingle().Which.Message.Key.Should().Be(CleaningText.ExclusionsUnreadable);
    }

    [Fact]
    public async Task File_changed_after_analysis_is_skipped()
    {
        var path = _f.File(@"profile\AppData\Local\Cache\a.tmp", "one");
        var action = Provider(CleanupMode.Delete, RiskLevel.Safe, "cache").Create(_f.Environment());
        var analysis = await action.AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);
        await File.WriteAllTextAsync(path, "changed content", TestContext.Current.CancellationToken);

        var changeset = await _f.Journal.BeginChangesetAsync(new ChangesetInfo(action.Descriptor.Id, analysis.Id, ActionScope.CurrentUser, "S-1"), CancellationToken.None);
        var result = await action.ApplyAsync(ApplyPlan.Create(action.Descriptor, analysis, [analysis.Findings[0].Id], changeset, new ApplyOptions()), _f.Journal, new Progress<ActionProgress>(), CancellationToken.None);

        File.Exists(path).Should().BeTrue();
        result.Items.Single().Status.Should().Be(ItemStatus.Skipped);
    }

    [Fact]
    public async Task Locked_file_is_skipped_and_reported_as_in_use()
    {
        var path = _f.File(@"profile\AppData\Local\Cache\a.tmp");
        var action = Provider(CleanupMode.Delete, RiskLevel.Safe, "cache").Create(_f.Environment());

        ApplyResult result;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            (_, result, _) = await _f.AnalyzeAndApplyAsync(action);
        }

        File.Exists(path).Should().BeTrue();
        var item = result.Items.Single();
        item.Status.Should().Be(ItemStatus.Skipped);
        item.Message!.Args.Should().Equal("0", "0", "1", "0", "0");
    }

    [Fact]
    public async Task Running_blocking_process_prevents_apply_and_deselects_finding()
    {
        var path = _f.File(@"profile\AppData\Local\Cache\a.tmp");
        _f.Processes.Running.Add("browser");
        var action = Provider(CleanupMode.Delete, RiskLevel.Safe, "cache", blocking: "browser").Create(_f.Environment());

        var (analysis, result, _) = await _f.AnalyzeAndApplyAsync(action);

        analysis.Findings.Single().SelectedByDefault.Should().BeFalse();
        analysis.Warnings.Should().ContainSingle(w => w.Message.Args.Contains("browser"));
        result.Items.Single().Status.Should().Be(ItemStatus.Skipped);
        File.Exists(path).Should().BeTrue();
    }

    [Fact]
    public async Task Quarantined_files_are_restored_by_rollback()
    {
        var a = _f.File(@"profile\AppData\Local\Profile\History", "history-bytes");
        var b = _f.File(@"profile\AppData\Local\Profile\Cookies", "cookie-bytes");
        var action = Provider(CleanupMode.Quarantine, RiskLevel.Low, "profile", patterns: ["History", "Cookies"]).Create(_f.Environment());

        var (_, result, changeset) = await _f.AnalyzeAndApplyAsync(action);

        File.Exists(a).Should().BeFalse();
        result.TotalBytesFreed.Should().Be(0, "quarantined bytes are not freed until the TTL purge");
        result.Items.Single().Message!.Args[1].Should().Be("2");

        var rollback = await _f.Rollback().RollbackAsync(changeset, new Progress<ActionProgress>(), CancellationToken.None);

        rollback.RolledBack.Should().Be(2);
        (await File.ReadAllTextAsync(a, TestContext.Current.CancellationToken)).Should().Be("history-bytes");
        (await File.ReadAllTextAsync(b, TestContext.Current.CancellationToken)).Should().Be("cookie-bytes");
    }

    [Fact]
    public async Task User_scope_targets_outside_the_callers_appdata_are_dropped()
    {
        var elsewhere = _f.File(@"other-user\AppData\Local\Cache\x.tmp");
        var provider = new FileCleaningProvider("test.cleaning.escape", ActionScope.CurrentUser, RiskLevel.Safe, CleanupMode.Delete, (_, _) =>
        [
            new CleaningTarget("escape", new LocalizedText("t"), new LocalizedText("w"), [Path.GetDirectoryName(elsewhere)!], RiskLevel.Safe, CleanupMode.Delete),
        ]);

        var analysis = await provider.Create(_f.Environment()).AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);

        analysis.Findings.Should().BeEmpty();
        File.Exists(elsewhere).Should().BeTrue();
    }

    [Fact]
    public async Task Preview_lists_every_file_with_its_operation()
    {
        _f.File(@"profile\AppData\Local\Cache\a.tmp");
        _f.File(@"profile\AppData\Local\Cache\b.tmp");
        var action = Provider(CleanupMode.Delete, RiskLevel.Safe, "cache").Create(_f.Environment());
        var analysis = await action.AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);

        var preview = await action.PreviewAsync(analysis, analysis.Findings.Select(static f => f.Id).ToHashSet(), CancellationToken.None);

        preview.TotalItems.Should().Be(2);
        preview.IsTruncated.Should().BeFalse();
        preview.Items.Should().OnlyContain(i => i.Operation == PreviewOperation.DeleteFile);
    }

    [Fact]
    public void Only_safe_targets_may_be_deleted_directly()
    {
        var act = () => new CleaningTarget("x", new LocalizedText("t"), new LocalizedText("w"), [@"C:\x"], RiskLevel.Low, CleanupMode.Delete);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task Provider_rejects_targets_that_contradict_its_descriptor()
    {
        var provider = new FileCleaningProvider("test.cleaning.mismatch", ActionScope.CurrentUser, RiskLevel.Safe, CleanupMode.Delete, (_, _) =>
        [
            new CleaningTarget("q", new LocalizedText("t"), new LocalizedText("w"), [_f.Local], RiskLevel.Low, CleanupMode.Quarantine),
        ]);

        var act = () => provider.Create(_f.Environment()).AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    private static FileCleaningProvider Provider(CleanupMode mode, RiskLevel risk, string folder, TimeSpan? minimumAge = null, string? blocking = null, string[]? patterns = null) =>
        new("test.cleaning.sample", ActionScope.CurrentUser, risk, mode, (env, _) =>
        [
            new CleaningTarget("sample", new LocalizedText("t"), new LocalizedText("w"), [Path.Combine(env.User.LocalAppData, folder)], risk, mode)
            {
                MinimumAge = minimumAge ?? TimeSpan.Zero,
                BlockingProcesses = blocking is null ? [] : [blocking],
                Patterns = patterns ?? ["*"],
            },
        ]);
}
