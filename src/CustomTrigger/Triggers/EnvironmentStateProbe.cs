using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CustomTrigger.Triggers;

internal interface IEnvironmentStateProbe
{
    DateTimeOffset Now { get; }
    TimeSpan IdleTime { get; }
    string PowerSource { get; }
    SessionLockObservation ObserveSessionLock();
    string BootId { get; }
}

internal sealed class WindowsEnvironmentStateProbe : IEnvironmentStateProbe
{
    private readonly Func<TimeSpan> _idleTime;
    private readonly SessionLockProbe _sessionLockProbe;

    public WindowsEnvironmentStateProbe() : this(ReadIdleTime, new SessionLockProbe())
    {
    }

    internal WindowsEnvironmentStateProbe(Func<TimeSpan> idleTime, SessionLockProbe sessionLockProbe)
    {
        _idleTime = idleTime;
        _sessionLockProbe = sessionLockProbe;
    }

    public DateTimeOffset Now => DateTimeOffset.Now;

    public TimeSpan IdleTime => _idleTime();

    public string PowerSource =>
        SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online
            ? "ac"
            : "battery";

    public SessionLockObservation ObserveSessionLock() => _sessionLockProbe.Probe();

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

    private static TimeSpan ReadIdleTime()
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

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("kernel32.dll")]
    private static extern ulong GetTickCount64();
}
