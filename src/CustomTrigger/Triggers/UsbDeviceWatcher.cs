using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using CustomTrigger.Execution;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger.Triggers;

public sealed class UsbDeviceWatcher : IDisposable
{
    private const int WmDeviceChange = 0x0219;
    private const int DbtDeviceArrival = 0x8000;
    private const int DbtDeviceRemovalComplete = 0x8004;
    private const int DbtDevTypVolume = 2;
    private const int DbtDevTypDeviceInterface = 5;
    private static readonly Guid WpdDeviceInterface = new("6AC27878-A6FA-4155-BA85-F98F491D4F33");

    private readonly TriggerRouter _router;
    private readonly HiddenNativeWindow _window = new();
    private readonly object _scheduleLock = new();
    private readonly Dictionary<string, DriveSnapshot> _knownDrives = new(StringComparer.OrdinalIgnoreCase);
    private IntPtr _deviceNotification;
    private CancellationTokenSource? _pendingScan;
    private bool _pendingMtp;

    public UsbDeviceWatcher(TriggerRouter router)
    {
        _router = router;
    }

    public event EventHandler<string>? StatusChanged;

    public void Start()
    {
        SnapshotDrives();
        _window.Start();
        _window.MessageReceived += OnMessage;
        DeviceBroadcastInterface notification = new()
        {
            Size = (uint)Marshal.SizeOf<DeviceBroadcastInterface>(),
            DeviceType = DbtDevTypDeviceInterface,
            Reserved = 0,
            ClassGuid = WpdDeviceInterface
        };
        _deviceNotification = RegisterDeviceNotification(_window.Handle, ref notification,
            DeviceNotifyWindowHandle);
    }

    public void Dispose()
    {
        if (_deviceNotification != IntPtr.Zero)
        {
            UnregisterDeviceNotification(_deviceNotification);
            _deviceNotification = IntPtr.Zero;
        }
        _pendingScan?.Cancel();
        _pendingScan?.Dispose();
        _window.MessageReceived -= OnMessage;
        _window.Dispose();
    }

    private void OnMessage(object? sender, NativeMessageEventArgs args)
    {
        if (args.Message != WmDeviceChange ||
            args.WParam.ToInt32() is not (DbtDeviceArrival or DbtDeviceRemovalComplete) ||
            args.LParam == IntPtr.Zero)
        {
            return;
        }

        int deviceType = Marshal.ReadInt32(args.LParam, 4);
        if (deviceType == DbtDevTypVolume)
        {
            ScheduleVolumeScan();
        }
        else if (deviceType == DbtDevTypDeviceInterface &&
                 Marshal.PtrToStructure<Guid>(IntPtr.Add(args.LParam, 8)) == WpdDeviceInterface)
        {
            ScheduleVolumeScan(hasMtpEvent: true);
        }
    }

    private void ScheduleVolumeScan(bool hasMtpEvent = false)
    {
        lock (_scheduleLock)
        {
            _pendingMtp |= hasMtpEvent;
            _pendingScan?.Cancel();
            _pendingScan?.Dispose();
            _pendingScan = new CancellationTokenSource();
            CancellationToken token = _pendingScan.Token;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(3), token).ConfigureAwait(false);
                    await ScanAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            });
        }
    }

    private async Task ScanAsync(CancellationToken cancellationToken)
    {
        bool sawMtp;
        lock (_scheduleLock)
        {
            sawMtp = _pendingMtp;
            _pendingMtp = false;
        }

        Dictionary<string, DriveSnapshot> current = ReadDrives();
        List<DriveSnapshot> added = current.Values
            .Where(drive => !_knownDrives.ContainsKey(drive.DriveLetter))
            .ToList();
        _knownDrives.Clear();
        foreach ((string key, DriveSnapshot value) in current)
        {
            _knownDrives[key] = value;
        }

        if (added.Count == 0)
        {
            if (sawMtp)
            {
                await _router.DispatchAsync(new TriggerEvent
                {
                    TriggerType = RuleTypes.Usb,
                    Source = "usb:mtp_not_supported",
                    DeduplicationKey = $"mtp|{DateTime.UtcNow.Ticks}",
                    IsSkipped = true,
                    SkipReason = "mtp_not_supported"
                }, cancellationToken).ConfigureAwait(false);
                StatusChanged?.Invoke(this, "偵測到未掛載裝置；MTP／未掛載裝置不支援。");
            }
            return;
        }

        foreach (DriveSnapshot drive in added)
        {
            if (!drive.IsReady)
            {
                await _router.DispatchAsync(new TriggerEvent
                {
                    TriggerType = RuleTypes.Usb,
                    Source = $"usb:{drive.DriveLetter}",
                    DeduplicationKey = $"unreadable|{drive.DriveLetter}|{DateTime.UtcNow.Ticks}",
                    IsSkipped = true,
                    SkipReason = "volume_unreadable"
                }, cancellationToken).ConfigureAwait(false);
                continue;
            }

            await _router.DispatchAsync(new TriggerEvent
            {
                TriggerType = RuleTypes.Usb,
                Source = $"usb:{(string.IsNullOrWhiteSpace(drive.VolumeLabel) ? drive.DriveLetter : drive.VolumeLabel)}",
                DeduplicationKey = $"{drive.DriveLetter}|{drive.DeviceSignature}",
                Data = new JsonObject
                {
                    ["volumeLabel"] = drive.VolumeLabel,
                    ["driveLetter"] = drive.DriveLetter
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        StatusChanged?.Invoke(this, $"偵測到 {added.Count} 個新磁碟區。");
    }

    private void SnapshotDrives()
    {
        _knownDrives.Clear();
        foreach ((string key, DriveSnapshot value) in ReadDrives())
        {
            _knownDrives[key] = value;
        }
    }

    private static Dictionary<string, DriveSnapshot> ReadDrives()
    {
        Dictionary<string, DriveSnapshot> drives = new(StringComparer.OrdinalIgnoreCase);
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is not (DriveType.Removable or DriveType.Fixed))
            {
                continue;
            }
            string letter = drive.Name.TrimEnd('\\');
            bool isReady;
            string label = "";
            try
            {
                isReady = drive.IsReady;
                if (isReady)
                {
                    label = drive.VolumeLabel;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                isReady = false;
            }
            drives[letter] = new DriveSnapshot(letter, label, isReady,
                $"{drive.DriveType}|{label}|{drive.Name}");
        }
        return drives;
    }

    private sealed record DriveSnapshot(string DriveLetter, string VolumeLabel, bool IsReady,
        string DeviceSignature);

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceBroadcastInterface
    {
        public uint Size;
        public int DeviceType;
        public int Reserved;
        public Guid ClassGuid;
    }

    private const int DeviceNotifyWindowHandle = 0;

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr RegisterDeviceNotification(IntPtr recipient, ref DeviceBroadcastInterface filter,
        int flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterDeviceNotification(IntPtr notificationFilter);
}
