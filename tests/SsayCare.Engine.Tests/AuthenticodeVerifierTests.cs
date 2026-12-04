using SsayCare.Platform.Security;

namespace SsayCare.Engine.Tests;

public sealed class AuthenticodeVerifierTests
{
    private readonly AuthenticodeVerifier _verifier = new();

    [Fact]
    public void Microsoft_signed_binary_is_valid_with_thumbprint()
    {
        var dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        Assert.SkipUnless(File.Exists(dotnet), "dotnet.exe not installed in Program Files");

        var info = _verifier.Verify(dotnet);

        info.Status.Should().Be(SignatureStatus.Valid);
        info.SignerThumbprint.Should().HaveLength(64);
    }

    [Fact]
    public void Unsigned_test_assembly_is_not_signed() =>
        _verifier.Verify(typeof(AuthenticodeVerifierTests).Assembly.Location).Status.Should().Be(SignatureStatus.NotSigned);

    [Fact]
    public void Missing_file_is_reported() =>
        _verifier.Verify(@"C:\definitely\missing.exe").Status.Should().Be(SignatureStatus.FileNotFound);
}
