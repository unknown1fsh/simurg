using System.Globalization;
using SsayCare.App.ViewModels;
using SsayCare.Client.Settings;

namespace SsayCare.App.Tests;

public sealed class LanguagePickerTests
{
    [Fact]
    public void Fresh_install_asks_for_a_language() =>
        LanguagePickerViewModel.IsNeeded(new AppSettings()).Should().BeTrue();

    [Theory]
    [InlineData("", true)]
    [InlineData("tr", false)]
    [InlineData("en", false)]
    public void Answered_question_or_earlier_manual_choice_is_not_asked_again(string language, bool chosen) =>
        LanguagePickerViewModel.IsNeeded(new AppSettings { Language = language, LanguageChosen = chosen }).Should().BeFalse();

    [Fact]
    public void English_is_listed_first_and_each_option_speaks_its_own_language()
    {
        var picker = new LanguagePickerViewModel(new MemoryStore(), new CultureInfo("en-US"));

        picker.Options.Select(static o => o.Code).Should().Equal("en", "tr");
        picker.Options[0].Action.Should().Be("Continue in English");
        picker.Options[1].Action.Should().Be("Türkçe ile devam et");
        picker.TitleEnglish.Should().Be("Choose your language");
        picker.TitleTurkish.Should().Be("Dilinizi seçin");
    }

    [Theory]
    [InlineData("tr-TR", "tr")]
    [InlineData("en-US", "en")]
    [InlineData("de-DE", "en")]
    public void Windows_language_is_suggested(string windows, string expected) =>
        new LanguagePickerViewModel(new MemoryStore(), new CultureInfo(windows)).Options.Single(static o => o.IsSuggested).Code.Should().Be(expected);

    [Theory]
    [InlineData("tr")]
    [InlineData("en")]
    public void Choosing_saves_the_language_and_completes(string code)
    {
        var store = new MemoryStore();
        var picker = new LanguagePickerViewModel(store, new CultureInfo("en-US"));
        var completed = false;
        picker.Completed += (_, _) => completed = true;

        picker.ChooseCommand.Execute(code);

        picker.Chosen.Should().Be(code);
        completed.Should().BeTrue();
        store.Current.Language.Should().Be(code);
        store.Current.LanguageChosen.Should().BeTrue();
        LanguagePickerViewModel.IsNeeded(store.Current).Should().BeFalse();
    }

    [Fact]
    public void Unknown_language_is_ignored()
    {
        var store = new MemoryStore();
        var picker = new LanguagePickerViewModel(store, new CultureInfo("en-US"));

        picker.ChooseCommand.Execute("de");

        picker.Chosen.Should().BeNull();
        store.Current.LanguageChosen.Should().BeFalse();
    }

    private sealed class MemoryStore : ISettingsStore
    {
        public AppSettings Current { get; private set; } = new();

        public event EventHandler<AppSettings>? Changed;

        public void Update(Func<AppSettings, AppSettings> change)
        {
            Current = change(Current);
            Changed?.Invoke(this, Current);
        }
    }
}
