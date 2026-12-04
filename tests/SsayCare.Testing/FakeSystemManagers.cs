using SsayCare.Core.Ports;
using SsayCare.Core.Registry;

namespace SsayCare.Testing;

public sealed class FakeServiceManager : IServiceManager
{
    public Dictionary<string, ServiceStartType> Services { get; } = new(StringComparer.OrdinalIgnoreCase);

    public ServiceStartType? GetStartType(string serviceName) => Services.TryGetValue(serviceName, out var t) ? t : null;

    public void SetStartType(string serviceName, ServiceStartType startType) => Services[serviceName] = startType;
}

public sealed class FakeScheduledTaskManager : IScheduledTaskManager
{
    public Dictionary<string, bool> Tasks { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool? IsEnabled(string taskPath) => Tasks.TryGetValue(taskPath, out var e) ? e : null;

    public void SetEnabled(string taskPath, bool enabled) => Tasks[taskPath] = enabled;
}
