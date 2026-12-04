using System.Security.Principal;
using SsayCare.Core.Actions;
using SsayCare.Engine.Ipc;

namespace SsayCare.Engine.Execution;

/// <summary>
/// Analiz, CurrentUser kapsamında çağıranın kimliğiyle yürütülür (yalnızca kullanıcının görebildiği okunur).
/// Apply/Rollback SYSTEM olarak çalışır, çünkü journal ve karantina deposu kullanıcıya kapalıdır; kullanıcı
/// kapsamındaki doğrudan silmeler <see cref="ImpersonatingFileOps"/> ile yine çağıran adına yapılır (ADR-0016).
/// </summary>
internal static class ScopeExecutor
{
    public static Task<T> RunAnalysisAsync<T>(ActionScope scope, CallerContext caller, Func<Task<T>> work) =>
        scope == ActionScope.CurrentUser
            ? WindowsIdentity.RunImpersonatedAsync(caller.Token.AccessToken, work)
            : work();
}
