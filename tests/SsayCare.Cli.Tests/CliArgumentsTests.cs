namespace SsayCare.Cli.Tests;

public sealed class CliArgumentsTests
{
    [Theory]
    [InlineData("quick-clean")]
    [InlineData("quick-clean --scheduled")]
    [InlineData("quick-clean --scheduled --shutdown")]
    [InlineData("health")]
    [InlineData("health --json")]
    [InlineData("health --format html --output h.html")]
    [InlineData("clean --profile safe --dry-run")]
    [InlineData("clean cleaning.apps --yes")]
    [InlineData("report security.status --format html --output r.html")]
    [InlineData("report security.status --json")]
    public void Valid_command_lines_parse(string line) => Parse(line).Should().NotBeNull();

    [Theory]
    [InlineData("")]
    [InlineData("format-c")]
    [InlineData("clean")]
    [InlineData("clean cleaning.apps --profile safe")]
    [InlineData("scan --profile safe")]
    [InlineData("clean cleaning.apps --scheduled")]
    [InlineData("quick-clean extra")]
    [InlineData("quick-clean --shutdown")]
    [InlineData("clean cleaning.apps --yes --shutdown")]
    [InlineData("report security.status --format pdf")]
    [InlineData("report security.status --json --format html")]
    [InlineData("list --format json")]
    [InlineData("clean cleaning.apps --output x")]
    [InlineData("report")]
    [InlineData("health --unknown")]
    public void Ambiguous_or_unknown_command_lines_show_usage(string line) => Parse(line).Should().BeNull();

    [Fact]
    public void Json_flag_and_format_json_are_the_same()
    {
        var a = Parse("report security.status --json")!;
        var b = Parse("report security.status --format json")!;

        a.Format.Should().Be("json");
        b.Format.Should().Be("json");
        a.Json.Should().BeTrue();
        b.Json.Should().BeTrue();
    }

    [Fact]
    public void Options_are_captured()
    {
        var args = Parse("clean --profile gamer --dry-run --yes")!;

        args.Profile.Should().Be("gamer");
        args.DryRun.Should().BeTrue();
        args.Yes.Should().BeTrue();
        Parse("quick-clean --scheduled")!.Scheduled.Should().BeTrue();
        Parse("health --output out.txt")!.Output.Should().Be("out.txt");
    }

    [Fact]
    public void Exit_codes_match_the_documented_values()
    {
        ExitCodes.Success.Should().Be(0);
        ExitCodes.Usage.Should().Be(1);
        ExitCodes.EngineUnavailable.Should().Be(2);
        ExitCodes.CommandFailed.Should().Be(3);
        ExitCodes.CompletedWithErrors.Should().Be(4);
    }

    private static CliArguments? Parse(string line) =>
        CliArguments.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries));
}
