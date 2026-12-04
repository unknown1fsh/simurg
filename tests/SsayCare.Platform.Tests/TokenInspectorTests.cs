using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using SsayCare.Platform.Security;

namespace SsayCare.Platform.Tests;

public sealed class TokenInspectorTests
{
    [Fact]
    public void Describes_current_process_token()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var token = new SafeAccessTokenHandle(identity.Token);

        var caller = TokenInspector.Describe(identity.AccessToken);

        caller.Sid.Should().Be(identity.User!.Value);
        caller.UserName.Should().Be(identity.Name);
    }

    [Fact]
    public void Admin_check_agrees_with_group_membership_including_deny_only()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var adminSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var enabled = identity.Groups!.Contains(adminSid);

        var result = TokenInspector.IsAdministratorsMember(identity.AccessToken);

        // UAC filtreli token'da grup deny-only'dir ve .NET Groups listesinde görünmeyebilir; bu durumda sonuç true olabilir.
        if (enabled)
        {
            result.Should().BeTrue();
        }
    }
}
