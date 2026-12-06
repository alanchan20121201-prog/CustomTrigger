using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CustomTrigger.Triggers;

internal interface IEnvironmentStateProbe
{
    DateTimeOffset Now { get; }
    TimeSpan IdleTime { get; }
    string PowerSource { get; }
    string SessionLockState { get; }
    string BootId { get; }
}

internal sealed class WindowsEnvironmentStateProbe : IEnvironmentStateProbe
{
    private readonly Func<string?> _querySessionLockState;
    private readonly Func<IntPtr> _openInputDesktop;
    private readonly Action<IntPtr> _closeDesktop;

    public WindowsEnvironmentStateProbe()
        : this(QuerySessionLockStateNative, OpenInputDesktopNative, CloseDesktopNative)
    {
    }

    internal WindowsEnvironmentStateProbe(Func<string?> querySessionLockState,
        Func<IntPtr> openInputDesktop, Action<IntPtr> closeDesktop)
    {
        _querySessionLockState = querySessionLockState;
        _openInputDesktop = openInputDesktop;
        _closeDesktop = closeDesktop;
    }

    public DateTimeOffset Now => DateTimeOffset.Now;

    public TimeSpan IdleTime
    {
        get
        {
            LastInputInfo info = new() { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
            if (!GetLastInputInfo(ref info))
            {
                return TimeSpan.Zero;
            }
            ulong tickCount = GetTickCount64();
            uint idleMilliseconds = unchecked((uint)tickCount - info.Time);
            return TimeSpan.FromMilliseconds(idleMilliseconds);
        }
    }

    public string PowerSource =>
        SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online
            ? "ac"
            : "battery";

    public string SessionLockState => DetectSessionLockState();

    public string BootId
    {
        get
        {
            DateTimeOffset boot =
                DateTimeOffset.UtcNow.AddMilliseconds(-(double)GetTickCount64());
            return new DateTimeOffset(boot.Year, boot.Month, boot.Day, boot.Hour,
                boot.Minute, 0, TimeSpan.Zero).ToString("yyyy-MM-ddTHH:mmZ");
        }
    }

    private string DetectSessionLockState()
    {
        string? queried = _querySessionLockState();
        if (string.Equals(queried, "locked", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(queried, "unlocked", StringComparison.OrdinalIgnoreCase))
        {
            return queried!;
        }

        IntPtr desktop = _openInputDesktop();
        if (desktop == IntPtr.Zero)
        {
            return "unknown";
        }
        _closeDesktop(desktop);
        return "unlocked";
    }

    private static string? QuerySessionLockStateNative()
    {
        IntPtr buffer = IntPtr.Zero;
        try
        {
            if (WTSQuerySessionInformationW(IntPtr.Zero, CurrentSession, WtsInfoClass.SessionInfoEx,
                    out buffer, out uint bytesReturned) && buffer != IntPtr.Zero &&
                bytesReturned >= Marshal.SizeOf<WtsInfoEx>())
            {
                WtsInfoEx info = Marshal.PtrToStructure<WtsInfoEx>(buffer);
                if (info.Level == 1)
                {
                    return info.Data.Level1.SessionFlags == WtsSessionState.Locked
                        ? "locked"
                        : "unlocked";
                }
            }
        }
        catch (Exception exception) when (exception is EntryPointNotFoundException or
                                              MarshalDirectiveException)
        {
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                WTSFreeMemory(buffer);
            }
        }
        return null;
    }

    private static IntPtr OpenInputDesktopNative() =>
        OpenInputDesktop(0, false, DesktopReadObjects);

    private static void CloseDesktopNative(IntPtr desktop) => CloseDesktop(desktop);

    private const int CurrentSession = -1;
    private const uint DesktopReadObjects = 0x0001;

    private enum WtsInfoClass
    {
        SessionInfoEx = 25
    }

    private enum WtsSessionState
    {
        Unlocked = 0,
        Locked = 1
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WtsInfoEx
    {
        public uint Level;
        public WtsInfoExLevelData Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WtsInfoExLevelData
    {
        public WtsInfoExLevel1 Level1;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WtsInfoExLevel1
    {
        public uint SessionId;
        public uint SessionState;
        public WtsSessionState SessionFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 33)]
        public string WinStationName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 21)]
        public string DomainName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 21)]
        public string UserName;
        public long LogonTime;
        public long ConnectTime;
        public long DisconnectTime;
        public long LastInputTime;
        public long CurrentTime;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("kernel32.dll")]
    private static extern ulong GetTickCount64();

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQuerySessionInformationW(IntPtr server, int sessionId,
        WtsInfoClass infoClass, out IntPtr buffer, out uint bytesReturned);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint desiredAccess);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseDesktop(IntPtr desktop);
}
