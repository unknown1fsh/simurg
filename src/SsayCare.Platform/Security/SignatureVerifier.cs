using SsayCare.Core.Ports;

namespace SsayCare.Platform.Security;

/// <summary>Core'un imza portunu Authenticode doğrulayıcısına bağlar.</summary>
public sealed class SignatureVerifier(IAuthenticodeVerifier authenticode) : ISignatureVerifier
{
    public SignatureState Verify(string filePath) => authenticode.Verify(filePath).Status switch
    {
        SignatureStatus.Valid => SignatureState.Valid,
        SignatureStatus.NotSigned => SignatureState.NotSigned,
        SignatureStatus.FileNotFound => SignatureState.FileNotFound,
        _ => SignatureState.Invalid,
    };
}
