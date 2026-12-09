using System.Runtime.InteropServices;
using SsayCare.Core.Ports;

namespace SsayCare.Platform.Services;

/// <summary>
/// Görev Zamanlayıcı 2.0 COM API'si (<c>Schedule.Service</c>), IDispatch ile geç bağlı (WUA ile aynı yaklaşım, ADR-0020).
/// Görevler yalnızca etkinleştirilir ya da devre dışı bırakılır; oluşturma ve silme yoktur.
/// </summary>
public sealed class WindowsScheduledTaskManager : IScheduledTaskManager
{
    // TASK_TRIGGER_TYPE2 ve TASK_ACTION_TYPE.
    private const int TriggerBoot = 8;
    private const int TriggerLogon = 9;
    private const int ActionExec = 0;
    private const int IncludeHidden = 1;

    public bool? IsEnabled(string taskPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(taskPath);
        try
        {
            return (bool)Connect().GetFolder("\\").GetTask(taskPath).Enabled;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    public void SetEnabled(string taskPath, bool enabled)
    {
        ArgumentException.ThrowIfNullOrEmpty(taskPath);
        Connect().GetFolder("\\").GetTask(taskPath).Enabled = enabled;
    }

    public IReadOnlyList<StartupTask> ListStartupTasks()
    {
        var found = new List<StartupTask>();
        Collect(Connect().GetFolder("\\"), found);
        return found;
    }

    private static void Collect(dynamic folder, List<StartupTask> found)
    {
        var tasks = folder.GetTasks(IncludeHidden);
        for (var i = 1; i <= (int)tasks.Count; i++)
        {
            try
            {
                var task = tasks[i];
                if (Read(task) is StartupTask info)
                {
                    found.Add(info);
                }
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException)
            {
                // Bozuk ya da erişilemeyen tek görev listeyi düşürmez.
            }
        }

        var children = folder.GetFolders(0);
        for (var i = 1; i <= (int)children.Count; i++)
        {
            Collect(children[i], found);
        }
    }

    private static StartupTask? Read(dynamic task)
    {
        var definition = task.Definition;
        var triggers = definition.Triggers;
        var atStartup = false;
        for (var i = 1; i <= (int)triggers.Count; i++)
        {
            atStartup |= (int)triggers[i].Type is TriggerBoot or TriggerLogon;
        }

        if (!atStartup)
        {
            return null;
        }

        string? command = null;
        var actions = definition.Actions;
        for (var i = 1; i <= (int)actions.Count && command is null; i++)
        {
            var action = actions[i];
            if ((int)action.Type == ActionExec)
            {
                command = $"{(string?)action.Path} {(string?)action.Arguments}".Trim();
            }
        }

        return new StartupTask((string)task.Path, (bool)task.Enabled, command);
    }

    private static dynamic Connect()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!;
        dynamic service = Activator.CreateInstance(type)!;
        service.Connect();
        return service;
    }
}
