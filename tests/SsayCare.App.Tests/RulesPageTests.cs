using System.IO;
using SsayCare.App.Services;
using SsayCare.App.ViewModels;
using SsayCare.Client.Rules;
using SsayCare.Rules;
using SsayCare.Testing;

namespace SsayCare.App.Tests;

public sealed class RulesPageTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Importing_writes_a_pack_the_engine_accepts_and_explains_what_was_skipped()
    {
        var ini = _temp.CreateFile("winapp2.ini", "[App Cache *]\nFileKey1=%LocalAppData%\\App\\Cache|*.*|RECURSE\n[Sys *]\nFileKey1=%WinDir%\\Temp|*.*\n");
        var store = new ImportedRulesStore(_temp.Combine("rules", "imported.json"));
        var dialogs = new Dialogs([ini]);
        var vm = new RulesViewModel(store, dialogs);

        await vm.ImportCommand.ExecuteAsync(null);

        vm.ErrorText.Should().BeNull();
        vm.RuleNames.Should().Equal("App Cache");
        vm.SkipLines.Should().ContainSingle();
        RulePackReader.Read(File.ReadAllBytes(_temp.Combine("rules", "imported.json")), RuleLimits.Imported).Rules.Should().ContainSingle();

        vm.ClearCommand.Execute(null);
        File.Exists(_temp.Combine("rules", "imported.json")).Should().BeFalse();
        vm.RuleNames.Should().BeEmpty();
    }

    [Fact]
    public async Task An_oversized_file_is_refused_without_touching_existing_rules()
    {
        var path = _temp.Combine("big.ini");
        using (var file = File.Create(path))
        {
            file.SetLength(ImportedRulesStore.MaxIniBytes + 1);
        }

        var store = new ImportedRulesStore(_temp.Combine("rules", "imported.json"));
        store.Save(Winapp2Importer.Import("[Keep *]\nFileKey1=%AppData%\\Keep|*.*").Pack);
        var vm = new RulesViewModel(store, new Dialogs([path]));

        await vm.ImportCommand.ExecuteAsync(null);

        vm.ErrorText.Should().NotBeNull();
        store.Load().Rules.Should().ContainSingle();
    }

    private sealed class Dialogs(IReadOnlyList<string> files) : IDialogService
    {
        public bool Confirm(string message) => true;

        public IReadOnlyList<string> PickFiles() => files;
    }
}
