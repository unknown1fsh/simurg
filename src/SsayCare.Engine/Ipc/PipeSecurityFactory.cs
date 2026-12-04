using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

namespace SsayCare.Engine.Ipc;

internal static class PipeSecurityFactory
{
    /// <summary>
    /// SYSTEM ve Administrators tam yetki; yerel oturum açmış (INTERACTIVE) kullanıcılar okuma/yazma.
    /// NETWORK açıkça reddedilir: adlandırılmış pipe'lar aksi hâlde SMB üzerinden erişilebilir olabilir.
    /// </summary>
    public static PipeSecurity CreateEngineSecurity()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        return security;
    }

    /// <summary>Testler ve konsol geliştirme modu: yalnızca geçerli kullanıcı.</summary>
    public static PipeSecurity CreateCurrentUserSecurity()
    {
        var security = new PipeSecurity();
        using var me = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new PipeAccessRule(me.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        return security;
    }
}
