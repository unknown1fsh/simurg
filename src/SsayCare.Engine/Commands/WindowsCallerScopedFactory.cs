using Microsoft.Extensions.Logging;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;
using SsayCare.Core.Reports;
using SsayCare.Core.Safety;
using SsayCare.Engine.Execution;
using SsayCare.Engine.Ipc;
using SsayCare.Platform.FileSystem;
using SsayCare.Platform.Registry;
using SsayCare.Safety.Paths;
using SsayCare.Safety.RegistryBackup;
using SsayCare.Safety.Rollback;

namespace SsayCare.Engine.Commands;

/// <summary>Engine verisinin kökleri (servis: %ProgramData%\SsayCare; geliştirme konsolu: uygulama dizini).</summary>
internal sealed record EngineDataPaths(string DataRoot)
{
    public string Journal => Path.Combine(DataRoot, "journal.db");

    public string Metrics => Path.Combine(DataRoot, "metrics.db");

    public string Changesets => Path.Combine(DataRoot, "Changesets");

    public string Quarantine => Path.Combine(DataRoot, "Quarantine");
}

internal sealed class WindowsCallerScopedFactory(
    IChangeJournal journal,
    IOsInfoProvider os,
    IClock clock,
    ISecureFileOps fileOps,
    IQuarantine quarantine,
    IProcessQuery processes,
    IServiceManager services,
    ISignatureVerifier signatures,
    IStorageInfo storage,
    ISystemTools tools,
    IRepairTools repair,
    IWindowsUpdateAgent updates,
    IUpdateStatusProbe updateStatus,
    ISecurityProbe security,
    IHardwareInventoryProbe hardware,
    EngineDataPaths paths,
    ILoggerFactory loggers) : ICallerScopedFactory
{
    public AnalysisContext CreateAnalysisContext(CallerContext caller) =>
        new(new WindowsFileSystem(), new WindowsRegistry(caller.Identity.Sid), os.GetOsInfo(), clock, caller.Identity);

    public ActionEnvironment CreateEnvironment(CallerContext caller, ActionScope scope) =>
        new(
            caller.Identity,
            UserFolderResolver.Resolve(caller.Token.AccessToken),
            UserFolderResolver.ResolveSystem(),
            new WindowsFileSystem(),
            PolicyFor(caller),
            scope == ActionScope.CurrentUser ? new ImpersonatingFileOps(fileOps, caller.Token) : fileOps,
            quarantine,
            processes,
            clock,
            Controls(new WindowsRegistry(caller.Identity.Sid)));

    private SystemControls Controls(WindowsRegistry registry) =>
        new(registry, new RegistryWritePolicy(), services, signatures, storage, tools, repair, updates, new RegistryKeyBackup(registry, new RegistryBackupStore(paths.Changesets)));

    public ReportEnvironment CreateReportEnvironment(CallerContext caller) =>
        new(
            CreateAnalysisContext(caller),
            UserFolderResolver.Resolve(caller.Token.AccessToken),
            UserFolderResolver.ResolveSystem(),
            new SystemProbes(signatures, security, updateStatus, hardware));

    public RollbackService CreateRollbackService(CallerContext caller)
    {
        var reverter = new ChangeReverter(
            new WindowsRegistry(caller.Identity.Sid),
            new RegistryWritePolicy(),
            new RegistryBackupStore(paths.Changesets),
            quarantine,
            PolicyFor(caller),
            services,
            new NotYetSupportedTaskManager());
        return new RollbackService(journal, reverter, loggers.CreateLogger<RollbackService>());
    }

    private static PathPolicy PolicyFor(CallerContext caller) =>
        new(new ProtectedLocationsProvider(
                c => new WindowsRegistry(c.Sid),
                _ => ProtectedLocationsProvider.ResolveKnownFolders(caller.Token.AccessToken))
            .GetFor(caller.Identity));

    // Zamanlanmış görev değiştiren eylem henüz yok; görevler Faz 5 zamanlayıcısı ile gelir.
    private sealed class NotYetSupportedTaskManager : IScheduledTaskManager
    {
        public bool? IsEnabled(string taskPath) => throw new NotSupportedException("No action changes scheduled tasks yet.");

        public void SetEnabled(string taskPath, bool enabled) => throw new NotSupportedException("No action changes scheduled tasks yet.");
    }
}
