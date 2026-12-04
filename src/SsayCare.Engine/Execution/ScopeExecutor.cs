using System.Security.Principal;
using SsayCare.Core.Actions;
using SsayCare.Engine.Ipc;

namespace SsayCare.Engine.Execution;

/// <summary>
/// CurrentUser kapsamındaki işler çağıranın kimliğiyle yürütülür: kullanıcı, kendi yetkisinin ötesinde hiçbir
/// şeyi sildiremez ya da değiştiremez (ADR-0007, ADR-0011). Taklit, await'ler boyunca AsyncLocal ile akar.
/// </summary>
internal static class ScopeExecutor
{
    public static Task<T> RunAsync<T>(ActionScope scope, CallerContext caller, Func<Task<T>> work) =>
        scope == ActionScope.CurrentUser
            ? WindowsIdentity.RunImpersonatedAsync(caller.Token.AccessToken, work)
            : work();
}
