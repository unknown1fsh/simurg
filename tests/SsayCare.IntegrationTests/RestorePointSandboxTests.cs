using SsayCare.Core.Safety;
using SsayCare.Platform.Registry;
using SsayCare.Platform.RestorePoints;

namespace SsayCare.IntegrationTests;

/// <summary>
/// Sistem değiştiren testler yalnızca Windows Sandbox veya VM içinde çalışır (SSAYCARE_SANDBOX=1).
/// Geliştirme makinesinde ve CI'da atlanır (CLAUDE.md §10).
/// </summary>
public sealed class RestorePointSandboxTests
{
    private static bool InSandbox => Environment.GetEnvironmentVariable("SSAYCARE_SANDBOX") == "1";

    [Fact]
    [Trait("Category", "Destructive")]
    public async Task Second_restore_point_within_frequency_window_is_reported_as_skipped()
    {
        Assert.SkipUnless(InSandbox, "Destructive: runs only inside Windows Sandbox/VM (SSAYCARE_SANDBOX=1).");
        var service = new RestorePointService(new WindowsRegistry());

        var first = await service.CreateAsync("SSAY Care integration 1", CancellationToken.None);
        var second = await service.CreateAsync("SSAY Care integration 2", CancellationToken.None);

        first.Outcome.Should().BeOneOf(RestorePointOutcome.Created, RestorePointOutcome.SkippedFrequencyLimit, RestorePointOutcome.ProtectionDisabled);
        if (first.Outcome == RestorePointOutcome.Created)
        {
            second.Outcome.Should().Be(RestorePointOutcome.SkippedFrequencyLimit);
        }
    }
}
