using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;

namespace SsayCare.Platform.Os;

/// <summary>
/// OS sürüm bilgisini registry'den okur. <c>Environment.OSVersion</c> uygulama manifestine göre yalan söyleyebilir;
/// <c>ProductName</c> Windows 11'de hâlâ "Windows 10" der — bu yüzden yalnızca build ve EditionID kullanılır.
/// </summary>
public sealed class OsInfoProvider(IReadOnlyRegistry registry, Func<Architecture>? architecture = null) : IOsInfoProvider
{
    private readonly Func<Architecture> _architecture = architecture ?? (() => RuntimeInformation.OSArchitecture);

    public OsInfo GetOsInfo()
    {
        var key = KnownRegistryKeys.WindowsNtCurrentVersion;
        var build = int.TryParse(ReadString(key, "CurrentBuildNumber"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var b) ? b : 0;
        var revision = ReadDWord(key, "UBR") ?? 0;
        var displayVersion = ReadString(key, "DisplayVersion") ?? string.Empty;
        var edition = MapEdition(ReadString(key, "EditionID"), ReadString(key, "InstallationType"));
        var arch = _architecture() switch
        {
            Architecture.X64 => CpuArchitecture.X64,
            Architecture.Arm64 => CpuArchitecture.Arm64,
            Architecture.X86 => CpuArchitecture.X86,
            _ => CpuArchitecture.Unknown,
        };

        return new OsInfo(build, (int)revision, edition, arch, displayVersion);
    }

    internal static WindowsEdition MapEdition(string? editionId, string? installationType)
    {
        if (string.Equals(installationType, "Server", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(installationType, "Server Core", StringComparison.OrdinalIgnoreCase) ||
            editionId?.StartsWith("Server", StringComparison.OrdinalIgnoreCase) == true)
        {
            return WindowsEdition.Server;
        }

        return editionId switch
        {
            null => WindowsEdition.Unknown,
            _ when editionId.StartsWith("Core", StringComparison.OrdinalIgnoreCase) => WindowsEdition.Home,
            _ when editionId.StartsWith("Professional", StringComparison.OrdinalIgnoreCase) => WindowsEdition.Pro,
            _ when editionId.StartsWith("Enterprise", StringComparison.OrdinalIgnoreCase) ||
                   editionId.StartsWith("IoTEnterprise", StringComparison.OrdinalIgnoreCase) => WindowsEdition.Enterprise,
            _ when editionId.StartsWith("Education", StringComparison.OrdinalIgnoreCase) => WindowsEdition.Education,
            _ => WindowsEdition.Unknown,
        };
    }

    private string? ReadString(RegistryKeyPath key, string name)
    {
        var value = registry.GetValue(new RegistryValuePath(key, name));
        return value is { Type: RegistryValueType.Sz or RegistryValueType.ExpandSz }
            ? Encoding.Unicode.GetString(value.Span).TrimEnd('\0')
            : null;
    }

    private uint? ReadDWord(RegistryKeyPath key, string name)
    {
        var value = registry.GetValue(new RegistryValuePath(key, name));
        return value is { Type: RegistryValueType.DWord } && value.Span.Length >= 4
            ? BinaryPrimitives.ReadUInt32LittleEndian(value.Span)
            : null;
    }
}
