using System.ComponentModel;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Services;

namespace SsayCare.Platform.Services;

/// <summary>
/// Servis başlangıç tipleri yalnızca Service Control Manager API'siyle okunur ve değiştirilir (registry'deki Services
/// ağacı yazma politikasında kapalıdır). Erişim reddi (TrustedInstaller korumalı servisler)
/// <see cref="UnauthorizedAccessException"/> olarak döner; çağıran atlar ve raporlar.
/// </summary>
public sealed class WindowsServiceManager : IServiceManager
{
    private const uint ServiceNoChange = 0xFFFFFFFF;

    public ServiceInfo? Describe(string serviceName)
    {
        ArgumentException.ThrowIfNullOrEmpty(serviceName);
        using var controller = new ServiceController(serviceName);
        try
        {
            var dependents = controller.DependentServices
                .Where(static d => d.StartType != ServiceStartMode.Disabled)
                .Select(static d => d.ServiceName)
                .ToList();
            return new ServiceInfo(
                controller.ServiceName,
                controller.DisplayName,
                GetStartType(serviceName) ?? ServiceStartType.Manual,
                controller.Status is not (ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending),
                dependents);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    public unsafe ServiceStartType? GetStartType(string serviceName)
    {
        ArgumentException.ThrowIfNullOrEmpty(serviceName);
        using var controller = new ServiceController(serviceName);
        ServiceStartMode mode;
        try
        {
            mode = controller.StartType;
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        return mode switch
        {
            ServiceStartMode.Boot => ServiceStartType.Boot,
            ServiceStartMode.System => ServiceStartType.System,
            ServiceStartMode.Automatic => IsDelayed(serviceName) ? ServiceStartType.AutomaticDelayed : ServiceStartType.Automatic,
            ServiceStartMode.Manual => ServiceStartType.Manual,
            _ => ServiceStartType.Disabled,
        };
    }

    public unsafe void SetStartType(string serviceName, ServiceStartType startType)
    {
        ArgumentException.ThrowIfNullOrEmpty(serviceName);
        var nativeStart = startType switch
        {
            ServiceStartType.Automatic or ServiceStartType.AutomaticDelayed => SERVICE_START_TYPE.SERVICE_AUTO_START,
            ServiceStartType.Manual => SERVICE_START_TYPE.SERVICE_DEMAND_START,
            ServiceStartType.Disabled => SERVICE_START_TYPE.SERVICE_DISABLED,

            // Sürücü (boot/system) başlangıç tipleri bu ürün tarafından asla ayarlanmaz.
            _ => throw new InvalidOperationException($"Start type {startType} is never set by this product."),
        };

        using var manager = PInvoke.OpenSCManager((string?)null, null, PInvoke.SC_MANAGER_CONNECT);
        ThrowIfInvalid(manager.IsInvalid, "OpenSCManager");
        using var service = PInvoke.OpenService(manager, serviceName, PInvoke.SERVICE_CHANGE_CONFIG | PInvoke.SERVICE_QUERY_CONFIG);
        ThrowIfInvalid(service.IsInvalid, $"OpenService({serviceName})");

        if (!PInvoke.ChangeServiceConfig(service, (ENUM_SERVICE_TYPE)ServiceNoChange, nativeStart, (SERVICE_ERROR)ServiceNoChange, null, null, null, null, null, null))
        {
            ThrowLastError($"ChangeServiceConfig({serviceName})");
        }

        if (nativeStart == SERVICE_START_TYPE.SERVICE_AUTO_START)
        {
            var info = new SERVICE_DELAYED_AUTO_START_INFO { fDelayedAutostart = startType == ServiceStartType.AutomaticDelayed };
            if (!PInvoke.ChangeServiceConfig2W(service, SERVICE_CONFIG.SERVICE_CONFIG_DELAYED_AUTO_START_INFO, &info))
            {
                ThrowLastError($"ChangeServiceConfig2({serviceName})");
            }
        }
    }

    private static unsafe bool IsDelayed(string serviceName)
    {
        using var manager = PInvoke.OpenSCManager((string?)null, null, PInvoke.SC_MANAGER_CONNECT);
        if (manager.IsInvalid)
        {
            return false;
        }

        using var service = PInvoke.OpenService(manager, serviceName, PInvoke.SERVICE_QUERY_CONFIG);
        if (service.IsInvalid)
        {
            return false;
        }

        SERVICE_DELAYED_AUTO_START_INFO info;
        return PInvoke.QueryServiceConfig2W(service, SERVICE_CONFIG.SERVICE_CONFIG_DELAYED_AUTO_START_INFO, (byte*)&info, (uint)sizeof(SERVICE_DELAYED_AUTO_START_INFO), out _) &&
               info.fDelayedAutostart;
    }

    private static void ThrowIfInvalid(bool invalid, string operation)
    {
        if (invalid)
        {
            ThrowLastError(operation);
        }
    }

    private static void ThrowLastError(string operation)
    {
        var error = Marshal.GetLastPInvokeError();
        if (error == (int)WIN32_ERROR.ERROR_ACCESS_DENIED)
        {
            throw new UnauthorizedAccessException($"{operation}: access denied.");
        }

        throw new Win32Exception(error, $"{operation} failed.");
    }
}
