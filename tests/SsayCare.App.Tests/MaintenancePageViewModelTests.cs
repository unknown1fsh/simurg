using SsayCare.App.Services;
using SsayCare.Client;
using SsayCare.Client.Settings;
using SsayCare.App.ViewModels;
using SsayCare.Core.Actions;
using SsayCare.Core.Primitives;
using SsayCare.Ipc.Protocol;
using SsayCare.Testing;

namespace SsayCare.App.Tests;

public sealed class MaintenancePageViewModelTests : IDisposable
{
    private static readonly ActionDescriptor Cache = Builders.Descriptor("cleaning.test.cache", reversibility: Reversibility.Irreversible);
    private static readonly ActionDescriptor Cookies = Builders.Descriptor("cleaning.test.cookies", RiskLevel.Low, Reversibility.ReversibleViaQuarantine);
    private static readonly ActionDescriptor Registry = Builders.Descriptor("cleaning.test.risky", RiskLevel.Moderate, Reversibility.FullyReversible, requiresRestorePoint: true);
    private static readonly ActionDescriptor Machine = Builders.Descriptor("cleaning.test.machine", scope: ActionScope.Machine, reversibility: Reversibility.Irreversible);

    private readonly TempDirectory _temp = new();
    private readonly FakeEngine _engine = new([Cache, Cookies, Registry, Machine]);
    private readonly FakeDialogs _dialogs = new();
    private readonly SettingsStore _settings;

    public MaintenancePageViewModelTests() => _settings = new SettingsStore(_temp.Combine("settings.json"));

