using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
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
        _lastForeground = QueryForeground().ProcessName;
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
        ForegroundSnapshot snapshot = QueryForeground();
        string executable = snapshot.ProcessName;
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
            Data = new JsonObject
            {
                ["exeName"] = executable,
                ["processName"] = executable,
                ["windowTitle"] = snapshot.WindowTitle,
                ["executablePath"] = snapshot.ExecutablePath,
                ["hasPath"] = snapshot.ExecutablePath.Length > 0
            }
        }).ConfigureAwait(false);
    }

    /// <summary>Capture title and full path now: the checkpoint must never re-query a later window.</summary>
    private static ForegroundSnapshot QueryForeground()
    {
        try
        {
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero)
            {
                return ForegroundSnapshot.Empty;
            }
            GetWindowThreadProcessId(window, out uint processId);
            if (processId == 0 || processId == Environment.ProcessId)
            {
                return ForegroundSnapshot.Empty;
            }
            string title = ReadWindowTitle(window);
            using Process process = Process.GetProcessById((int)processId);
            string processName = process.ProcessName + ".exe";
            string executablePath = "";
            try
            {
                executablePath = process.MainModule?.FileName ?? "";
            }
            catch (Exception exception) when (exception is InvalidOperationException
                                                  or System.ComponentModel.Win32Exception
                                                  or NotSupportedException)
            {
                executablePath = "";
            }
            return new ForegroundSnapshot(processName, title, executablePath);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
                                              or System.ComponentModel.Win32Exception)
        {
            return ForegroundSnapshot.Empty;
        }
    }

    private static string ReadWindowTitle(IntPtr window)
    {
        try
        {
            StringBuilder title = new(512);
            return GetWindowText(window, title, title.Capacity) > 0 ? title.ToString() : "";
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception
                                              or ArgumentException)
        {
            return "";
        }
    }

    private sealed record ForegroundSnapshot(string ProcessName, string WindowTitle,
        string ExecutablePath)
    {
        public static ForegroundSnapshot Empty { get; } = new("", "", "");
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder text, int maximum);
}
