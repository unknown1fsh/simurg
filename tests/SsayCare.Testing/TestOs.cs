using SsayCare.Core.Actions;
using SsayCare.Core.Compatibility;

namespace SsayCare.Testing;

public static class TestOs
{
    public static OsInfo Win11Pro24H2 { get; } = new(26100, 2000, WindowsEdition.Pro, CpuArchitecture.X64, "24H2");

    public static OsInfo Win10Home22H2 { get; } = new(19045, 5000, WindowsEdition.Home, CpuArchitecture.X64, "22H2");

    public static CallerIdentity StandardUser { get; } = new("S-1-5-21-1-2-3-1001", "TEST\\user", false);

    public static CallerIdentity Admin { get; } = new("S-1-5-21-1-2-3-500", "TEST\\admin", true);
}
