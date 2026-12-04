using SsayCare.Client.Uninstall;
using SsayCare.Core.Inventory;
using SsayCare.Core.Registry;
using SsayCare.Testing;

namespace SsayCare.Client.Tests;

public sealed class UninstallTests
{
    private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string System32 = @"C:\Windows\System32";
    private const string ProductCode = "{12345678-1234-1234-1234-123456789ABC}";
    private readonly InMemoryRegistry _registry = new();

    [Fact]
    public void Inventory_lists_programs_like_the_windows_list()
    {
        Add(RegistryRoot.LocalMachine, Uninstall, "App", ("DisplayName", "App"), ("UninstallString", @"C:\App\un.exe"), ("Publisher", "Contoso"));
        Add(RegistryRoot.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", ProductCode, ("DisplayName", "Old Tool"));
        SetDWord(RegistryRoot.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\" + ProductCode, "WindowsInstaller", 1);
        Add(RegistryRoot.CurrentUser, Uninstall, "Mine", ("DisplayName", "My App"), ("UninstallString", @"C:\Users\u\un.exe"));
        Add(RegistryRoot.LocalMachine, Uninstall, "Component", ("DisplayName", "Runtime part"), ("UninstallString", "x.exe"));
        SetDWord(RegistryRoot.LocalMachine, Uninstall + @"\Component", "SystemComponent", 1);
        Add(RegistryRoot.LocalMachine, Uninstall, "KB1", ("DisplayName", "Update for App"), ("UninstallString", "x.exe"), ("ParentKeyName", "App"));
        Add(RegistryRoot.LocalMachine, Uninstall, "NoWay", ("DisplayName", "No uninstaller"));
        Add(RegistryRoot.LocalMachine, Uninstall, "Nameless", ("UninstallString", "x.exe"));

        var programs = UninstallInventory.Read(_registry);

        programs.Select(static p => p.DisplayName).Should().Equal("App", "My App", "Old Tool");
        programs.Single(static p => p.DisplayName == "Old Tool").Should().Match<InstalledProgram>(static p => p.Scope == ProgramScope.Machine32 && p.ProductCode == ProductCode);
        programs.Single(static p => p.DisplayName == "My App").Scope.Should().Be(ProgramScope.User);
    }

    [Theory]
    [InlineData(@"""C:\Program Files\App\unins000.exe"" /SILENT", @"C:\Program Files\App\unins000.exe", "/SILENT")]
    [InlineData(@"C:\Program Files\App\uninstall.exe /S", @"C:\Program Files\App\uninstall.exe", "/S")]
    [InlineData(@"MsiExec.exe /X{AAAA}", @"C:\Windows\System32\MsiExec.exe", "/X{AAAA}")]
    [InlineData(@"RunDll32.exe C:\PROGRA~1\App\setup.dll,Remove", @"C:\Windows\System32\RunDll32.exe", @"C:\PROGRA~1\App\setup.dll,Remove")]
    public void Uninstall_strings_are_split_without_a_shell(string uninstall, string executable, string arguments)
    {
        UninstallCommandBuilder.Build(Program(uninstall), System32).Should().Be(new UninstallCommand(executable, arguments));
    }

    [Theory]
    [InlineData(@"cmd /c del C:\x")]
    [InlineData(@"""C:\App\remove.bat""")]
    [InlineData(@"..\tools\un.exe")]
    [InlineData(@"""unterminated")]
    public void Commands_that_need_a_shell_or_a_relative_path_are_refused(string uninstall)
    {
        UninstallCommandBuilder.Build(Program(uninstall), System32).Should().BeNull();
    }

    [Fact]
    public void Msi_products_use_msiexec_with_the_product_code_not_the_registry_text()
    {
        var program = Program("evil.exe /x") with { KeyName = ProductCode, IsMsi = true };

        UninstallCommandBuilder.Build(program, System32).Should().Be(new UninstallCommand(@"C:\Windows\System32\msiexec.exe", "/x " + ProductCode));
    }

    [Fact]
    public async Task The_outcome_waits_for_the_program_to_leave_the_list()
    {
        Add(RegistryRoot.LocalMachine, Uninstall, "App", ("DisplayName", "App"), ("UninstallString", @"C:\App\un.exe"));
        var program = UninstallInventory.Read(_registry).Single();
        var launcher = new FakeLauncher(() => _registry.DeleteKeyTree(program.Key));

        var outcome = await Uninstaller(launcher).UninstallAsync(program, CancellationToken.None);

        outcome.Should().Be(UninstallOutcome.Removed);
        launcher.Commands.Should().Equal(new UninstallCommand(@"C:\App\un.exe", string.Empty));
    }

    [Fact]
    public async Task A_program_that_stays_listed_or_a_declined_prompt_is_reported_honestly()
    {
        Add(RegistryRoot.LocalMachine, Uninstall, "App", ("DisplayName", "App"), ("UninstallString", @"C:\App\un.exe"));
        var program = UninstallInventory.Read(_registry).Single();

        (await Uninstaller(new FakeLauncher(() => { })).UninstallAsync(program, CancellationToken.None)).Should().Be(UninstallOutcome.StillInstalled);
        (await Uninstaller(new FakeLauncher(() => { }, declined: true)).UninstallAsync(program, CancellationToken.None)).Should().Be(UninstallOutcome.Declined);
        (await Uninstaller(new FakeLauncher(() => { })).UninstallAsync(Program("cmd /c x"), CancellationToken.None)).Should().Be(UninstallOutcome.Unsupported);
    }

    private ProgramUninstaller Uninstaller(FakeLauncher launcher) => new(launcher, _registry, System32, TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(5));

    private static InstalledProgram Program(string uninstall) =>
        new("App", ProgramScope.Machine, "App", null, null, null, uninstall, null, false, null, null);

    private void Add(RegistryRoot root, string parent, string name, params (string Name, string Value)[] values)
    {
        var key = new RegistryKeyPath(root, parent + "\\" + name);
        _registry.CreateKey(key);
        foreach (var (valueName, value) in values)
        {
            _registry.SetValue(new RegistryValuePath(key, valueName), RegistryValue.FromString(value));
        }
    }

    private void SetDWord(RegistryRoot root, string key, string name, uint value) =>
        _registry.SetValue(new RegistryValuePath(new RegistryKeyPath(root, key), name), RegistryValue.FromDWord(value));

    private sealed class FakeLauncher(Action onRun, bool declined = false) : IUninstallLauncher
    {
        public List<UninstallCommand> Commands { get; } = [];

        public Task<int?> RunAsync(UninstallCommand command, CancellationToken ct)
        {
            Commands.Add(command);
            onRun();
            return Task.FromResult(declined ? null : (int?)0);
        }
    }
}
