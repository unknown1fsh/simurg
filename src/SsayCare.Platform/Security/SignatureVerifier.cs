using SsayCare.Core.Ports;

namespace SsayCare.Platform.Security;

/// <summary>
/// Core'un imza portunu Authenticode doğrulayıcısına bağlar. Gömülü imzası olmayan dosya sistem kataloğunda aranır:
/// Windows bileşenlerinin çoğu katalogla imzalıdır ve "imzasız" sayılmamalıdır.
/// </summary>
public sealed class SignatureVerifier(IAuthenticodeVerifier authenticode, Func<string, bool>? isCatalogSigned = null) : ISignatureVerifier
{
    private readonly Func<string, bool> _isCatalogSigned = isCatalogSigned ?? CatalogSignatureVerifier.IsCatalogSigned;

    public SignatureState Verify(string filePath) => authenticode.Verify(filePath).Status switch
    {
        SignatureStatus.Valid => SignatureState.Valid,
        SignatureStatus.NotSigned => _isCatalogSigned(filePath) ? SignatureState.Valid : SignatureState.NotSigned,
        SignatureStatus.FileNotFound => SignatureState.FileNotFound,
        _ => SignatureState.Invalid,
    };
}
