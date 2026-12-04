using System.Reflection;

namespace SsayCare.Engine.Tests;

/// <summary>Katman kuralları (ARCHITECTURE.md): Core hiçbir şeye, kütüphaneler yalnızca Core'a bağlı.</summary>
public sealed class ArchitectureTests
{
    private static readonly Assembly CoreAssembly = typeof(global::SsayCare.Core.AppInfo).Assembly;
    private static readonly Assembly IpcAssembly = typeof(global::SsayCare.Ipc.Protocol.FrameCodec).Assembly;
    private static readonly Assembly PlatformAssembly = typeof(global::SsayCare.Platform.KnownPaths).Assembly;
    private static readonly Assembly SafetyAssembly = typeof(global::SsayCare.Safety.Paths.PathPolicy).Assembly;

    [Fact]
    public void Core_depends_only_on_the_base_class_library() =>
        References(CoreAssembly).Should().OnlyContain(n => n.StartsWith("System", StringComparison.Ordinal) || n == "netstandard" || n.StartsWith("Microsoft.Win32", StringComparison.Ordinal));

    [Theory]
    [InlineData("Ipc")]
    [InlineData("Platform")]
    [InlineData("Safety")]
    public void Libraries_depend_only_on_core_among_our_assemblies(string layer)
    {
        var assembly = layer switch { "Ipc" => IpcAssembly, "Platform" => PlatformAssembly, _ => SafetyAssembly };

        References(assembly).Where(n => n.StartsWith("SsayCare", StringComparison.Ordinal)).Should().Equal("SsayCare.Core");
    }

    [Fact]
    public void Ipc_has_no_third_party_dependencies() =>
        References(IpcAssembly)
            .Where(n => !n.StartsWith("System", StringComparison.Ordinal) && !n.StartsWith("SsayCare", StringComparison.Ordinal) && !n.StartsWith("Microsoft.Win32", StringComparison.Ordinal))
            .Should().BeEmpty("the IPC library is loaded into the UI process");

    private static IEnumerable<string> References(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(static a => a.Name!);
}
