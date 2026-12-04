using SsayCare.Core.Safety;
using SsayCare.Safety.Paths;

namespace SsayCare.Safety.Tests;

public sealed class PathPolicyTests
{
    private const string Temp = @"C:\Users\alice\AppData\Local\Temp";

    private static readonly ProtectedLocations Locations = new(
        DeniedSubtrees:
        [
            @"C:\Windows\System32",
            @"C:\Program Files",
            @"C:\Users\alice\Documents",
            @"C:\Users\alice\OneDrive",
            @"C:\Users\alice\AppData\Local\Temp\Protected",
            @"C:\ProgramData\SsayCare",
        ],
        DeniedExact: [@"C:\Users", @"C:\Users\alice"],
        RestrictedRoot: @"C:\Windows",
        RestrictedRootExceptions: [@"C:\Windows\Temp", @"C:\Windows\SoftwareDistribution\Download"],
        VolumeRootProtectedNames: ["System Volume Information", "$Recycle.Bin", "pagefile.sys"]);

    private readonly PathPolicy _policy = new(Locations);

    private PathDecision Eval(string path, string root = Temp) => _policy.Evaluate(path, [root]);

    [Fact]
    public void File_under_allowed_root_is_allowed_and_canonicalized()
    {
        var decision = Eval(@"c:\users\alice\appdata\local\temp\sub\a.tmp");

        decision.Allowed.Should().BeTrue();
        decision.CanonicalPath.Should().Be(@"C:\users\alice\appdata\local\temp\sub\a.tmp");
    }

    [Fact]
    public void Allowed_root_itself_is_not_a_target() =>
        Eval(Temp).Reason.Should().Be(PathDenialReason.OutsideAllowedRoots);

    [Theory]
    [InlineData(@"C:\Users\alice\AppData\Local\Temp\..\..\..\Documents\secret.docx")]
    [InlineData(@"C:\Users\alice\AppData\Local\TempEvil\a.tmp")]
    [InlineData(@"D:\Users\alice\AppData\Local\Temp\a.tmp")]
    public void TraversalOutsideRoot_IsDenied(string path) =>
        Eval(path).Reason.Should().Be(PathDenialReason.OutsideAllowedRoots);

    [Fact]
    public void AlternateDataStream_IsDenied() =>
        Eval(Temp + @"\a.tmp:hidden").Reason.Should().Be(PathDenialReason.AlternateDataStream);

    [Theory]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"\\?\GLOBALROOT\Device\HarddiskVolume1\x")]
    [InlineData(@"\??\C:\x")]
    [InlineData(@"C:\Users\alice\AppData\Local\Temp\NUL.txt")]
    [InlineData(@"C:\Users\alice\AppData\Local\Temp\com1")]
    public void Device_paths_are_denied(string path) =>
        Eval(path).Reason.Should().Be(PathDenialReason.DevicePath);

    [Theory]
    [InlineData(@"\\server\share\a.tmp")]
    [InlineData(@"\\?\UNC\server\share\a.tmp")]
    public void Network_paths_are_denied(string path) =>
        Eval(path).Reason.Should().Be(PathDenialReason.NetworkPath);

    [Theory]
    [InlineData("a.tmp")]
    [InlineData(@"C:a.tmp")]
    [InlineData(@"\Users\alice\a.tmp")]
    [InlineData("")]
    [InlineData(@"C:\Users\alice\AppData\Local\Temp\*.tmp")]
    [InlineData(@"C:\Users\alice\AppData\Local\Temp\ABCDEF~1\a.tmp")]
    [InlineData(@"\\?\C:\Users\alice\AppData\Local\Temp\evil.\a.tmp")]
    [InlineData(@"\\?\C:\Users\alice\AppData\Local\Temp\..\x")]
    [InlineData(@"\\?\C:\Users\alice\AppData\Local\Temp\a\\b")]
    public void Invalid_or_ambiguous_paths_are_denied(string path) =>
        Eval(path).Reason.Should().Be(PathDenialReason.InvalidPath);

    [Fact]
    public void Double_separator_is_normalized_like_win32() =>
        Eval(@"C:\Users\alice\AppData\Local\Temp\a\\b").CanonicalPath.Should().Be(@"C:\Users\alice\AppData\Local\Temp\a\b");

    [Fact]
    public void Extended_length_prefix_is_accepted() =>
        Eval(@"\\?\C:\Users\alice\AppData\Local\Temp\a.tmp").Allowed.Should().BeTrue();

    [Fact]
    public void Denied_subtree_inside_allowed_root_still_wins()
    {
        var decision = Eval(Temp + @"\Protected\a.tmp");

        decision.Reason.Should().Be(PathDenialReason.DenyListed);
    }

    [Fact]
    public void Restricted_root_allows_only_declared_exceptions()
    {
        _policy.Evaluate(@"C:\Windows\Temp\x.log", [@"C:\Windows\Temp"]).Allowed.Should().BeTrue();
        _policy.Evaluate(@"C:\Windows\Temp\..\System32\x.dll", [@"C:\Windows\Temp"]).Reason.Should().Be(PathDenialReason.OutsideAllowedRoots);
    }

    [Fact]
    public void DenyList_EveryEntryDenied_as_allowed_root()
    {
        var entries = Locations.DeniedSubtrees
            .Concat(Locations.DeniedExact)
            .Append(@"C:\Windows")
            .Append(@"C:\Windows\Logs")
            .Concat(Locations.VolumeRootProtectedNames.Select(n => @"E:\" + n))
            .Append(@"C:\");

        foreach (var entry in entries)
        {
            var act = () => _policy.Evaluate(entry + @"\x", [entry]);
            act.Should().Throw<ArgumentException>(because: entry);
        }
    }

    [Fact]
    public void DenyList_EveryEntryDenied_as_target()
    {
        // İzinli kök deny-list girdisini kapsasa bile (yalnızca kısıtlı kök istisnası olabilir) girdi reddedilir.
        foreach (var subtree in Locations.DeniedSubtrees.Where(s => s.StartsWith(Temp, StringComparison.OrdinalIgnoreCase)))
        {
            Eval(subtree + @"\x").Reason.Should().Be(PathDenialReason.DenyListed);
            Eval(subtree).Reason.Should().Be(PathDenialReason.DenyListed);
        }
    }
}
