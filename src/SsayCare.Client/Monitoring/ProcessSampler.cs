using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SsayCare.Client.Monitoring;

/// <param name="CpuPercent">Son iki örnek arasındaki pay (tüm çekirdeklere göre, 0-100); ilk örnekte ya da erişim yoksa null.</param>
/// <param name="PrivateBytes">Erişim yoksa (başka kullanıcının ya da korumalı süreç) null.</param>
public sealed record ProcessSample(int Id, int? ParentId, string Name, long? WorkingSet, long? PrivateBytes, double? CpuPercent, string? Path);

/// <summary>
/// Süreç listesi (ADR-0021 §8), kullanıcı yetkisiyle. Üst süreç Toolhelp anlık görüntüsünden, yol
/// <c>QueryFullProcessImageName</c> ile (sınırlı sorgu hakkı) okunur. Hiçbir süreç değiştirilmez.
/// </summary>
public sealed partial class ProcessSampler(TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<int, (TimeSpan Cpu, long At)> _last = [];
    private readonly Dictionary<int, string?> _paths = [];

    /// <param name="withPaths">Yol yalnızca gösterilecek satırlar için gerekir; tray örneklemesi istemez.</param>
    public IReadOnlyList<ProcessSample> Sample(bool withPaths)
    {
        var parents = ParentIds();
        var now = _time.GetTimestamp();
        var cores = Environment.ProcessorCount;
        var list = new List<ProcessSample>();
        var seen = new HashSet<int>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                var id = process.Id;
                seen.Add(id);
                long? workingSet = null, privateBytes = null;
                double? cpu = null;
                try
                {
                    workingSet = process.WorkingSet64;
                    privateBytes = process.PrivateMemorySize64;
                    var total = process.TotalProcessorTime;
                    if (_last.TryGetValue(id, out var last))
                    {
                        var wall = _time.GetElapsedTime(last.At, now).TotalMilliseconds;
                        cpu = wall > 0 ? Math.Clamp((total - last.Cpu).TotalMilliseconds / (wall * cores) * 100, 0, 100) : null;
                    }

                    _last[id] = (total, now);
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // Erişim yok ya da süreç bu arada çıktı: değer bilinmiyor olarak kalır.
                }

                list.Add(new ProcessSample(id, parents.GetValueOrDefault(id), process.ProcessName, workingSet, privateBytes, cpu, withPaths ? PathOf(id) : null));
            }
        }

        foreach (var gone in _last.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _last.Remove(gone);
            _paths.Remove(gone);
        }

        return list;
    }

    private unsafe string? PathOf(int id)
    {
        if (_paths.TryGetValue(id, out var cached))
        {
            return cached;
        }

        string? path = null;
        var handle = OpenProcess(QueryLimitedInformation, false, (uint)id);
        if (handle != 0)
        {
            try
            {
                const int capacity = 1024;
                var buffer = stackalloc char[capacity];
                var size = (uint)capacity;
                if (QueryFullProcessImageNameW(handle, 0, buffer, ref size))
                {
                    path = new string(buffer, 0, (int)size);
                }
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        _paths[id] = path;
        return path;
    }

    private static unsafe Dictionary<int, int> ParentIds()
    {
        var map = new Dictionary<int, int>();
        var snapshot = CreateToolhelp32Snapshot(SnapProcess, 0);
        if (snapshot == -1)
        {
            return map;
        }

        try
        {
            var entry = new ProcessEntry { Size = (uint)sizeof(ProcessEntry) };
            for (var ok = Process32FirstW(snapshot, ref entry); ok; ok = Process32NextW(snapshot, ref entry))
            {
                map[(int)entry.ProcessId] = (int)entry.ParentProcessId;
            }
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return map;
    }

    private const uint SnapProcess = 0x00000002;
    private const uint QueryLimitedInformation = 0x1000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct ProcessEntry
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public nuint DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;
        public fixed char ExeFile[260];
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint CreateToolhelp32Snapshot(uint flags, uint processId);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32FirstW(nint snapshot, ref ProcessEntry entry);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32NextW(nint snapshot, ref ProcessEntry entry);

    [LibraryImport("kernel32.dll")]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageNameW(nint process, uint flags, char* buffer, ref uint size);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
