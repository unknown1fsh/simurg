using System.Security.Cryptography.X509Certificates;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security.WinTrust;

namespace SsayCare.Platform.Security;

public enum SignatureStatus
{
    Valid,
    NotSigned,
    Invalid,
    FileNotFound,
}

public sealed record SignatureInfo(SignatureStatus Status, string? SignerThumbprint);

public interface IAuthenticodeVerifier
{
    SignatureInfo Verify(string filePath);
}

/// <summary>
/// Gömülü Authenticode imza doğrulaması. Sıfır telemetri ilkesi gereği iptal (revocation) kontrolü
/// ağa çıkmaz: yalnızca yerel önbellek kullanılır.
/// </summary>
public sealed class AuthenticodeVerifier : IAuthenticodeVerifier
{
    private const int TrustENoSignature = unchecked((int)0x800B0100);

    public unsafe SignatureInfo Verify(string filePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);
        if (!File.Exists(filePath))
        {
            return new SignatureInfo(SignatureStatus.FileNotFound, null);
        }

        int status;
        fixed (char* path = filePath)
        {
            var file = new WINTRUST_FILE_INFO
            {
                cbStruct = (uint)sizeof(WINTRUST_FILE_INFO),
                pcwszFilePath = path,
            };
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)sizeof(WINTRUST_DATA),
                dwUIChoice = WINTRUST_DATA_UICHOICE.WTD_UI_NONE,
                fdwRevocationChecks = WINTRUST_DATA_REVOCATION_CHECKS.WTD_REVOKE_NONE,
                dwUnionChoice = WINTRUST_DATA_UNION_CHOICE.WTD_CHOICE_FILE,
                dwStateAction = WINTRUST_DATA_STATE_ACTION.WTD_STATEACTION_VERIFY,
                dwProvFlags = WINTRUST_DATA_PROVIDER_FLAGS.WTD_CACHE_ONLY_URL_RETRIEVAL | WINTRUST_DATA_PROVIDER_FLAGS.WTD_REVOCATION_CHECK_NONE,
            };
            data.Anonymous.pFile = &file;

            var action = PInvoke.WINTRUST_ACTION_GENERIC_VERIFY_V2;
            status = PInvoke.WinVerifyTrust(HWND.Null, ref action, &data);

            data.dwStateAction = WINTRUST_DATA_STATE_ACTION.WTD_STATEACTION_CLOSE;
            PInvoke.WinVerifyTrust(HWND.Null, ref action, &data);
        }

        if (status == TrustENoSignature)
        {
            return new SignatureInfo(SignatureStatus.NotSigned, null);
        }

        if (status != 0)
        {
            return new SignatureInfo(SignatureStatus.Invalid, null);
        }

        return new SignatureInfo(SignatureStatus.Valid, ReadSignerThumbprint(filePath));
    }

    private static string? ReadSignerThumbprint(string filePath)
    {
        try
        {
#pragma warning disable SYSLIB0057 // İmzalı dosyadan imzalayan sertifikayı okumanın tek BCL yolu.
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(filePath));
#pragma warning restore SYSLIB0057
            return cert.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }
}
