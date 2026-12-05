using System.Globalization;
using SsayCare.App.ViewModels;
using SsayCare.Client;
using SsayCare.Client.Settings;
using SsayCare.Core.Actions;
using SsayCare.Core.Health;
using SsayCare.Core.Ports;
using SsayCare.Core.Safety;
using SsayCare.Ipc.Protocol;

namespace SsayCare.App.Tests;

public sealed class SetupWizardTests
{
    private static readonly CultureInfo EnglishWindows = new("en-US");

    [Fact]
    public void Wizard_runs_until_setup_is_completed()
    {
        SetupWizardViewModel.IsNeeded(new AppSettings()).Should().BeTrue();
        SetupWizardViewModel.IsNeeded(new AppSettings { Language = "en", LanguageChosen = true }).Should().BeTrue();
        SetupWizardViewModel.IsNeeded(new AppSettings { SetupCompleted = true }).Should().BeFalse();
    }

    [Fact]
    public void Starts_on_the_language_page_with_English_first()
    {
        var wizard = Create(out _, out _, out _);

        wizard.Page.Should().Be(SetupPage.Language);
        wizard.LanguageOptions.Select(static o => o.Code).Should().Equal("en", "tr");
        wizard.LanguageOptions[1].Action.Should().Be("Türkçe ile devam et");
        wizard.LanguageTitleTurkish.Should().Be("Dilinizi seçin");
    }

    [Theory]
    [InlineData("tr-TR", "tr")]
    [InlineData("de-DE", "en")]
    public void Windows_language_is_suggested(string windows, string expected) =>
        Create(out _, out _, out _, new CultureInfo(windows)).LanguageOptions.Single(static o => o.IsSuggested).Code.Should().Be(expected);

    [Fact]
    public void Fresh_install_suggests_floating_button_and_start_with_windows()
    {
        var wizard = Create(out _, out _, out _);

        wizard.ShowFloatingButton.Should().BeTrue();
        wizard.StartWithWindows.Should().BeTrue();
        wizard.ExpertMode.Should().BeFalse();
    }

    [Fact]
    public void Existing_preferences_are_kept_as_defaults()
    {
        var store = new MemoryStore(new AppSettings { Language = "tr", ExpertMode = true, FloatingButton = new FloatingButtonSettings { Visible = false } });
        var wizard = new SetupWizardViewModel(store, new FakeStartup(), new FakeEngine(), static () => true, static _ => { }, EnglishWindows);

        wizard.LanguageOptions.Single(static o => o.IsSuggested).Code.Should().Be("tr");
        wizard.ShowFloatingButton.Should().BeFalse();
        wizard.StartWithWindows.Should().BeFalse();
        wizard.ExpertMode.Should().BeTrue();
    }

    [Fact]
    public void Choosing_a_language_applies_it_and_opens_preferences_without_saving()
    {
        string? applied = null;
        var store = new MemoryStore(new AppSettings());
        var wizard = new SetupWizardViewModel(store, new FakeStartup(), new FakeEngine(), static () => true, code => applied = code, EnglishWindows);

        wizard.ChooseLanguageCommand.Execute("tr");

        applied.Should().Be("tr");
        wizard.Page.Should().Be(SetupPage.Preferences);
        store.Writes.Should().Be(0);
    }

    [Fact]
    public void Unknown_language_is_ignored()
    {
        var wizard = Create(out _, out _, out _);

        wizard.ChooseLanguageCommand.Execute("de");

        wizard.Page.Should().Be(SetupPage.Language);
    }

    [Fact]
    public async Task Continue_saves_preferences_and_runs_read_only_preparation()
    {
        var store = new MemoryStore(new AppSettings());
        var startup = new FakeStartup();
        var engine = new FakeEngine();
        var trayStarted = false;
        var wizard = new SetupWizardViewModel(store, startup, engine, () => trayStarted = true, static _ => { }, EnglishWindows);
        wizard.ChooseLanguageCommand.Execute("en");
        wizard.ShowFloatingButton = false;
        wizard.ResourceAlerts = true;

        await wizard.ContinueCommand.ExecuteAsync(null);

        store.Current.Language.Should().Be("en");
        store.Current.LanguageChosen.Should().BeTrue();
        store.Current.SetupCompleted.Should().BeTrue();
        store.Current.StartWithWindows.Should().BeTrue();
        store.Current.ExpertMode.Should().BeFalse();
        store.Current.FloatingButton.Visible.Should().BeFalse();
        store.Current.ResourceAlerts.Enabled.Should().BeTrue();
        startup.IsEnabled.Should().BeTrue();
        trayStarted.Should().BeTrue();
        engine.Commands.Select(static c => c.GetType()).Should().Equal(typeof(GetEngineStatusCommand), typeof(GetRestorePointStatusCommand), typeof(GetHealthCommand));
        wizard.Steps.Should().HaveCount(5).And.OnlyContain(static s => s.State == SetupStepState.Done);
        wizard.IsReady.Should().BeTrue();
        wizard.HasWarnings.Should().BeFalse();
        wizard.Steps[3].Detail.Should().Contain("87");
        wizard.FirstCheck!.Score.Value.Should().Be(87);
        wizard.Steps[1].Detail.Should().Contain("0.1.2").And.NotContain("+");
    }

