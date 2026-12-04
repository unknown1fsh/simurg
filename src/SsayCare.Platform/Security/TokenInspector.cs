using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using SsayCare.Core.Actions;
using Windows.Win32;
using Windows.Win32.Security;

namespace SsayCare.Platform.Security;

/// <summary>Bir erişim token'ından çağıran kimliğini çıkarır (ADR-0011).</summary>
public static class TokenInspector
{
    private const uint SeGroupEnabled = 0x00000004;
    private const uint SeGroupUseForDenyOnly = 0x00000010;

    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    public static CallerIdentity Describe(SafeAccessTokenHandle token)
    {
        ArgumentNullException.ThrowIfNull(token);
        using var identity = new WindowsIdentity(token.DangerousGetHandle());
        var sid = identity.User?.Value ?? throw new InvalidOperationException("Token has no user SID.");
        return new CallerIdentity(sid, identity.Name, IsAdministratorsMember(token));
    }

    /// <summary>
    /// Token'ın Administrators grubunu içerip içermediği. UAC filtreli (yükseltilmemiş) token'da grup
    /// "deny-only" olarak bulunur; ADR-0011 gereği bu da yönetici hesabı sayılır.
    /// </summary>
    public static unsafe bool IsAdministratorsMember(SafeAccessTokenHandle token)
    {
        ArgumentNullException.ThrowIfNull(token);
        PInvoke.GetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenGroups, null, 0, out var needed);
        if (needed == 0)
        {
            throw new InvalidOperationException($"GetTokenInformation size query failed: {Marshal.GetLastPInvokeError()}.");
        }

        var buffer = new byte[needed];
        fixed (byte* p = buffer)
        {
            if (!PInvoke.GetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenGroups, p, needed, out _))
            {
                throw new InvalidOperationException($"GetTokenInformation failed: {Marshal.GetLastPInvokeError()}.");
            }

            var groups = (TOKEN_GROUPS*)p;
            foreach (ref readonly var group in groups->Groups.AsSpan((int)groups->GroupCount))
            {
                if ((group.Attributes & (SeGroupEnabled | SeGroupUseForDenyOnly)) == 0)
                {
                    continue;
                }

                if (new SecurityIdentifier((nint)group.Sid.Value) == Administrators)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
