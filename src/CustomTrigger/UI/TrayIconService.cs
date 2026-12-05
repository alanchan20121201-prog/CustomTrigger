using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using CustomTrigger.Actions;

namespace CustomTrigger.UI;

public enum TrayState
{
    Running,
    Paused,
    Stopped
}

public sealed class TrayIconService : ITrayNotifier, IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _cancelCurrentItem;
    private readonly ToolStripMenuItem _cancelAllItem;
    private readonly ToolStripMenuItem _exitItem;
    private readonly Icon _runningIcon;
    private readonly Icon _pausedIcon;
    private readonly Icon _stoppedIcon;
    private bool _paused;
    private bool _disposed;

    public TrayIconService()
    {
        _runningIcon = CreateIcon(Color.FromArgb(30, 180, 99), false, false);
        _pausedIcon = CreateIcon(Color.FromArgb(150, 158, 171), true, false);
        _stoppedIcon = CreateIcon(Color.FromArgb(110, 118, 132), false, true);

        ContextMenuStrip menu = new();
        ToolStripMenuItem openItem = new("開啟主視窗");
        openItem.Click += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
        _pauseItem = new ToolStripMenuItem("暫停全部");
        _pauseItem.Click += (_, _) => PauseToggleRequested?.Invoke(this, EventArgs.Empty);
        ToolStripMenuItem unmuteItem = new("取消靜音");
        unmuteItem.Click += (_, _) => UnmuteRequested?.Invoke(this, EventArgs.Empty);
        _cancelCurrentItem = new ToolStripMenuItem("取消本輪") { Enabled = false };
        _cancelCurrentItem.Click += (_, _) => CancelCurrentRequested?.Invoke(this, EventArgs.Empty);
        _cancelAllItem = new ToolStripMenuItem("取消全部本輪") { Enabled = false };
        _cancelAllItem.Click += (_, _) => CancelAllRequested?.Invoke(this, EventArgs.Empty);
        _exitItem = new ToolStripMenuItem("結束");
        _exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.AddRange([openItem, _pauseItem, unmuteItem, _cancelCurrentItem, _cancelAllItem,
            new ToolStripSeparator(), _exitItem]);

        _notifyIcon = new NotifyIcon
        {
            Icon = _runningIcon,
            Text = "CustomTrigger｜執行中",
            ContextMenuStrip = menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? OpenRequested;
    public event EventHandler? PauseToggleRequested;
    public event EventHandler? UnmuteRequested;
    public event EventHandler? CancelCurrentRequested;
    public event EventHandler? CancelAllRequested;
    public event EventHandler? ExitRequested;

    internal void ActivateExitForSmokeTest() => _exitItem.PerformClick();

    internal void ActivateCancelCurrentForSmokeTest()
    {
        if (_cancelCurrentItem.Enabled)
        {
            _cancelCurrentItem.PerformClick();
        }
    }

    internal void ActivateCancelAllForSmokeTest()
    {
        if (_cancelAllItem.Enabled)
        {
            _cancelAllItem.PerformClick();
        }
    }

    internal string CancelCurrentLabel => _cancelCurrentItem.Text ?? "";
    internal string CancelAllLabel => _cancelAllItem.Text ?? "";
    internal bool CancelCurrentEnabled => _cancelCurrentItem.Enabled;
    internal bool CancelAllEnabled => _cancelAllItem.Enabled;

    internal void UpdateActiveRuns(IReadOnlyList<Execution.ActiveRunInfo> runs,
        string? selectedRunId)
    {
        Execution.ActiveRunInfo? selected = selectedRunId is null
            ? runs.FirstOrDefault()
            : runs.FirstOrDefault(run => run.RunId == selectedRunId) ?? runs.FirstOrDefault();
        _cancelCurrentItem.Enabled = selected is not null;
        _cancelCurrentItem.Tag = selected?.RunId;
        _cancelCurrentItem.ToolTipText = selected is null
            ? "目前沒有正在執行的本輪"
            : $"取消本輪：{selected.RuleName}";
        _cancelAllItem.Enabled = runs.Count > 0;
        _cancelAllItem.ToolTipText = runs.Count == 0
            ? "目前沒有正在執行的本輪"
            : $"取消全部 {runs.Count} 輪";
    }

    public void SetPaused(bool paused)
    {
        _paused = paused;
        _pauseItem.Text = paused ? "恢復全部" : "暫停全部";
        _notifyIcon.Text = paused ? "CustomTrigger｜已暫停" : "CustomTrigger｜執行中";
    }

    public void SetState(TrayState state)
    {
        _notifyIcon.Icon = state switch
        {
            TrayState.Running => _runningIcon,
            TrayState.Paused => _pausedIcon,
            _ => _stoppedIcon
        };
        _notifyIcon.Text = state switch
        {
            TrayState.Running => "CustomTrigger｜執行中",
            TrayState.Paused => "CustomTrigger｜已暫停",
            _ => "CustomTrigger｜沒有啟用中的捷徑"
        };
    }

    public void ShowNotification(string title, string body)
    {
        if (_disposed)
        {
            return;
        }
        _notifyIcon.BalloonTipTitle = string.IsNullOrWhiteSpace(title) ? "CustomTrigger" : title;
        _notifyIcon.BalloonTipText = body ?? "";
        _notifyIcon.BalloonTipIcon = ToolTipIcon.Info;
        _notifyIcon.ShowBalloonTip(5000);
    }

    public void ShowMinimizeHint()
    {
        if (_disposed)
        {
            return;
        }
        _notifyIcon.BalloonTipTitle = "CustomTrigger 仍在執行";
        _notifyIcon.BalloonTipText = "視窗已縮到系統匣。要完全停止，請從托盤選單按「結束」。";
        _notifyIcon.ShowBalloonTip(3500);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _runningIcon.Dispose();
        _pausedIcon.Dispose();
        _stoppedIcon.Dispose();
    }

    private static Icon CreateIcon(Color color, bool pauseSlash, bool hollow)
    {
        using Bitmap bitmap = new(32, 32);
        using Graphics graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(Color.Transparent);
        Rectangle outer = new(3, 3, 26, 26);
        using Pen outline = new(color, 3.5f);
        using SolidBrush fill = new(color);
        if (hollow)
        {
            graphics.DrawEllipse(outline, outer);
            graphics.FillEllipse(fill, 12, 12, 8, 8);
        }
        else
        {
            graphics.FillEllipse(fill, outer);
            using SolidBrush bolt = new(Color.White);
            System.Drawing.Point[] points =
            [
                new(18, 7), new(10, 18), new(15, 18), new(13, 25), new(22, 14), new(17, 14)
            ];
            graphics.FillPolygon(bolt, points);
        }

        if (pauseSlash)
        {
            using Pen slash = new(Color.FromArgb(235, 59, 59), 3.5f);
            graphics.DrawLine(slash, 7, 25, 25, 7);
        }

        IntPtr handle = bitmap.GetHicon();
        try
        {
            using Icon temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);
}
