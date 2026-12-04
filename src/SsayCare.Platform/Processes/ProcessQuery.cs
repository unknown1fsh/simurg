using System.ComponentModel;
using System.Diagnostics;
using SsayCare.Core.Ports;

namespace SsayCare.Platform.Processes;

public sealed class ProcessQuery : IProcessQuery
{
    public bool IsRunning(string imageName)
    {
        ArgumentException.ThrowIfNullOrEmpty(imageName);
        var processes = Process.GetProcessesByName(imageName);
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    /// <summary>Korumalı süreçlerin yolu okunamaz ve atlanır; bu yalnızca bir eksik kanıttır, hata değildir.</summary>
    public IReadOnlyList<string> GetExecutablePaths()
    {
        var paths = new List<string>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName is { Length: > 0 } path)
                    {
                        paths.Add(path);
                    }
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                }
            }
        }

        return paths;
    }
}
