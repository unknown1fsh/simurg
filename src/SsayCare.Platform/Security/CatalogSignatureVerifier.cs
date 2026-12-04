using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security.WinTrust;

namespace SsayCare.Platform.Security;

/// <summary>
/// Katalog imzası: Windows'un kendi dosyalarının çoğu (ör. <c>SecurityHealthSystray.exe</c>) gömülü imza taşımaz,
/// karma değerleri imzalı sistem kataloğundadır. Gömülü imzası olmayan dosya için katalog aranır ve katalog üyesi olarak
/// <c>WinVerifyTrust</c> ile doğrulanır. Ağa çıkmaz (iptal denetimi yok). Pipe istemci doğrulaması bunu kullanmaz:
/// orada yayıncı sertifikası sabitlenir.
/// </summary>
public static partial class CatalogSignatureVerifier
{
    private const int MaxPath = 260;

    /// <returns>true: dosya geçerli bir sistem kataloğunun üyesi.</returns>
    public static unsafe bool IsCatalogSigned(string filePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);
        if (!CryptCATAdminAcquireContext2(out var admin, IntPtr.Zero, "SHA256", IntPtr.Zero, 0))
        {
            return false;
        }

        try
        {
            using var file = File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            uint size = 0;
            CryptCATAdminCalcHashFromFileHandle2(admin, file, ref size, null, 0);
            if (size is 0 or > 128)
            {
                return false;
            }

            var hash = new byte[size];
            fixed (byte* pHash = hash)
            {
                if (!CryptCATAdminCalcHashFromFileHandle2(admin, file, ref size, pHash, 0))
                {
                    return false;
                }

                var catalog = CryptCATAdminEnumCatalogFromHash(admin, pHash, size, 0, IntPtr.Zero);
                if (catalog == IntPtr.Zero)
                {
                    return false;
                }

                try
                {
                    var info = new CatalogInfo { Size = (uint)sizeof(CatalogInfo) };
                    if (!CryptCATCatalogInfoFromContext(catalog, ref info, 0))
                    {
                        return false;
                    }

                    var catalogPath = new string(info.File, 0, MaxPath).TrimEnd('\0');
                    return VerifyMember(admin, catalogPath, filePath, Convert.ToHexString(hash), pHash, size);
                }
                finally
                {
                    CryptCATAdminReleaseCatalogContext(admin, catalog, 0);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            CryptCATAdminReleaseContext(admin, 0);
        }
    }

    private static unsafe bool VerifyMember(IntPtr admin, string catalogPath, string filePath, string memberTag, byte* hash, uint hashSize)
    {
        fixed (char* pCatalog = catalogPath)
        fixed (char* pFile = filePath)
        fixed (char* pTag = memberTag)
        {
            var member = new WINTRUST_CATALOG_INFO
            {
                cbStruct = (uint)sizeof(WINTRUST_CATALOG_INFO),
                pcwszCatalogFilePath = pCatalog,
                pcwszMemberTag = pTag,
                pcwszMemberFilePath = pFile,
                pbCalculatedFileHash = hash,
                cbCalculatedFileHash = hashSize,
                hCatAdmin = admin,
            };
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)sizeof(WINTRUST_DATA),
                dwUIChoice = WINTRUST_DATA_UICHOICE.WTD_UI_NONE,
                fdwRevocationChecks = WINTRUST_DATA_REVOCATION_CHECKS.WTD_REVOKE_NONE,
                dwUnionChoice = WINTRUST_DATA_UNION_CHOICE.WTD_CHOICE_CATALOG,
                dwStateAction = WINTRUST_DATA_STATE_ACTION.WTD_STATEACTION_VERIFY,
                dwProvFlags = WINTRUST_DATA_PROVIDER_FLAGS.WTD_CACHE_ONLY_URL_RETRIEVAL | WINTRUST_DATA_PROVIDER_FLAGS.WTD_REVOCATION_CHECK_NONE,
            };
            data.Anonymous.pCatalog = &member;

            var action = PInvoke.WINTRUST_ACTION_GENERIC_VERIFY_V2;
            var status = PInvoke.WinVerifyTrust(HWND.Null, ref action, &data);
            data.dwStateAction = WINTRUST_DATA_STATE_ACTION.WTD_STATEACTION_CLOSE;
            PInvoke.WinVerifyTrust(HWND.Null, ref action, &data);
            return status == 0;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct CatalogInfo
    {
        public uint Size;
        public fixed char File[MaxPath];
    }

    [LibraryImport("wintrust.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptCATAdminAcquireContext2(out IntPtr admin, IntPtr subsystem, string hashAlgorithm, IntPtr strongHashPolicy, uint flags);

    [LibraryImport("wintrust.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CryptCATAdminCalcHashFromFileHandle2(IntPtr admin, SafeFileHandle file, ref uint hashSize, byte* hash, uint flags);

    [LibraryImport("wintrust.dll", SetLastError = true)]
    private static unsafe partial IntPtr CryptCATAdminEnumCatalogFromHash(IntPtr admin, byte* hash, uint hashSize, uint flags, IntPtr previous);

    [LibraryImport("wintrust.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptCATCatalogInfoFromContext(IntPtr catalog, ref CatalogInfo info, uint flags);

    [LibraryImport("wintrust.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptCATAdminReleaseCatalogContext(IntPtr admin, IntPtr catalog, uint flags);

    [LibraryImport("wintrust.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptCATAdminReleaseContext(IntPtr admin, uint flags);
}