    [Fact]
    public async Task Engine_failure_is_a_warning_and_setup_still_finishes()
    {
        var store = new MemoryStore(new AppSettings());
        var wizard = new SetupWizardViewModel(store, new FakeStartup(), new FakeEngine(fail: true), static () => true, static _ => { }, EnglishWindows);
        wizard.ChooseLanguageCommand.Execute("en");

        await wizard.ContinueCommand.ExecuteAsync(null);

        wizard.IsReady.Should().BeTrue();
        wizard.HasWarnings.Should().BeTrue();
        wizard.ReadyNote.Should().NotBeNull();
        wizard.Steps.Count(static s => s.State == SetupStepState.Warning).Should().Be(3);
        store.Current.SetupCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task Start_with_windows_failure_does_not_claim_it_is_on()
    {
        var store = new MemoryStore(new AppSettings());
        var wizard = new SetupWizardViewModel(store, new FakeStartup(fail: true), new FakeEngine(), static () => true, static _ => { }, EnglishWindows);
        wizard.ChooseLanguageCommand.Execute("en");

        await wizard.ContinueCommand.ExecuteAsync(null);

        wizard.Steps[0].State.Should().Be(SetupStepState.Warning);
        store.Current.StartWithWindows.Should().BeFalse();
        store.Current.SetupCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task Start_finishes_only_after_preparation()
    {
        var wizard = Create(out _, out _, out _);
        var finished = 0;
        wizard.Finished += (_, _) => finished++;

        wizard.StartCommand.Execute(null);
        finished.Should().Be(0);
        wizard.Completed.Should().BeFalse();

        wizard.ChooseLanguageCommand.Execute("en");
        await wizard.ContinueCommand.ExecuteAsync(null);
        wizard.StartCommand.Execute(null);

        finished.Should().Be(1);
        wizard.Completed.Should().BeTrue();
    }

    private static SetupWizardViewModel Create(out MemoryStore store, out FakeStartup startup, out FakeEngine engine, CultureInfo? windows = null)
    {
        store = new MemoryStore(new AppSettings());
        startup = new FakeStartup();
        engine = new FakeEngine();
        return new SetupWizardViewModel(store, startup, engine, static () => true, static _ => { }, windows ?? EnglishWindows);
    }

    private sealed class MemoryStore(AppSettings initial) : ISettingsStore
    {
        public AppSettings Current { get; private set; } = initial;

        public int Writes { get; private set; }

        public event EventHandler<AppSettings>? Changed;

        public void Update(Func<AppSettings, AppSettings> change)
        {
            Current = change(Current);
            Writes++;
            Changed?.Invoke(this, Current);
        }
    }

    private sealed class FakeStartup(bool fail = false) : IStartupRegistration
    {
        public bool IsEnabled { get; private set; }

        public void SetEnabled(bool enabled)
        {
            if (fail)
            {
                throw new UnauthorizedAccessException();
            }

            IsEnabled = enabled;
        }
    }

    private sealed class FakeEngine(bool fail = false) : IEngineGateway
    {
        public List<IpcCommand> Commands { get; } = [];

        public EngineConnectionState State => EngineConnectionState.Connected;

        public HelloResult? Session => null;

        public event EventHandler? StateChanged
        {
            add { }
            remove { }
        }

        public Task<TResult> SendAsync<TResult>(IpcCommand command, IProgress<ActionProgress>? progress, CancellationToken ct)
            where TResult : IpcResult
        {
            Commands.Add(command);
            if (fail)
            {
                throw new TimeoutException();
            }

            var now = DateTimeOffset.UtcNow;
            IpcResult result = command switch
            {
                GetEngineStatusCommand => new EngineStatusResult("0.1.2+48e1e58ff6865b55", 3, 0),
                GetRestorePointStatusCommand => new RestorePointStatusResult(new RestorePointStatus(true, null)),
                GetHealthCommand => new HealthResult(new HealthScore(87, [], [], now), new MetricSample(now, 0, 0, 0, 0, 0, 87)),
                _ => throw new NotSupportedException(command.GetType().Name),
            };
            return Task.FromResult((TResult)result);
        }
    }
}
