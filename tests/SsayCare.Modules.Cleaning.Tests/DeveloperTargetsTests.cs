using SsayCare.Core.Actions;
using SsayCare.Testing;

namespace SsayCare.Modules.Cleaning.Tests;

public sealed class DeveloperTargetsTests
{
    private const string Profile = @"C:\Users\u";
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Old = Now.AddDays(-200);
    private static readonly DateTimeOffset Recent = Now.AddDays(-5);
    private readonly InMemoryFileSystem _fs = new();

    [Fact]
    public void Developer_actions_are_opt_in_and_only_artifacts_use_quarantine()
    {
        var caches = CleaningModule.Providers.Single(static p => p.Descriptor.Id.Value == CleaningModule.DeveloperCaches).Descriptor;
        var artifacts = CleaningModule.Providers.Single(static p => p.Descriptor.Id.Value == CleaningModule.DeveloperArtifacts).Descriptor;

        caches.Should().Match<ActionDescriptor>(static d => d.Risk == RiskLevel.Safe && d.Scope == ActionScope.CurrentUser);
        artifacts.Should().Match<ActionDescriptor>(static d => d.Risk == RiskLevel.Low && d.Reversibility == Reversibility.ReversibleViaQuarantine);
        CleaningModule.QuickClean.Should().NotContain([CleaningModule.DeveloperCaches, CleaningModule.DeveloperArtifacts]);
    }

    [Fact]
    public void Only_stale_node_modules_and_build_outputs_next_to_a_project_file_are_found()
    {
        _fs.AddDirectory(@"C:\Users\u\src\old-web\node_modules", lastWrite: Old);
        _fs.AddDirectory(@"C:\Users\u\src\new-web\node_modules", lastWrite: Recent);
        _fs.AddFile(@"C:\Users\u\src\api\Api.csproj", 1);
        _fs.AddDirectory(@"C:\Users\u\src\api\bin", lastWrite: Old);
        _fs.AddDirectory(@"C:\Users\u\src\api\obj", lastWrite: Old);
        _fs.AddDirectory(@"C:\Users\u\Documents\bin", lastWrite: Old);
        _fs.AddFile(@"C:\Users\u\src\svc\pom.xml", 1);
        _fs.AddDirectory(@"C:\Users\u\src\svc\target", lastWrite: Old);

        var found = DeveloperTargets.FindStaleProjectFolders(_fs, Profile, Now);

        found.Should().BeEquivalentTo(
            @"C:\Users\u\src\old-web\node_modules", @"C:\Users\u\src\api\bin", @"C:\Users\u\src\api\obj", @"C:\Users\u\src\svc\target");
    }

    [Fact]
    public void Tool_folders_appdata_onedrive_links_and_nested_node_modules_are_not_searched()
    {
        _fs.AddDirectory(@"C:\Users\u\.vscode\extensions\x\node_modules", lastWrite: Old);
        _fs.AddDirectory(@"C:\Users\u\AppData\Local\app\node_modules", lastWrite: Old);
        _fs.AddDirectory(@"C:\Users\u\OneDrive\proj\node_modules", lastWrite: Old);
        _fs.AddDirectory(@"C:\Users\u\link", FileAttributes.ReparsePoint);
        _fs.AddDirectory(@"C:\Users\u\link\proj\node_modules", lastWrite: Old);
        _fs.AddDirectory(@"C:\Users\u\web\node_modules\pkg\node_modules", lastWrite: Old);

        var found = DeveloperTargets.FindStaleProjectFolders(_fs, Profile, Now);

        found.Should().Equal(@"C:\Users\u\web\node_modules");
    }

    [Fact]
    public void The_search_stops_at_the_depth_limit()
    {
        var deep = Profile + string.Concat(Enumerable.Repeat(@"\d", DeveloperTargets.MaxSearchDepth)) + @"\node_modules";
        _fs.AddDirectory(deep, lastWrite: Old);

        DeveloperTargets.FindStaleProjectFolders(_fs, Profile, Now).Should().BeEmpty();
    }

    [Fact]
    public void Only_older_versions_of_a_jetbrains_product_are_offered()
    {
        _fs.AddDirectory(@"C:\Users\u\AppData\Local\JetBrains\Rider2024.1");
        _fs.AddDirectory(@"C:\Users\u\AppData\Local\JetBrains\Rider2025.2");
        _fs.AddDirectory(@"C:\Users\u\AppData\Local\JetBrains\Rider2024.3");
        _fs.AddDirectory(@"C:\Users\u\AppData\Local\JetBrains\IntelliJIdea2025.1");
        _fs.AddDirectory(@"C:\Users\u\AppData\Local\JetBrains\Toolbox");

        DeveloperTargets.OldJetBrainsVersions(_fs, @"C:\Users\u\AppData\Local\JetBrains").Should().BeEquivalentTo(
            @"C:\Users\u\AppData\Local\JetBrains\Rider2024.1", @"C:\Users\u\AppData\Local\JetBrains\Rider2024.3");
    }
}
