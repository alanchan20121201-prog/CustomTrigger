using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using CustomTrigger.Execution;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger.Triggers;

public sealed class WifiWatcher : IDisposable
{
    private const uint WlanAvailableNetworkConnected = 0x00000001;
    private const uint WlanInterfaceStateConnected = 1;
    private readonly TriggerRouter _router;
    private readonly System.Threading.Timer _timer;
    private readonly SemaphoreSlim _pollGate = new(1, 1);
    private bool? _wasConnected;
    private string _lastSsid = "";
    private bool _started;

    public WifiWatcher(TriggerRouter router)
    {
        _router = router;
        _timer = new Timer(_ => _ = PollAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public string SupportState { get; private set; } = "尚未偵測";
    public bool IsDegraded { get; private set; }
    public string? CurrentSsid { get; private set; }
    public bool IsConnected { get; private set; }
    public event EventHandler? StateChanged;

    public void Start()
    {
        if (_started)
        {
            return;
        }
        _started = true;
        _timer.Change(TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(5));
    }

    public void Dispose()
    {
        _timer.Dispose();
        _pollGate.Dispose();
    }

    private async Task PollAsync()
    {
        if (!await _pollGate.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            WifiSnapshot snapshot = QueryWifi();
            IsConnected = snapshot.Connected;
            CurrentSsid = snapshot.SsidKnown ? snapshot.Ssid : null;
            IsDegraded = snapshot.Connected && !snapshot.SsidKnown;
            SupportState = !snapshot.Connected
                ? "目前未連線 Wi-Fi"
                : snapshot.SsidKnown
                    ? $"已連線：{PrivacyMasker.MaskSsid(snapshot.Ssid)}"
                    : "你的系統不提供 Wi-Fi 名稱，這條捷徑只能偵測連線狀態";
            StateChanged?.Invoke(this, EventArgs.Empty);

            bool isTransition = snapshot.Connected &&
                                (_wasConnected != true ||
                                 !string.Equals(_lastSsid, snapshot.Ssid, StringComparison.OrdinalIgnoreCase));
            _wasConnected = snapshot.Connected;
            _lastSsid = snapshot.Ssid;

            if (isTransition)
            {
                await _router.DispatchAsync(new TriggerEvent
                {
                    TriggerType = RuleTypes.Wifi,
                    Source = snapshot.SsidKnown
                        ? $"wifi:{PrivacyMasker.MaskSsid(snapshot.Ssid)}"
                        : "wifi:<only-connection-state>",
                    DeduplicationKey = snapshot.SsidKnown ? snapshot.Ssid : "connected-without-ssid",
                    Data = new JsonObject
                    {
                        ["ssid"] = snapshot.Ssid,
                        ["ssidKnown"] = snapshot.SsidKnown,
                        ["profileName"] = snapshot.Ssid,
                        ["connected"] = true
                    }
                }).ConfigureAwait(false);
            }
        }
        finally
        {
            _pollGate.Release();
        }
    }

    private static WifiSnapshot QueryWifi()
    {
        uint negotiatedVersion;
        IntPtr clientHandle = IntPtr.Zero;
        IntPtr interfaceListPointer = IntPtr.Zero;
        try
        {
            uint openResult = WlanOpenHandle(2, IntPtr.Zero, out negotiatedVersion, out clientHandle);
            if (openResult != 0)
            {
                return new WifiSnapshot(false, false, "", "wlan_open_failed");
            }

            uint enumResult = WlanEnumInterfaces(clientHandle, IntPtr.Zero, out interfaceListPointer);
            if (enumResult != 0 || interfaceListPointer == IntPtr.Zero)
            {
                return new WifiSnapshot(false, false, "", "wlan_enum_failed");
            }

            int count = Marshal.ReadInt32(interfaceListPointer);
            int structSize = Marshal.SizeOf<WlanInterfaceInfo>();
            for (int index = 0; index < count; index++)
            {
                IntPtr itemPointer = IntPtr.Add(interfaceListPointer, 8 + index * structSize);
                WlanInterfaceInfo info = Marshal.PtrToStructure<WlanInterfaceInfo>(itemPointer);
                if ((int)info.State != WlanInterfaceStateConnected)
                {
                    continue;
                }

                string ssid = QueryConnectedSsid(clientHandle, info.InterfaceGuid);
                return new WifiSnapshot(true, ssid.Length > 0, ssid, "");
            }
            return new WifiSnapshot(false, false, "", "");
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException
                                              or SEHException)
        {
            return new WifiSnapshot(false, false, "", "wlan_unavailable");
        }
        finally
        {
            if (interfaceListPointer != IntPtr.Zero)
            {
                WlanFreeMemory(interfaceListPointer);
            }
            if (clientHandle != IntPtr.Zero)
            {
                WlanCloseHandle(clientHandle, IntPtr.Zero);
            }
        }
    }

    private static string QueryConnectedSsid(IntPtr clientHandle, Guid interfaceGuid)
    {
        IntPtr networkListPointer = IntPtr.Zero;
        try
        {
            uint result = WlanGetAvailableNetworkList(clientHandle, ref interfaceGuid, 0, IntPtr.Zero,
                out networkListPointer);
            if (result != 0 || networkListPointer == IntPtr.Zero)
            {
                return "";
            }

            int count = Marshal.ReadInt32(networkListPointer);
            int itemSize = Marshal.SizeOf<WlanAvailableNetwork>();
            for (int index = 0; index < count; index++)
            {
                IntPtr itemPointer = IntPtr.Add(networkListPointer, 8 + index * itemSize);
                WlanAvailableNetwork network = Marshal.PtrToStructure<WlanAvailableNetwork>(itemPointer);
                if ((network.Flags & WlanAvailableNetworkConnected) == 0 ||
                    network.SsidLength == 0 ||
                    network.Ssid is null)
                {
                    continue;
                }
                int length = Math.Min(network.Ssid.Length, (int)network.SsidLength);
                return Encoding.UTF8.GetString(network.Ssid, 0, length);
            }
            return "";
        }
        finally
        {
            if (networkListPointer != IntPtr.Zero)
            {
                WlanFreeMemory(networkListPointer);
            }
        }
    }

    private sealed record WifiSnapshot(bool Connected, bool SsidKnown, string Ssid, string ErrorCode);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WlanInterfaceInfo
    {
        public Guid InterfaceGuid;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Description;

        public uint State;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanAvailableNetwork
    {
        public uint SsidLength;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] Ssid;

        public uint BssType;
        public uint NumberOfBssids;

        [MarshalAs(UnmanagedType.Bool)]
        public bool NetworkConnectable;

        public uint NotConnectableReason;
        public uint NumberOfPhyTypes;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public uint[] PhyTypes;

        [MarshalAs(UnmanagedType.Bool)]
        public bool MorePhyTypes;

        public uint SignalQuality;

        [MarshalAs(UnmanagedType.Bool)]
        public bool SecurityEnabled;

        public uint DefaultAuthAlgorithm;
        public uint DefaultCipherAlgorithm;
        public uint Flags;
        public uint Reserved;
    }

    [DllImport("wlanapi.dll", SetLastError = true)]
    private static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion,
        out IntPtr clientHandle);

    [DllImport("wlanapi.dll", SetLastError = true)]
    private static extern uint WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);

    [DllImport("wlanapi.dll", SetLastError = true)]
    private static extern uint WlanEnumInterfaces(IntPtr clientHandle, IntPtr reserved,
        out IntPtr interfaceList);

    [DllImport("wlanapi.dll", SetLastError = true)]
    private static extern uint WlanGetAvailableNetworkList(IntPtr clientHandle, ref Guid interfaceGuid,
        uint flags, IntPtr reserved, out IntPtr availableNetworkList);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memory);
}
