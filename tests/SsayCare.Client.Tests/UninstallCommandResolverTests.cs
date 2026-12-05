using SsayCare.Client.Setup;

namespace SsayCare.Client.Tests;

public sealed class UninstallCommandResolverTests
{
    private const string Cache = @"C:\ProgramData\Package Cache";
    private const string System32 = @"C:\Windows\System32";
    private const string ProductCode = "{76E10F53-B449-4E83-BB3B-DD08D3CDFBC4}";

    private static UninstallEntry Bundle(string uninstallString, string upgradeCode = UninstallCommandResolver.BundleUpgradeCode) =>
        new([upgradeCode], uninstallString);

    [Fact]
    public void Setup_bundle_uninstaller_is_preferred()
    {
        var entry = Bundle($"\"{Cache}\\{{B7D97E93-51C8-4799-BEEB-2C16A9A48EB4}}\\Simurg-Setup-0.1.0-x64.exe\"  /uninstall");

        var command = UninstallCommandResolver.Resolve([entry], ProductCode, Cache, System32);

        command.Should().Be(new UninstallCommand(@"C:\ProgramData\Package Cache\{B7D97E93-51C8-4799-BEEB-2C16A9A48EB4}\Simurg-Setup-0.1.0-x64.exe", "/uninstall"));
    }

    [Fact]
    public void Arguments_from_the_registry_are_never_used()
    {
        var entry = Bundle($"\"{Cache}\\{{B7D97E93-51C8-4799-BEEB-2C16A9A48EB4}}\\Simurg-Setup.exe\" /install /quiet EVIL=1");

        UninstallCommandResolver.Resolve([entry], null, Cache, System32)!.Arguments.Should().Be("/uninstall");
    }

    [Theory]
    [InlineData(@"""C:\Users\Public\Simurg-Setup.exe"" /uninstall")]
    [InlineData(@"""C:\ProgramData\Package Cache\..\Evil\setup.exe"" /uninstall")]
    [InlineData(@"C:\ProgramData\Package Cache\{id}\Simurg-Setup.exe /uninstall")]
    [InlineData(@"""Package Cache\{id}\Simurg-Setup.exe""")]
    [InlineData(@"""C:\ProgramData\Package Cache\{id}\Simurg-Setup.cmd""")]
    [InlineData("")]
    public void Bundle_paths_outside_the_package_cache_fall_back_to_msiexec(string uninstallString)
    {
        var command = UninstallCommandResolver.Resolve([Bundle(uninstallString)], ProductCode, Cache, System32);

        command.Should().Be(new UninstallCommand(@"C:\Windows\System32\msiexec.exe", "/x " + ProductCode));
    }

    [Fact]
    public void Other_bundles_are_ignored()
    {
        var other = Bundle($"\"{Cache}\\{{11111111-1111-1111-1111-111111111111}}\\other.exe\" /uninstall", "{00000000-0000-0000-0000-000000000001}");

        UninstallCommandResolver.Resolve([other], null, Cache, System32).Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-guid & calc.exe")]
    public void Without_a_bundle_or_valid_product_code_nothing_is_run(string? productCode) =>
        UninstallCommandResolver.Resolve([], productCode, Cache, System32).Should().BeNull();

    [Fact]
    public void Product_code_is_normalized()
    {
        var command = UninstallCommandResolver.Resolve([], "76e10f53-b449-4e83-bb3b-dd08d3cdfbc4", Cache, System32);

        command!.Arguments.Should().Be("/x " + ProductCode);
    }
}
