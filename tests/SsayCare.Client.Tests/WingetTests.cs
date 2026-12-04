using System.Text;
using SsayCare.Client.Repair;
using SsayCare.Client.Updates;

namespace SsayCare.Client.Tests;

public sealed class WingetTests
{
    private static readonly string[] EnglishTable =
    [
        "   - \r   \\ \r",
        "Name                          Id                        Version   Available Source",
        "------------------------------------------------------------------------------------",
        "BleachBit                     BleachBit.BleachBit       5.0.2.3065 6.0.6.633 winget",
        "Python 3.13.5 (64-bit)        Python.Python.3.13        3.13.5    3.13.17   winget",
        "Some Very Long Application N… Vendor.SomeVeryLongAppl…  1.0       2.0       winget",
        "2 upgrades available.",
        string.Empty,
        "The following packages have an upgrade available, but require explicit targeting for upgrade:",
        "Name      Id             Version Available Source",
        "-------------------------------------------------",
        "Discord   Discord.Discord 1.0.9  1.0.9200  winget",
    ];

    [Fact]
    public void Rows_of_every_table_are_parsed_and_the_footer_and_progress_are_ignored()
    {
        var upgrades = WingetOutputParser.ParseUpgrades(EnglishTable);

        upgrades.Select(static u => u.Id).Should().Equal(
            "BleachBit.BleachBit", "Python.Python.3.13", "Vendor.SomeVeryLongAppl…", "Discord.Discord");
        upgrades[1].Should().Be(new WingetUpgrade("Python 3.13.5 (64-bit)", "Python.Python.3.13", "3.13.5", "3.13.17", "winget"));
        upgrades[2].IdTruncated.Should().BeTrue();
    }

    [Fact]
    public void Localized_headers_are_found_by_position_and_wide_characters_count_twice()
    {
        string[] turkish =
        [
            "Ad              Kimlik            Sürüm Kullanılabilir Kaynak",
            "-------------------------------------------------------------",
            "微信            Tencent.WeChat    3.9   4.0            winget",
        ];

        WingetOutputParser.ParseUpgrades(turkish).Should().ContainSingle()
            .Which.Should().Be(new WingetUpgrade("微信", "Tencent.WeChat", "3.9", "4.0", "winget"));
    }

    [Fact]
    public void Output_without_a_table_means_no_upgrades_and_an_unknown_header_is_an_error()
    {
        WingetOutputParser.ParseUpgrades(["No installed package found matching input criteria."]).Should().BeEmpty();

        var act = () => WingetOutputParser.ParseUpgrades(["Name Id", "----------"]);
        act.Should().Throw<FormatException>();
    }

    [Fact]
    public async Task Listing_uses_fixed_arguments_and_drops_excluded_ids()
    {
        var runner = new ScriptedRunner(0, EnglishTable);

        var upgrades = await new WingetUpdater(runner, @"C:\w\winget.exe").ListAsync(["bleachbit.bleachbit"], CancellationToken.None);

        upgrades.Select(static u => u.Id).Should().NotContain("BleachBit.BleachBit").And.HaveCount(3);
        runner.Calls.Should().ContainSingle().Which.Should().Be("upgrade --include-unknown --accept-source-agreements --disable-interactivity");
    }

    [Theory]
    [InlineData(0, WingetUpgradeOutcome.Updated)]
    [InlineData(WingetUpdater.RebootRequiredToFinish, WingetUpgradeOutcome.RebootRequired)]
    [InlineData(WingetUpdater.UpdateNotApplicable, WingetUpgradeOutcome.NotApplicable)]
    [InlineData(1, WingetUpgradeOutcome.Failed)]
    public async Task An_upgrade_targets_exactly_one_id_silently(int exitCode, WingetUpgradeOutcome expected)
    {
        var runner = new ScriptedRunner(exitCode, []);
        var package = new WingetUpgrade("BleachBit", "BleachBit.BleachBit", "5", "6", "winget");

        var result = await new WingetUpdater(runner, @"C:\w\winget.exe").UpgradeAsync(package, null, CancellationToken.None);

        result.Outcome.Should().Be(expected);
        runner.Calls.Should().ContainSingle().Which.Should().Be(
            "upgrade --id BleachBit.BleachBit --exact --silent --accept-source-agreements --accept-package-agreements --disable-interactivity");
    }

    [Theory]
    [InlineData("Vendor.SomeVeryLongAppl…")]
    [InlineData("--source msstore")]
    [InlineData("a;b")]
    [InlineData("")]
    public async Task Truncated_or_unsafe_ids_are_refused(string id)
    {
        var runner = new ScriptedRunner(0, []);

        var act = () => new WingetUpdater(runner, @"C:\w\winget.exe").UpgradeAsync(new WingetUpgrade("x", id, "1", "2", "winget"), null, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
        runner.Calls.Should().BeEmpty();
    }

    private sealed class ScriptedRunner(int exitCode, IReadOnlyList<string> output) : ICommandRunner
    {
        public List<string> Calls { get; } = [];

        public Task<int> RunAsync(string executable, IReadOnlyList<string> arguments, IProgress<string>? progress, CancellationToken ct, Encoding? outputEncoding = null)
        {
            Calls.Add(string.Join(' ', arguments));
            foreach (var line in output)
            {
                progress?.Report(line);
            }

            return Task.FromResult(exitCode);
        }
    }
}
