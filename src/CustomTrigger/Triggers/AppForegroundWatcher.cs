using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using CustomTrigger.Execution;
using CustomTrigger.Models;

namespace CustomTrigger.Triggers;

public sealed class AppForegroundWatcher : IDisposable
{
    private const uint EventSystemForeground = 0x0003;
    private const uint WineventOutofcontext = 0x0000;
    private const uint WineventSkipownprocess = 0x0002;
    private readonly TriggerRouter _router;
    private readonly WinEventDelegate _callback;
    private readonly System.Threading.Timer _fallbackTimer;
    private IntPtr _hook;
    private string _lastForeground = "";
    private bool _started;

    public AppForegroundWatcher(TriggerRouter router)
    {
        _router = router;
        _callback = OnForegroundChanged;
        _fallbackTimer = new Timer(_ => PollForeground(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public void Start()
    {
        if (_started)
        {
            return;
        }
        _started = true;
        _lastForeground = GetForegroundExecutableName();
        _hook = SetWinEventHook(EventSystemForeground, EventSystemForeground, IntPtr.Zero, _callback,
            0, 0, WineventOutofcontext | WineventSkipownprocess);
        _fallbackTimer.Change(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    public void Dispose()
    {
        _fallbackTimer.Dispose();
        if (_hook != IntPtr.Zero)
        {
            UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }
    }

    private void OnForegroundChanged(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild,
        uint eventThread, uint eventTime)
    {
        _ = HandleForegroundAsync();
    }

    private void PollForeground()
    {
        _ = HandleForegroundAsync();
    }

    private async Task HandleForegroundAsync()
    {
        string executable = GetForegroundExecutableName();
        if (string.IsNullOrWhiteSpace(executable) ||
            string.Equals(executable, _lastForeground, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _lastForeground = executable;
        if (string.Equals(executable, Path.GetFileName(Environment.ProcessPath),
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await _router.DispatchAsync(new TriggerEvent
        {
            TriggerType = RuleTypes.App,
            Source = $"app:{executable}",
            DeduplicationKey = executable,
            Data = new JsonObject { ["exeName"] = executable }
        }).ConfigureAwait(false);
    }

    private static string GetForegroundExecutableName()
    {
        try
        {
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero)
            {
                return "";
            }
            GetWindowThreadProcessId(window, out uint processId);
            if (processId == 0 || processId == Environment.ProcessId)
            {
                return "";
            }
            using Process process = Process.GetProcessById((int)processId);
            string? executable = process.MainModule?.FileName;
            return string.IsNullOrWhiteSpace(executable)
                ? $"{process.ProcessName}.exe"
                : Path.GetFileName(executable);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
                                              or System.ComponentModel.Win32Exception)
        {
            return "";
        }
    }

    private delegate void WinEventDelegate(IntPtr hook, uint eventType, IntPtr hwnd, int idObject,
        int idChild, uint eventThread, uint eventTime);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module,
        WinEventDelegate callback, uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}
