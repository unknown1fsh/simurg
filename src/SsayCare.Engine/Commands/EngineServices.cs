using SsayCare.Core.Actions;
using SsayCare.Engine.Ipc;
using SsayCare.Safety.Rollback;

namespace SsayCare.Engine.Commands;

/// <summary>Çağırana özgü bağlam üretir (registry HKU\{SID}, kullanıcının korunan klasörleri).</summary>
internal interface ICallerScopedFactory
{
    AnalysisContext CreateAnalysisContext(CallerContext caller);

    RollbackService CreateRollbackService(CallerContext caller);
}
