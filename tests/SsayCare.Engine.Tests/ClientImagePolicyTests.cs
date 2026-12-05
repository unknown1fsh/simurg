using SsayCare.Engine.Ipc;
using SsayCare.Platform.Security;

namespace SsayCare.Engine.Tests;

public sealed class ClientImagePolicyTests
{
    private const string Dir = @"C:\Program Files\Simurg";

    [Theory]
    [InlineData(@"C:\Program Files\Simurg\scc.exe")]
    [InlineData(@"C:\Program Files\Simurg\Simurg.exe")]
    [InlineData(@"c:\program files\simurg\SIMURG.TRAY.EXE")]
    public void Installed_clients_next_to_the_engine_are_accepted(string image) =>
        new ClientImagePolicy(Dir, null).Reject(image, new Signatures()).Should().BeNull();

    [Theory]
    [InlineData(@"C:\Users\u\Downloads\scc.exe")]
    [InlineData(@"C:\Program Files\Simurg\Simurg.Engine.exe")]
    [InlineData(@"C:\Program Files\Simurg\sub\scc.exe")]
    [InlineData(@"C:\Program Files\Simurg\..\Simurg2\scc.exe")]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData(null)]
    public void Other_images_are_rejected(string? image) =>
        new ClientImagePolicy(Dir, null).Reject(image, new Signatures()).Should().NotBeNull();

    [Fact]
    public void A_signed_engine_requires_the_same_signer()
    {
        var signatures = new Signatures
        {
            [@"C:\Program Files\Simurg\scc.exe"] = new(SignatureStatus.Valid, "AA"),
            [@"C:\Program Files\Simurg\Simurg.exe"] = new(SignatureStatus.Valid, "BB"),
            [@"C:\Program Files\Simurg\Simurg.Tray.exe"] = new(SignatureStatus.NotSigned, null),
        };
        var policy = new ClientImagePolicy(Dir, "aa");

        policy.Reject(@"C:\Program Files\Simurg\scc.exe", signatures).Should().BeNull();
        policy.Reject(@"C:\Program Files\Simurg\Simurg.exe", signatures).Should().NotBeNull();
        policy.Reject(@"C:\Program Files\Simurg\Simurg.Tray.exe", signatures).Should().NotBeNull();
    }

    [Fact]
    public void The_policy_follows_the_engines_own_location_and_signature()
    {
        var engine = @"C:\Program Files\Simurg\Simurg.Engine.exe";

        ClientImagePolicy.ForInstalledEngine(engine, new Signatures { [engine] = new(SignatureStatus.Valid, "AA") })
            .Should().Be(new ClientImagePolicy(Dir, "AA"));
        ClientImagePolicy.ForInstalledEngine(engine, new Signatures())
            .Should().Be(new ClientImagePolicy(Dir, null), "an unsigned engine can only check the directory");
    }

    [Fact]
    public void The_development_policy_checks_nothing() =>
        ClientImagePolicy.Unrestricted.Reject(null, new Signatures()).Should().BeNull();

    private sealed class Signatures : Dictionary<string, SignatureInfo>, IAuthenticodeVerifier
    {
        public Signatures()
            : base(StringComparer.OrdinalIgnoreCase)
        {
        }

        public SignatureInfo Verify(string filePath) =>
            TryGetValue(filePath, out var info) ? info : new SignatureInfo(SignatureStatus.NotSigned, null);
    }
}
