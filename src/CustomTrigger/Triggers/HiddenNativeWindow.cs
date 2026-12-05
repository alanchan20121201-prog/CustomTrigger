using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace CustomTrigger.Triggers;

internal sealed class HiddenNativeWindow : IDisposable
{
    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsExToolWindow = 0x00000080;
    private HwndSource? _source;

    public IntPtr Handle => _source?.Handle ?? IntPtr.Zero;

    public event EventHandler<NativeMessageEventArgs>? MessageReceived;

    public void Start()
    {
        if (_source is not null)
        {
            return;
        }

        HwndSourceParameters parameters = new("CustomTrigger.NativeMessageWindow")
        {
            WindowStyle = WsPopup,
            ExtendedWindowStyle = WsExToolWindow,
            Width = 0,
            Height = 0,
            ParentWindow = IntPtr.Zero
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public void Dispose()
    {
        if (_source is null)
        {
            return;
        }
        _source.RemoveHook(WndProc);
        _source.Dispose();
        _source = null;
    }

    private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        MessageReceived?.Invoke(this, new NativeMessageEventArgs(message, wParam, lParam));
        return IntPtr.Zero;
    }
}

internal sealed record NativeMessageEventArgs(int Message, IntPtr WParam, IntPtr LParam);
