using SsayCare.Core.Ports;
using SsayCare.Core.Registry;
using SsayCare.Core.Safety;

namespace SsayCare.Testing;

public sealed class FakeServiceManager : IServiceManager
{
    public Dictionary<string, ServiceStartType> Services { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Servis adı → bağımlı (devre dışı olmayan) servisler.</summary>
    public Dictionary<string, List<string>> Dependents { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>SCM'nin erişimi reddettiği (TrustedInstaller korumalı) servisler.</summary>
    public HashSet<string> Protected { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int WriteCount { get; private set; }

    public ServiceInfo? Describe(string serviceName) =>
        Services.TryGetValue(serviceName, out var type)
            ? new ServiceInfo(serviceName, serviceName + " display", type, Running.Contains(serviceName), Dependents.GetValueOrDefault(serviceName) ?? [])
            : null;

    public ServiceStartType? GetStartType(string serviceName) => Services.TryGetValue(serviceName, out var t) ? t : null;

    public void SetStartType(string serviceName, ServiceStartType startType)
    {
        WriteCount++;
        if (Protected.Contains(serviceName))
        {
            throw new UnauthorizedAccessException($"Access to service '{serviceName}' is denied.");
        }

        Services[serviceName] = startType;
    }
}

public sealed class FakeScheduledTaskManager : IScheduledTaskManager
{
    public Dictionary<string, bool> Tasks { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool? IsEnabled(string taskPath) => Tasks.TryGetValue(taskPath, out var e) ? e : null;

    public void SetEnabled(string taskPath, bool enabled) => Tasks[taskPath] = enabled;
}

public sealed class FakeSignatureVerifier : ISignatureVerifier
{
    public Dictionary<string, SignatureState> States { get; } = new(StringComparer.OrdinalIgnoreCase);

    public SignatureState Verify(string filePath) => States.GetValueOrDefault(filePath, SignatureState.FileNotFound);
}

public sealed class FakeStorageInfo : IStorageInfo
{
    public List<VolumeHealth> Volumes { get; } = [];

    public IReadOnlyList<VolumeHealth> GetFixedVolumes() => Volumes;
}

public sealed class FakeSystemTools : ISystemTools
{
    public List<char> Optimized { get; } = [];

    public int ExitCode { get; set; }

    public Task<ToolRunResult> OptimizeVolumeAsync(char driveLetter, CancellationToken ct)
    {
        Optimized.Add(driveLetter);
        return Task.FromResult(new ToolRunResult(ExitCode, "ok"));
    }
}

/// <summary>Sahte sistem denetimleri; testler yazma sayılarını bileşenlerden okur.</summary>
public sealed class FakeSystemControls
{
    public InMemoryRegistry Registry { get; } = new();

    public FakeServiceManager Services { get; } = new();

    public FakeSignatureVerifier Signatures { get; } = new();

    public FakeStorageInfo Storage { get; } = new();

    public FakeSystemTools Tools { get; } = new();

    public FakeRepairTools Repair { get; } = new();

    public SystemControls Build(IRegistryWritePolicy policy) => new(Registry, policy, Services, Signatures, Storage, Tools, Repair);
}

/// <summary>Güvenlik sorguları; her alan ayrı ayarlanır, varsayılan "okunamadı" (<c>null</c>).</summary>
public sealed class FakeSecurityProbe : ISecurityProbe
{
    public DefenderStatus? Defender { get; set; }

    public List<AntivirusProduct>? Antivirus { get; set; }

    public List<VolumeEncryption>? Encryption { get; set; }

    public TpmStatus? Tpm { get; set; }

    public DeviceGuardStatus? DeviceGuard { get; set; }

    public List<string>? Administrators { get; set; }

    public List<ListeningPort>? Ports { get; set; }

    public DefenderStatus? GetDefender() => Defender;

    public IReadOnlyList<AntivirusProduct>? GetAntivirusProducts() => Antivirus;

    public IReadOnlyList<VolumeEncryption>? GetVolumeEncryption() => Encryption;

    public TpmStatus? GetTpm() => Tpm;

    public DeviceGuardStatus? GetDeviceGuard() => DeviceGuard;

    public IReadOnlyList<string>? GetLocalAdministrators() => Administrators;

    public IReadOnlyList<ListeningPort>? GetListeningPorts() => Ports;
}

public sealed class FakeRepairTools : IRepairTools
{
    public List<(RepairTool Tool, char? Drive)> Runs { get; } = [];

    public int ExitCode { get; set; }

    public IReadOnlyList<string> OutputLines { get; set; } = ["line 1", "line 2"];

    public Task<ToolRunResult> RunAsync(RepairTool tool, char? drive, IProgress<string>? output, CancellationToken ct)
    {
        Runs.Add((tool, drive));
        foreach (var line in OutputLines)
        {
            output?.Report(line);
        }

        return Task.FromResult(new ToolRunResult(ExitCode, string.Join("\n", OutputLines)));
    }
}
