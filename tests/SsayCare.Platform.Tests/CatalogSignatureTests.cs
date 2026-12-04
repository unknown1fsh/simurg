using SsayCare.Core.Ports;
using SsayCare.Platform.Security;

namespace SsayCare.Platform.Tests;

/// <summary>Salt okuma: Windows'un kendi dosyalarının imzasını okur, hiçbir şey değiştirmez.</summary>
public sealed class CatalogSignatureTests
{
    [Fact]
    public void A_catalog_signed_windows_file_is_valid_and_an_unsigned_file_is_not()
    {
        // notepad.exe 24H2'de gömülü imzalıdır; katalog imzası için Defender tepsi simgesi kullanılır.
        var catalogSigned = Path.Combine(Environment.SystemDirectory, "SecurityHealthSystray.exe");
        Assert.SkipUnless(File.Exists(catalogSigned), "SecurityHealthSystray.exe not present");
        var unsigned = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(unsigned, [0x4D, 0x5A, 0, 0]);
            var verifier = new SignatureVerifier(new AuthenticodeVerifier());

            verifier.Verify(catalogSigned).Should().Be(SignatureState.Valid);
            verifier.Verify(unsigned).Should().NotBe(SignatureState.Valid);
            CatalogSignatureVerifier.IsCatalogSigned(unsigned).Should().BeFalse();
        }
        finally
        {
            File.Delete(unsigned);
        }
    }

    [Fact]
    public void The_catalog_is_only_consulted_when_there_is_no_embedded_signature()
    {
        var asked = new List<string>();
        var verifier = new SignatureVerifier(new FixedAuthenticode(SignatureStatus.Invalid), p => { asked.Add(p); return true; });

        verifier.Verify(@"C:\x.exe").Should().Be(SignatureState.Invalid, "a broken embedded signature must not be rescued by a catalog");
        asked.Should().BeEmpty();
    }

    private sealed class FixedAuthenticode(SignatureStatus status) : IAuthenticodeVerifier
    {
        public SignatureInfo Verify(string filePath) => new(status, null);
    }
}
