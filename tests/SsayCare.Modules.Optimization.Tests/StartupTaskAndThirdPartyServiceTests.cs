using SsayCare.Core.Actions;
using SsayCare.Core.Registry;
using SsayCare.Testing;

namespace SsayCare.Modules.Optimization.Tests;

public sealed class StartupTaskAndThirdPartyServiceTests : IAsyncLifetime
{
    private const string Services = @"SYSTEM\CurrentControlSet\Services\";
    private OptimizationFixture _f = null!;

    public async ValueTask InitializeAsync() => _f = await OptimizationFixture.CreateAsync();

    public ValueTask DisposeAsync() => _f.DisposeAsync();

    [Fact]
    public async Task Only_enabled_third_party_tasks_are_disabled_and_rollback_enables_them()
    {
        var tasks = _f.Controls.Tasks.Tasks;
        tasks[@"\Contoso Updater"] = true;
        tasks[@"\Already Off"] = false;
        tasks[@"\Microsoft\Windows\Defrag\ScheduledDefrag"] = true;
        tasks[@"\Simurg\Quick Clean"] = true;

        var (analysis, result, changeset) = await _f.AnalyzeAndApplyAsync(_f.Create(OptimizationModule.StartupTasks));

        analysis.Findings.Should().ContainSingle().Which.SelectedByDefault.Should().BeFalse();
        result.Items.Should().ContainSingle().Which.Status.Should().Be(ItemStatus.Applied);
        tasks[@"\Contoso Updater"].Should().BeFalse();
        tasks[@"\Microsoft\Windows\Defrag\ScheduledDefrag"].Should().BeTrue();

        (await _f.Rollback().RollbackAsync(changeset, null, CancellationToken.None)).Failed.Should().Be(0);

        tasks[@"\Contoso Updater"].Should().BeTrue();
    }

    [Fact]
    public async Task Third_party_services_go_to_manual_but_windows_antivirus_and_own_services_are_never_offered()
    {
        AddService("ContosoUpdate", @"""C:\Program Files\Contoso\update.exe"" /svc");
        AddService("WindowsThing", @"%SystemRoot%\system32\svchost.exe -k netsvcs");
        AddService("ContosoAv", @"C:\Program Files\Av\av.exe", launchProtected: 3);
        AddService("WinDefend", @"C:\ProgramData\Microsoft\Windows Defender\Platform\1\MsMpEng.exe");
        AddService("SsayCareEngine", @"C:\Program Files\Simurg\Engine\SsayCare.Engine.exe");
        AddService("ContosoDriver", @"C:\Program Files\Contoso\driver.exe", type: 1);

        var (analysis, _, changeset) = await _f.AnalyzeAndApplyAsync(_f.Create(OptimizationModule.ServicesThirdParty));

        analysis.Findings.Should().ContainSingle().Which.Id.Value.Should().Be("service:contosoupdate");
        analysis.Findings[0].SelectedByDefault.Should().BeFalse();
        _f.Controls.Services.Services["ContosoUpdate"].Should().Be(ServiceStartType.Manual);

        await _f.Rollback().RollbackAsync(changeset, null, CancellationToken.None);

        _f.Controls.Services.Services["ContosoUpdate"].Should().Be(ServiceStartType.Automatic);
    }

    [Theory]
    [InlineData("510", true)]
    [InlineData("59", false)]
    public async Task Sticky_keys_shortcut_is_offered_only_from_the_windows_default(string flags, bool offered)
    {
        _f.SetString(RegistryRoot.CurrentUser, @"Control Panel\Accessibility\StickyKeys", "Flags", flags);

        var analysis = await _f.Create(OptimizationModule.TweaksUser).AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);

        analysis.Findings.Any(static f => f.Id.Value == "tweak:sticky-keys").Should().Be(offered);
    }

    private void AddService(string name, string image, uint type = 0x10, uint launchProtected = 0)
    {
        var key = new RegistryKeyPath(RegistryRoot.LocalMachine, Services + name);
        _f.Registry.SetValue(new RegistryValuePath(key, "Start"), RegistryValue.FromDWord(2));
        _f.Registry.SetValue(new RegistryValuePath(key, "Type"), RegistryValue.FromDWord(type));
        _f.Registry.SetValue(new RegistryValuePath(key, "LaunchProtected"), RegistryValue.FromDWord(launchProtected));
        _f.Registry.SetValue(new RegistryValuePath(key, "ImagePath"), RegistryValue.FromString(image));
        _f.Controls.Services.Services[name] = ServiceStartType.Automatic;
    }
}
