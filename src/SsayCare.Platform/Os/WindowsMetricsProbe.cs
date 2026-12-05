using System.Globalization;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using SsayCare.Core.Ports;

namespace SsayCare.Platform.Os;

/// <summary>
/// Sistem geneli ölçümler (ADR-0021 §4). Her ölçüm ayrı denenir; başarısız olan <c>null</c> döner, tahmin üretilmez.
/// </summary>
public sealed partial class WindowsMetricsProbe : IMetricsProbe
{
    private const string BootLog = "Microsoft-Windows-Diagnostics-Performance/Operational";
    private const string BootQuery = "*[System[EventID=100]]";

    public long? SystemDriveFreeBytes()
    {
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory);
            return root is null ? null : new DriveInfo(root).TotalFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public int? ProcessCount() => PerformanceInfo() is { } info ? (int)info.ProcessCount : null;

    public long? CommittedBytes() => PerformanceInfo() is { } info ? (long)info.CommitTotal * (long)info.PageSize : null;

    /// <summary>
    /// En son Event ID 100 kaydındaki <c>BootTime</c> (ms). Kanal yalnızca yöneticiler/SYSTEM tarafından okunur; Engine SYSTEM'dir.
    /// DOĞRULA: Kanal kapalıysa ya da hızlı başlatma (Fast Startup) sonrası kayıt yazılmıyorsa değer eski kalır; UI tarihi gösterir.
    /// </summary>
    public int? LastBootMs()
    {
        var query = EvtQuery(0, BootLog, BootQuery, EvtQueryChannelPath | EvtQueryReverseDirection);
        if (query == 0)
        {
            return null;
        }

        try
        {
            var events = new nint[1];
            if (!EvtNext(query, 1, events, 1000, 0, out var returned) || returned == 0)
            {
                return null;
            }

            try
            {
                return Render(events[0]) is { } xml ? ParseBootTimeMs(xml) : null;
            }
            finally
            {
                EvtClose(events[0]);
            }
        }
        finally
        {
            EvtClose(query);
        }
    }

    /// <summary>Olay XML'indeki <c>Data Name='BootTime'</c> değeri; yoksa ya da anlamsızsa <c>null</c>.</summary>
    internal static int? ParseBootTimeMs(string xml)
    {
        try
        {
            var value = XDocument.Parse(xml).Descendants()
                .FirstOrDefault(static e => e.Name.LocalName == "Data" && (string?)e.Attribute("Name") == "BootTime")?.Value;
            return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var ms) && ms > 0 ? ms : null;
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    private static unsafe string? Render(nint handle)
    {
        EvtRender(0, handle, EvtRenderEventXml, 0, null, out var used, out _);
        if (used <= 0 || used > 1024 * 1024)
        {
            return null;
        }

        var buffer = new char[(used / sizeof(char)) + 1];
        fixed (char* pointer = buffer)
        {
            return EvtRender(0, handle, EvtRenderEventXml, buffer.Length * sizeof(char), pointer, out used, out _)
                ? new string(pointer, 0, Math.Max(0, (used / sizeof(char)) - 1))
                : null;
        }
    }

    private static PerformanceInformation? PerformanceInfo()
    {
        var info = new PerformanceInformation { Size = (uint)Marshal.SizeOf<PerformanceInformation>() };
        return GetPerformanceInfo(ref info, info.Size) ? info : null;
    }

    private const uint EvtQueryChannelPath = 0x1;
    private const uint EvtQueryReverseDirection = 0x200;
    private const uint EvtRenderEventXml = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct PerformanceInformation
    {
        public uint Size;
        public nuint CommitTotal;
        public nuint CommitLimit;
        public nuint CommitPeak;
        public nuint PhysicalTotal;
        public nuint PhysicalAvailable;
        public nuint SystemCache;
        public nuint KernelTotal;
        public nuint KernelPaged;
        public nuint KernelNonpaged;
        public nuint PageSize;
        public uint HandleCount;
        public uint ProcessCount;
        public uint ThreadCount;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "K32GetPerformanceInfo")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetPerformanceInfo(ref PerformanceInformation info, uint size);

    [LibraryImport("wevtapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint EvtQuery(nint session, string path, string query, uint flags);

    [LibraryImport("wevtapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EvtNext(nint resultSet, int eventsSize, [Out] nint[] events, int timeout, int flags, out int returned);

    [LibraryImport("wevtapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EvtRender(nint context, nint fragment, uint flags, int bufferSize, char* buffer, out int bufferUsed, out int propertyCount);

    [LibraryImport("wevtapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EvtClose(nint handle);
}
