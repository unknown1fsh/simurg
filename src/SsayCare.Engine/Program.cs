using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using Serilog;
using SsayCare.Core;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Safety;
using SsayCare.Engine.Commands;
using SsayCare.Engine.Hosting;
using SsayCare.Engine.Ipc;
using SsayCare.Platform;
using SsayCare.Platform.FileSystem;
using SsayCare.Modules.Cleaning;
using SsayCare.Modules.Optimization;
using SsayCare.Modules.Privacy;
using SsayCare.Modules.Monitoring;
using SsayCare.Modules.Security;
using SsayCare.Modules.Toolbox;
using SsayCare.Modules.Updates;
using SsayCare.Platform.Os;
using SsayCare.Platform.Processes;
using SsayCare.Platform.Registry;
using SsayCare.Platform.RestorePoints;
using SsayCare.Platform.Security;
using SsayCare.Platform.Services;
using SsayCare.Platform.Storage;
using SsayCare.Platform.Updates;
using SsayCare.Safety.Journal;
using SsayCare.Safety.Metrics;
using SsayCare.Safety.Quarantine;

namespace SsayCare.Engine;

internal static class Program
{
    /// <summary>Uyguladığı değerlerin kalıcı olması beklenen optimizasyon eylemleri (sapma algılama, ADR-0019).</summary>
    private static readonly string[] DriftTrackedOptimizations = [OptimizationModule.TweaksUser, OptimizationModule.TweaksMachine, OptimizationModule.GpuScheduling];

    public const string ServiceName = "SsayCareEngine";

    private static async Task<int> Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        var runningAsService = WindowsServiceHelpers.IsWindowsService();

        builder.Services.AddWindowsService(o => o.ServiceName = ServiceName);
        builder.Services.AddSerilog(lc => lc
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(runningAsService ? KnownPaths.EngineLogs : Path.Combine(AppContext.BaseDirectory, "logs"), "engine-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                formatProvider: System.Globalization.CultureInfo.InvariantCulture));

        var dataRoot = runningAsService ? KnownPaths.EngineDataRoot : Path.Combine(AppContext.BaseDirectory, "dev-data");

        builder.Services.AddSingleton<IClock, SystemClock>();
        builder.Services.AddSingleton<IOsInfoProvider>(_ => new OsInfoProvider(new WindowsRegistry()));
        builder.Services.AddSingleton<IRestorePointService>(_ => new RestorePointService(new WindowsRegistry()));
        builder.Services.AddSingleton<ISecureFileOps, SecureFileOps>();
        builder.Services.AddSingleton(new EngineDataPaths(dataRoot));
        builder.Services.AddSingleton<IProcessQuery, ProcessQuery>();
        builder.Services.AddSingleton<IChangeJournal>(sp =>
            SqliteChangeJournal.OpenAsync(sp.GetRequiredService<EngineDataPaths>().Journal, sp.GetRequiredService<IClock>(), CancellationToken.None).GetAwaiter().GetResult());
        builder.Services.AddSingleton(sp => new QuarantineStore(
            sp.GetRequiredService<ISecureFileOps>(),
            new QuarantineOptions(Path.Combine(dataRoot, "Quarantine"), KnownPaths.VolumeQuarantineFolderName, TimeSpan.FromDays(7), ApplyAccessControl: runningAsService),
            sp.GetRequiredService<IClock>()));
        builder.Services.AddSingleton<IQuarantine>(sp => sp.GetRequiredService<QuarantineStore>());

        // Whitelist: yalnızca modüllerin kaydettiği sağlayıcılar.
        builder.Services.AddSingleton<IActionCatalog>(_ => new ActionCatalog([.. CleaningModule.Providers, .. OptimizationModule.Providers, .. PrivacyModule.Providers, .. ToolboxModule.Providers, .. UpdatesModule.Providers]));
        builder.Services.AddSingleton(new QuickCleanPolicy(CleaningModule.QuickClean.Select(static id => new ActionId(id)).ToList()));
        builder.Services.AddSingleton(new DriftPolicy(new HashSet<ActionId>(
            PrivacyModule.PolicyActions.Concat(DriftTrackedOptimizations).Select(static id => new ActionId(id)))));
        builder.Services.AddSingleton<SettingsDriftDetector>();
        builder.Services.AddSingleton<IMetricsProbe, WindowsMetricsProbe>();
        builder.Services.AddSingleton<IMetricsStore>(sp =>
            SqliteMetricsStore.OpenAsync(sp.GetRequiredService<EngineDataPaths>().Metrics, CancellationToken.None).GetAwaiter().GetResult());
        builder.Services.AddSingleton(HealthPolicy.Default);
        builder.Services.AddSingleton<HealthService>();
        builder.Services.AddSingleton(sp => new AnalysisCache(sp.GetRequiredService<IClock>(), TimeSpan.FromMinutes(15)));
        builder.Services.AddSingleton<ICallerScopedFactory, WindowsCallerScopedFactory>();
        builder.Services.AddSingleton<CommandDispatcher>();
        builder.Services.AddSingleton<IAuthenticodeVerifier, AuthenticodeVerifier>();
        builder.Services.AddSingleton<ISignatureVerifier, SignatureVerifier>();
        builder.Services.AddSingleton<IServiceManager, WindowsServiceManager>();
        builder.Services.AddSingleton<IScheduledTaskManager, WindowsScheduledTaskManager>();
        builder.Services.AddSingleton<IStorageInfo, WindowsStorageInfo>();
        builder.Services.AddSingleton<ISystemTools, WindowsSystemTools>();
        builder.Services.AddSingleton<IRepairTools, WindowsRepairTools>();
        builder.Services.AddSingleton<ISecurityProbe, WindowsSecurityProbe>();
        builder.Services.AddSingleton<IWindowsUpdateAgent, WindowsUpdateAgent>();
        builder.Services.AddSingleton<IUpdateStatusProbe, WindowsUpdateStatusProbe>();
        builder.Services.AddSingleton<IHardwareInventoryProbe, WmiHardwareInventory>();
        builder.Services.AddSingleton<IReportCatalog>(sp => new ReportCatalog([.. PrivacyModule.Reports, .. SecurityModule.Reports, .. UpdatesModule.Reports, .. MonitoringModule.Reports], sp.GetRequiredService<IActionCatalog>()));
        builder.Services.AddSingleton<ICallerVerifier>(sp =>
        {
            var authenticode = sp.GetRequiredService<IAuthenticodeVerifier>();
            // Debug servis kurulumu (scripts/dev-install-engine.ps1) istemcileri ayrı bin klasörlerinden çalıştırır.
#if DEBUG
            var policy = ClientImagePolicy.Unrestricted;
#else
            var policy = runningAsService && Environment.ProcessPath is { } self
                ? ClientImagePolicy.ForInstalledEngine(self, authenticode)
                : ClientImagePolicy.Unrestricted;
#endif
            return new WindowsCallerVerifier(policy, authenticode);
        });
        builder.Services.AddSingleton(new PipeServerOptions(
            AppInfo.EnginePipeName,
            runningAsService ? PipeSecurityFactory.CreateEngineSecurity : PipeSecurityFactory.CreateCurrentUserSecurity));
        builder.Services.AddSingleton<PipeServer>();
        builder.Services.AddHostedService<EngineHostedService>();

        try
        {
            await builder.Build().RunAsync().ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Pipe adı başka bir süreç tarafından tutuluyorsa (squatting) Engine bilinçli olarak başlamaz.
            Log.Fatal(ex, "Engine failed to start");
            return 1;
        }
        finally
        {
            await Log.CloseAndFlushAsync().ConfigureAwait(false);
        }
    }
}