    public void Dispose()
    {
        _settings.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task Simple_mode_hides_moderate_and_higher_actions()
    {
        var vm = await LoadedAsync();

        vm.Actions.Single(a => a.Descriptor == Registry).IsVisible.Should().BeFalse();
        vm.HiddenNotice.Should().NotBeNull();

        _settings.Update(s => s with { ExpertMode = true });

        vm.Actions.Should().OnlyContain(a => a.IsVisible);
        vm.HiddenNotice.Should().BeNull();
    }

    [Fact]
    public async Task Analyze_runs_only_included_actions_the_caller_may_run()
    {
        var vm = await LoadedAsync();

        await vm.AnalyzeCommand.ExecuteAsync(null);

        _engine.Analyzed.Should().Equal(Cache.Id);
        vm.Actions.Single(a => a.Descriptor == Machine).CanRun.Should().BeFalse("machine scope needs an administrator");
        vm.Actions.Single(a => a.Descriptor == Cookies).IsIncluded.Should().BeFalse("only Safe actions are preselected");
        vm.HasFindings.Should().BeTrue();
    }

    [Fact]
    public async Task Declining_the_permanent_delete_confirmation_applies_nothing()
    {
        var vm = await AnalyzedAsync();
        _dialogs.Answer = false;

        await vm.ApplyCommand.ExecuteAsync(null);

        _dialogs.Asked.Should().ContainSingle();
        _engine.Applied.Should().BeEmpty();
        vm.PreviewLines.Should().NotBeEmpty("the user sees what would be deleted before being asked");
    }

    [Fact]
    public async Task Apply_sends_only_selected_findings_and_acknowledges_irreversibility_after_confirmation()
    {
        var vm = await AnalyzedAsync();
        vm.Actions.Single(a => a.Descriptor == Cache).Findings.Single(f => f.Id.Value == "b").IsSelected = false;

        await vm.ApplyCommand.ExecuteAsync(null);

        var apply = _engine.Applied.Should().ContainSingle().Subject;
        apply.Selection.Should().Equal(new FindingId("a"));
        apply.Options.AcknowledgeIrreversible.Should().BeTrue();
        vm.HasFindings.Should().BeFalse("an analysis is consumed by apply");
    }

    [Fact]
    public async Task Engine_errors_become_user_text_instead_of_exceptions()
    {
        var vm = new MaintenancePageViewModel(new FakeEngine([]) { Fail = true }, _dialogs, _settings);

        await vm.LoadCatalogCommand.ExecuteAsync(null);

        vm.ErrorText.Should().NotBeNullOrEmpty();
        vm.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task Optimization_page_shows_its_category_counts_changes_and_reports_restart()
    {
        var tweaks = Optimization("optimization.test.tweaks", RiskLevel.Low, reboot: true);
        var services = Optimization("optimization.test.services", RiskLevel.Moderate);
        var engine = new FakeEngine([Cache, tweaks, services]);
        _settings.Update(s => s with { ExpertMode = true });
        var vm = new MaintenancePageViewModel(engine, _dialogs, _settings, MaintenancePage.Optimization);
        await vm.LoadCatalogCommand.ExecuteAsync(null);

        vm.Actions.Select(a => a.Descriptor).Should().Equal(tweaks, services);
        vm.FooterNote.Should().NotBeNullOrEmpty();

        await vm.AnalyzeCommand.ExecuteAsync(null);

        engine.Analyzed.Should().Equal(tweaks.Id);
        vm.SelectionSummary.Should().Be(Localization.Loc.Format("optimization.page.selected", 2));

        await vm.ApplyCommand.ExecuteAsync(null);

        _dialogs.Asked.Should().BeEmpty("registry changes are reversible and need no permanent-delete confirmation");
        vm.StatusText.Should().Be(Localization.Loc.Format("optimization.page.applied", 2) + " " + Localization.Loc.Get("optimization.page.reboot"));
    }

    private static ActionDescriptor Optimization(string id, RiskLevel risk, bool reboot = false) =>
        new(
            new ActionId(id),
            ActionCategory.Optimization,
            new LocalizedText("test.title"),
            new LocalizedText("test.description"),
            risk,
            Reversibility.FullyReversible,
            ActionScope.CurrentUser,
            reboot,
            risk >= RiskLevel.Moderate,
            Core.Compatibility.OsRequirement.Windows10V22H2OrLater);

    private async Task<MaintenancePageViewModel> LoadedAsync()
    {
        var vm = new MaintenancePageViewModel(_engine, _dialogs, _settings);
        await vm.LoadCatalogCommand.ExecuteAsync(null);
        return vm;
    }

    private async Task<MaintenancePageViewModel> AnalyzedAsync()
    {
        var vm = await LoadedAsync();
        await vm.AnalyzeCommand.ExecuteAsync(null);
        return vm;
    }

    private sealed class FakeDialogs : IDialogService
    {
        public bool Answer { get; set; } = true;

        public List<string> Asked { get; } = [];

        public bool Confirm(string message)
        {
            Asked.Add(message);
            return Answer;
        }
    }

    private sealed class FakeEngine(IReadOnlyList<ActionDescriptor> catalog) : IEngineGateway
    {
        private readonly Dictionary<AnalysisId, ActionDescriptor> _analyses = [];

        public bool Fail { get; init; }

        public List<ActionId> Analyzed { get; } = [];

        public List<ApplyCommand> Applied { get; } = [];

        public EngineConnectionState State => EngineConnectionState.Connected;

        public HelloResult? Session { get; } = new(1, "1", "PC\\user", false);

        public event EventHandler? StateChanged
        {
            add { }
            remove { }
        }

        public Task<TResult> SendAsync<TResult>(IpcCommand command, IProgress<ActionProgress>? progress, CancellationToken ct)
            where TResult : IpcResult
        {
            if (Fail)
            {
                throw new Ipc.Client.EngineCommandException("engine.unavailable", "down");
            }

            IpcResult result = command switch
            {
                GetCatalogCommand => new CatalogResult(catalog),
                AnalyzeCommand analyze => Analyze(analyze),
                PreviewCommand preview => new PreviewCommandResult(new PreviewResult(
                    preview.Analysis,
                    preview.Selection.Select(f => new PreviewItem(f, _analyses[preview.Analysis].Category == ActionCategory.Optimization ? PreviewOperation.SetRegistryValue : PreviewOperation.DeleteFile, @"C:\temp\" + f.Value, RiskLevel.Safe)).ToList(),
                    preview.Selection.Count,
                    false,
                    false)),
                ApplyCommand apply => Apply(apply),
                _ => throw new NotSupportedException(command.GetType().Name),
            };
            return Task.FromResult((TResult)result);
        }

        private AnalyzeResult Analyze(AnalyzeCommand command)
        {
            Analyzed.Add(command.Action);
            var descriptor = catalog.Single(d => d.Id == command.Action);
            var analysis = Builders.Analysis(descriptor, Builders.Finding("a"), Builders.Finding("b"));
            _analyses[analysis.Id] = descriptor;
            return new AnalyzeResult(analysis);
        }

        private ApplyCommandResult Apply(ApplyCommand command)
        {
            Applied.Add(command);
            var items = command.Selection.Select(f => new ItemOutcome(f, ItemStatus.Applied, f.Value, null, 1024)).ToList();
            return new ApplyCommandResult(new ApplyResult(ChangesetId.New(), items), null);
        }
    }
}
