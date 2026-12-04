using SsayCare.Core.Actions;
using SsayCare.Engine.Ipc;
using SsayCare.Safety.Rollback;

namespace SsayCare.Engine.Commands;

/// <summary>Çağırana özgü bağlam üretir (registry HKU\{SID}, kullanıcının klasörleri ve korunan konumları).</summary>
internal interface ICallerScopedFactory
{
    AnalysisContext CreateAnalysisContext(CallerContext caller);

    ActionEnvironment CreateEnvironment(CallerContext caller, ActionScope scope);

    RollbackService CreateRollbackService(CallerContext caller);
}
