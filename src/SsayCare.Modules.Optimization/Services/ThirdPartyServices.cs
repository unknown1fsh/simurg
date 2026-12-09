using System.Buffers.Binary;
using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Inventory;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;

namespace SsayCare.Modules.Optimization.Services;

/// <summary>
/// Otomatik başlayan üçüncü taraf servisler (ADR-0024 §3); hedef "El ile"dir, devre dışı değil. Envanter registry'den salt
/// okunur, değişiklik yalnızca SCM ile yapılır. Atlananlar: Windows klasöründeki servisler, kilitli liste, Simurg'un kendi
/// servisi ve korumalı (<c>LaunchProtected</c>) servisler, yani antivirüsler.
/// </summary>
internal static class ThirdPartyServices
{
    private const uint Win32ServiceMask = 0x30;
    private const uint AutomaticStart = 2;
    private static readonly RegistryKeyPath Root = new(RegistryRoot.LocalMachine, @"SYSTEM\CurrentControlSet\Services");

    public static IReadOnlyList<ServiceTarget> Find(AnalysisContext context, ActionEnvironment environment)
    {
        var targets = new List<ServiceTarget>();
        foreach (var name in context.Registry.GetSubKeyNames(Root))
        {
            var key = Root.Child(name);
            if (name.Equals("SsayCareEngine", StringComparison.OrdinalIgnoreCase)
                || ServiceCatalog.Locked.Contains(name)
                || DWord(context.Registry, key, "Start") != AutomaticStart
                || (DWord(context.Registry, key, "Type") & Win32ServiceMask) is null or 0
                || DWord(context.Registry, key, "LaunchProtected") is > 0
                || context.Registry.GetValue(new RegistryValuePath(key, "ImagePath")) is not { Type: RegistryValueType.Sz or RegistryValueType.ExpandSz } image)
            {
                continue;
            }

            var command = Encoding.Unicode.GetString(image.Span).TrimEnd('\0');
            if (CommandLineParser.ExecutablePath(command, environment.User, environment.System) is { } exe
                && Path.IsPathFullyQualified(exe)
                && !exe.StartsWith(environment.System.Windows + "\\", StringComparison.OrdinalIgnoreCase)
                && !IsMicrosoftDefender(exe))
            {
                targets.Add(new ServiceTarget(name, ServiceStartType.Manual, exe));
            }
        }

        return targets;
    }

    private static bool IsMicrosoftDefender(string exe) =>
        exe.Contains(@"\Windows Defender", StringComparison.OrdinalIgnoreCase);

    private static uint? DWord(IReadOnlyRegistry registry, RegistryKeyPath key, string name) =>
        registry.GetValue(new RegistryValuePath(key, name)) is { Type: RegistryValueType.DWord } value && value.Span.Length >= 4
            ? BinaryPrimitives.ReadUInt32LittleEndian(value.Span)
            : null;
}
