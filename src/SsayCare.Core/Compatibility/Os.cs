namespace SsayCare.Core.Compatibility;

[Flags]
public enum EditionSet
{
    None = 0,
    Home = 1,
    Pro = 2,
    Enterprise = 4,
    Education = 8,
    All = Home | Pro | Enterprise | Education,
}

[Flags]
public enum ArchitectureSet
{
    None = 0,
    X64 = 1,
    Arm64 = 2,
    All = X64 | Arm64,
}

public enum WindowsEdition
{
    Unknown,
    Home,
    Pro,
    Enterprise,
    Education,
    Server,
}

public enum CpuArchitecture
{
    Unknown,
    X64,
    Arm64,
    X86,
}

public sealed record OsInfo(int Build, int Revision, WindowsEdition Edition, CpuArchitecture Architecture, string DisplayVersion)
{
    public const int Windows11FirstBuild = 22000;

    public bool IsWindows11 => Build >= Windows11FirstBuild;
}

public enum CompatibilityStatus
{
    Supported,
    BuildTooOld,
    BuildTooNew,
    EditionNotSupported,
    ArchitectureNotSupported,
    ServerNotSupported,
}

public sealed record OsRequirement(int MinBuild, int? MaxBuild, EditionSet Editions, ArchitectureSet Architectures)
{
    /// <summary>Windows 10 22H2 (19045) ve sonrası, tüm desteklenen sürümler.</summary>
    public static OsRequirement Windows10V22H2OrLater { get; } = new(19045, null, EditionSet.All, ArchitectureSet.All);

    /// <summary>Windows 11 23H2 (22631) ve sonrası.</summary>
    public static OsRequirement Windows11V23H2OrLater { get; } = new(22631, null, EditionSet.All, ArchitectureSet.All);

    public CompatibilityStatus Evaluate(OsInfo os)
    {
        ArgumentNullException.ThrowIfNull(os);

        if (os.Edition == WindowsEdition.Server)
        {
            return CompatibilityStatus.ServerNotSupported;
        }

        if (os.Build < MinBuild)
        {
            return CompatibilityStatus.BuildTooOld;
        }

        if (MaxBuild is { } max && os.Build > max)
        {
            return CompatibilityStatus.BuildTooNew;
        }

        // Bilinmeyen sürüm/mimari muhafazakâr şekilde desteklenmiyor sayılır.
        if (!Editions.HasFlag(ToEditionFlag(os.Edition)) || os.Edition == WindowsEdition.Unknown)
        {
            return CompatibilityStatus.EditionNotSupported;
        }

        if (!Architectures.HasFlag(ToArchitectureFlag(os.Architecture)) || os.Architecture is CpuArchitecture.Unknown or CpuArchitecture.X86)
        {
            return CompatibilityStatus.ArchitectureNotSupported;
        }

        return CompatibilityStatus.Supported;
    }

    private static EditionSet ToEditionFlag(WindowsEdition edition) => edition switch
    {
        WindowsEdition.Home => EditionSet.Home,
        WindowsEdition.Pro => EditionSet.Pro,
        WindowsEdition.Enterprise => EditionSet.Enterprise,
        WindowsEdition.Education => EditionSet.Education,
        _ => EditionSet.None,
    };

    private static ArchitectureSet ToArchitectureFlag(CpuArchitecture architecture) => architecture switch
    {
        CpuArchitecture.X64 => ArchitectureSet.X64,
        CpuArchitecture.Arm64 => ArchitectureSet.Arm64,
        _ => ArchitectureSet.None,
    };
}
