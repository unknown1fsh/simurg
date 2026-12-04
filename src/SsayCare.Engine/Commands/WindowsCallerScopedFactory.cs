using Microsoft.Extensions.Logging;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;
using SsayCare.Engine.Ipc;
using SsayCare.Platform;
using SsayCare.Platform.FileSystem;
using SsayCare.Platform.Registry;
using SsayCare.Safety.Paths;
using SsayCare.Safety.Quarantine;
using SsayCare.Safety.RegistryBackup;
using SsayCare.Safety.Rollback;

namespace SsayCare.Engine.Commands;

internal sealed class WindowsCallerScopedFactory(
    IChangeJournal journal,
    IOsInfoProvider os,
    IClock clock,
    QuarantineStore quarantine,
    ILoggerFactory loggers) : ICallerScopedFactory
{
    public AnalysisContext CreateAnalysisContext(CallerContext caller) =>
        new(new WindowsFileSystem(), new WindowsRegistry(caller.Identity.Sid), os.GetOsInfo(), clock, caller.Identity);

    public RollbackService CreateRollbackService(CallerContext caller)
    {
        var locations = new ProtectedLocationsProvider(
                c => new WindowsRegistry(c.Sid),
                _ => ProtectedLocationsProvider.ResolveKnownFolders(caller.Token.AccessToken))
            .GetFor(caller.Identity);

        var reverter = new ChangeReverter(
            new WindowsRegistry(caller.Identity.Sid),
            new RegistryWritePolicy(),
            new RegistryBackupStore(KnownPaths.ChangesetsRoot),
            quarantine,
            new PathPolicy(locations),
            new NotYetSupportedServiceManager(),
            new NotYetSupportedTaskManager());
        return new RollbackService(journal, reverter, loggers.CreateLogger<RollbackService>());
    }

    // Servis/görev değiştiren eylemler Faz 2'de geldiğinde gerçek implementasyonlar burada bağlanır.
    private sealed class NotYetSupportedServiceManager : IServiceManager
    {
        public ServiceStartType? GetStartType(string serviceName) => throw new NotSupportedException("Service management arrives in phase 2.");

        public void SetStartType(string serviceName, ServiceStartType startType) => throw new NotSupportedException("Service management arrives in phase 2.");
    }

    private sealed class NotYetSupportedTaskManager : IScheduledTaskManager
    {
        public bool? IsEnabled(string taskPath) => throw new NotSupportedException("Task management arrives in phase 2.");

        public void SetEnabled(string taskPath, bool enabled) => throw new NotSupportedException("Task management arrives in phase 2.");
    }
}
