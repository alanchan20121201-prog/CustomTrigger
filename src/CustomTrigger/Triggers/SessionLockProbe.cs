using System.ComponentModel;
using System.Runtime.InteropServices;

namespace CustomTrigger.Triggers;

internal readonly record struct DesktopOpenObservation(IntPtr Handle, int ErrorCode);

internal readonly record struct SessionLockObservation(
    string State,
    string RawResult,
    IntPtr DesktopHandle,
    int ErrorCode,
    bool CloseSucceeded);

internal sealed class SessionLockProbe
{
    private const int ErrorAccessDenied = 5;
    private const uint DesktopReadObjects = 0x0001;

    private readonly Func<DesktopOpenObservation> _openInputDesktop;
    private readonly Func<IntPtr, bool> _closeDesktop;

    public SessionLockProbe()
        : this(OpenInputDesktopNative, CloseDesktopNative)
    {
    }

    internal SessionLockProbe(Func<DesktopOpenObservation> openInputDesktop,
        Func<IntPtr, bool> closeDesktop)
    {
        _openInputDesktop = openInputDesktop;
        _closeDesktop = closeDesktop;
    }

    public SessionLockObservation Probe()
    {
        DesktopOpenObservation opened = _openInputDesktop();
        if (opened.Handle != IntPtr.Zero)
        {
            bool closed = _closeDesktop(opened.Handle);
            return new SessionLockObservation(
                "unlocked",
                $"OpenInputDesktop=0x{opened.Handle.ToInt64():X16}; GetLastError={opened.ErrorCode}; " +
                $"CloseDesktop={(closed ? "true" : "false")}",
                opened.Handle,
                opened.ErrorCode,
                closed);
        }

        string state = opened.ErrorCode == ErrorAccessDenied ? "locked" : "unknown";
        string errorName = opened.ErrorCode == ErrorAccessDenied
            ? "ERROR_ACCESS_DENIED"
            : new Win32Exception(opened.ErrorCode).Message;
        return new SessionLockObservation(
            state,
            $"OpenInputDesktop=0x0000000000000000; GetLastError={opened.ErrorCode} ({errorName})",
            opened.Handle,
            opened.ErrorCode,
            CloseSucceeded: false);
    }

    private static DesktopOpenObservation OpenInputDesktopNative()
    {
        Marshal.SetLastPInvokeError(0);
        IntPtr desktop = OpenInputDesktop(0, false, DesktopReadObjects);
        return new DesktopOpenObservation(desktop, Marshal.GetLastPInvokeError());
    }

    private static bool CloseDesktopNative(IntPtr desktop) => CloseDesktop(desktop);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint desiredAccess);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseDesktop(IntPtr desktop);
}
