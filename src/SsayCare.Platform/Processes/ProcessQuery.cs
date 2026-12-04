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
}
