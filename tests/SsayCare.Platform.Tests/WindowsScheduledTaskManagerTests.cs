using SsayCare.Platform.Services;

namespace SsayCare.Platform.Tests;

/// <summary>Gerçek Görev Zamanlayıcı, yalnızca okuma.</summary>
public sealed class WindowsScheduledTaskManagerTests
{
    [Fact]
    public void Startup_tasks_are_listed_with_the_state_the_scheduler_reports()
    {
        var manager = new WindowsScheduledTaskManager();

        var tasks = manager.ListStartupTasks();

        tasks.Should().NotBeEmpty("every Windows installation has sign-in tasks");
        tasks.Should().OnlyContain(static t => t.Path.StartsWith('\\'));
        manager.IsEnabled(tasks[0].Path).Should().Be(tasks[0].Enabled);
    }

    [Fact]
    public void A_missing_task_has_no_state()
    {
        var manager = new WindowsScheduledTaskManager();

        manager.IsEnabled(@"\SsayCare-No-Such-Task").Should().BeNull();
        manager.IsEnabled(@"\SsayCare-No-Such-Folder\Task").Should().BeNull();
    }
}
