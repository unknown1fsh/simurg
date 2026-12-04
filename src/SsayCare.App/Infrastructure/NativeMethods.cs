using System.Runtime.InteropServices;

namespace SsayCare.App.Infrastructure;

/// <summary>
/// UI sürecinin ihtiyaç duyduğu az sayıdaki Win32 çağrısı. Monitör listesi WinForms <c>Screen</c> ile alınır
/// (PerMonitorV2 süreçte fiziksel piksel döner); burada yalnızca yönetilen karşılığı olmayanlar var.
/// <c>Get/SetWindowLongPtrW</c> yalnızca 64 bit user32'de dışa aktarılır: hedef x64/ARM64 (CLAUDE.md §2).
/// </summary>
internal static partial class NativeMethods
{
    public const int GwlExStyle = -20;
    public const long WsExToolWindow = 0x00000080;
    public const long WsExNoActivate = 0x08000000;
    public const int WmHotKey = 0x0312;
    public const int WmGetMinMaxInfo = 0x0024;

    // MINMAXINFO: ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize (POINT = 2 × int32).
    private const int MinTrackSizeOffset = 3 * 8;
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModNoRepeat = 0x4000;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    /// <summary>QUERY_USER_NOTIFICATION_STATE: tam ekran oyun, sunum ya da "meşgul" durumları.</summary>
    public enum NotificationState
    {
        NotPresent = 1,
        Busy = 2,
        RunningD3DFullScreen = 3,
        PresentationMode = 4,
        AcceptsNotifications = 5,
        QuietTime = 6,
        App = 7,
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    public static void AddExtendedStyle(IntPtr hwnd, long flags)
    {
        var current = GetWindowLongPtrW(hwnd, GwlExStyle).ToInt64();
        SetWindowLongPtrW(hwnd, GwlExStyle, new IntPtr(current | flags));
    }

    /// <summary>Fiziksel piksel konumuna taşır; odak çalmaz, z-sırasını (topmost) bozmaz.</summary>
    public static void MoveWindow(IntPtr hwnd, int x, int y) =>
        SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);

    public static void SetMinimumTrackSize(IntPtr minMaxInfo, int width, int height)
    {
        Marshal.WriteInt32(minMaxInfo, MinTrackSizeOffset, width);
        Marshal.WriteInt32(minMaxInfo, MinTrackSizeOffset + 4, height);
    }

    public static NotificationState QueryNotificationState() =>
        SHQueryUserNotificationState(out var state) == 0 ? (NotificationState)state : NotificationState.AcceptsNotifications;

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial IntPtr GetWindowLongPtrW(IntPtr hwnd, int index);

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial IntPtr SetWindowLongPtrW(IntPtr hwnd, int index, IntPtr value);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint virtualKey);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterHotKey(IntPtr hwnd, int id);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyIcon(IntPtr icon);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetSystemTimes(out long idle, out long kernel, out long user);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int state);
}
