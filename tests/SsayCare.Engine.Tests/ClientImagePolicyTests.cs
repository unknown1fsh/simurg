using SsayCare.Engine.Ipc;
using SsayCare.Platform.Security;

namespace SsayCare.Engine.Tests;

public sealed class ClientImagePolicyTests
{
    private const string Dir = @"C:\Program Files\SSAY Care";

    [Theory]
    [InlineData(@"C:\Program Files\SSAY Care\scc.exe")]
    [InlineData(@"C:\Program Files\SSAY Care\SsayCare.exe")]
    [InlineData(@"c:\program files\ssay care\SSAYCARE.TRAY.EXE")]
    public void Installed_clients_next_to_the_engine_are_accepted(string image) =>
        new ClientImagePolicy(Dir, null).Reject(image, new Signatures()).Should().BeNull();

    [Theory]
    [InlineData(@"C:\Users\u\Downloads\scc.exe")]
    [InlineData(@"C:\Program Files\SSAY Care\SsayCare.Engine.exe")]
    [InlineData(@"C:\Program Files\SSAY Care\sub\scc.exe")]
    [InlineData(@"C:\Program Files\SSAY Care\..\SSAY Care2\scc.exe")]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData(null)]
    public void Other_images_are_rejected(string? image) =>
        new ClientImagePolicy(Dir, null).Reject(image, new Signatures()).Should().NotBeNull();

    [Fact]
    public void A_signed_engine_requires_the_same_signer()
    {
        var signatures = new Signatures
        {
            [@"C:\Program Files\SSAY Care\scc.exe"] = new(SignatureStatus.Valid, "AA"),
            [@"C:\Program Files\SSAY Care\SsayCare.exe"] = new(SignatureStatus.Valid, "BB"),
            [@"C:\Program Files\SSAY Care\SsayCare.Tray.exe"] = new(SignatureStatus.NotSigned, null),
        };
        var policy = new ClientImagePolicy(Dir, "aa");

        policy.Reject(@"C:\Program Files\SSAY Care\scc.exe", signatures).Should().BeNull();
        policy.Reject(@"C:\Program Files\SSAY Care\SsayCare.exe", signatures).Should().NotBeNull();
        policy.Reject(@"C:\Program Files\SSAY Care\SsayCare.Tray.exe", signatures).Should().NotBeNull();
    }

    [Fact]
    public void The_policy_follows_the_engines_own_location_and_signature()
    {
        var engine = @"C:\Program Files\SSAY Care\SsayCare.Engine.exe";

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
