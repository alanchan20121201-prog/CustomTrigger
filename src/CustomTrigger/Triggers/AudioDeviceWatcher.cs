using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using CustomTrigger.Execution;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;

namespace CustomTrigger.Triggers;

public sealed class AudioDeviceWatcher : IDisposable
{
    private readonly Func<IReadOnlyList<Rule>> _rulesProvider;
    private readonly TriggerRouter _router;
    private readonly TriggerStateStore _stateStore;
    private IMMDeviceEnumerator? _enumerator;
    private AudioNotificationClient? _client;
    private string? _lastDeviceId;
    private bool _started;

    public AudioDeviceWatcher(Func<IReadOnlyList<Rule>> rulesProvider, TriggerRouter router,
        TriggerStateStore stateStore)
    {
        _rulesProvider = rulesProvider;
        _router = router;
        _stateStore = stateStore;
    }

    public void Start()
    {
        if (_started)
        {
            return;
        }
        _started = true;
        try
        {
            Guid classId = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
            _enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(
                Type.GetTypeFromCLSID(classId)!)!;
            _lastDeviceId = GetDefaultDeviceId();
            _client = new AudioNotificationClient(this);
            int result = _enumerator.RegisterEndpointNotificationCallback(_client);
            if (result != 0)
            {
                throw new COMException("RegisterEndpointNotificationCallback failed.", result);
            }
            foreach (Rule rule in AudioRules())
            {
                _stateStore.Update(rule.Id, state => state.LastAudioDeviceId = _lastDeviceId);
            }
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException
                                              or NotSupportedException)
        {
            _ = DispatchUnsupportedAsync();
        }
    }

    public void Dispose()
    {
        try
        {
            if (_enumerator is not null && _client is not null)
            {
                _enumerator.UnregisterEndpointNotificationCallback(_client);
            }
        }
        catch (COMException)
        {
        }
        _client = null;
        if (_enumerator is not null && Marshal.IsComObject(_enumerator))
        {
            Marshal.FinalReleaseComObject(_enumerator);
        }
        _enumerator = null;
    }

    private async void OnDefaultDeviceChanged(int flow, int role, string? deviceId)
    {
        if (flow != 0 || role != 0)
        {
            return;
        }
        string? current = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
        string? previous = _lastDeviceId;
        if (string.Equals(previous, current, StringComparison.Ordinal))
        {
            return;
        }
        _lastDeviceId = current;
        foreach (Rule rule in AudioRules())
        {
            if (previous is not null)
            {
                await _router.DispatchAsync(new TriggerEvent
                {
                    TriggerType = RuleTypes.AudioDevice,
                    Source = RuleTypes.AudioDevice,
                    DeduplicationKey = $"{rule.Id}|disconnect|{previous}",
                    TargetRuleId = rule.Id,
                    Data = new JsonObject
                    {
                        ["transition"] = "disconnect",
                        ["deviceId"] = previous,
                        ["deviceName"] = ResolveDeviceName(previous),
                        ["available"] = true,
                        ["pairedTransition"] = true
                    }
                }).ConfigureAwait(false);
            }
            if (current is not null)
            {
                await _router.DispatchAsync(new TriggerEvent
                {
                    TriggerType = RuleTypes.AudioDevice,
                    Source = RuleTypes.AudioDevice,
                    DeduplicationKey = $"{rule.Id}|connect|{current}",
                    TargetRuleId = rule.Id,
                    Data = new JsonObject
                    {
                        ["transition"] = "connect",
                        ["deviceId"] = current,
                        ["deviceName"] = ResolveDeviceName(current),
                        ["available"] = true,
                        ["pairedTransition"] = true
                    }
                }).ConfigureAwait(false);
            }
        }
    }

    private async Task DispatchUnsupportedAsync()
    {
        foreach (Rule rule in AudioRules())
        {
            await _router.DispatchAsync(new TriggerEvent
            {
                TriggerType = RuleTypes.AudioDevice,
                Source = RuleTypes.AudioDevice,
                DeduplicationKey = $"{rule.Id}|device_unsupported|{DateTimeOffset.UtcNow:O}",
                TargetRuleId = rule.Id,
                IsSkipped = true,
                SkipReason = "device_unsupported",
                Data = new JsonObject
                {
                    ["transition"] = "connect",
                    ["available"] = false
                }
            }).ConfigureAwait(false);
        }
    }

    /// <summary>Friendly name is captured with the event; resume must not query a later device.</summary>
    private string ResolveDeviceName(string? deviceId)
    {
        if (_enumerator is null || string.IsNullOrWhiteSpace(deviceId))
        {
            return "";
        }
        IMMDevice? device = null;
        IPropertyStore? store = null;
        try
        {
            if (_enumerator.GetDevice(deviceId, out device) != 0 || device is null)
            {
                return "";
            }
            if (device.OpenPropertyStore(0, out store) != 0 || store is null)
            {
                return "";
            }
            PROPERTYKEY key = new()
            {
                FormatId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
                PropertyId = 14
            };
            if (store.GetValue(ref key, out PROPVARIANT value) != 0)
            {
                return "";
            }
            try
            {
                return value.VariantType == 31 && value.PointerValue != IntPtr.Zero
                    ? Marshal.PtrToStringUni(value.PointerValue) ?? ""
                    : "";
            }
            finally
            {
                _ = PropVariantClear(ref value);
            }
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException
                                              or NotSupportedException)
        {
            return "";
        }
        finally
        {
            if (store is not null && Marshal.IsComObject(store))
            {
                Marshal.ReleaseComObject(store);
            }
            if (device is not null && Marshal.IsComObject(device))
            {
                Marshal.ReleaseComObject(device);
            }
        }
    }

    private string? GetDefaultDeviceId()
    {
        IMMDevice? device = null;
        try
        {
            int result = _enumerator!.GetDefaultAudioEndpoint(0, 0, out device);
            return result == 0 && device is not null && device.GetId(out string id) == 0 ? id : null;
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            if (device is not null && Marshal.IsComObject(device))
            {
                Marshal.ReleaseComObject(device);
            }
        }
    }

    private IEnumerable<Rule> AudioRules() => _rulesProvider().Where(rule =>
        rule.Enabled && rule.Trigger.Type == RuleTypes.AudioDevice);

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? endpoint);
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice? device);
        int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid interfaceId, uint classContext, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        int OpenPropertyStore(uint access, out IPropertyStore? properties);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        int GetState(out uint state);
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        int GetCount(out uint count);
        int GetAt(uint index, out PROPERTYKEY key);
        int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        int Commit();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid FormatId;
        public int PropertyId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort VariantType;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public IntPtr PointerValue;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT value);

    [ComImport]
    [Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMNotificationClient
    {
        void OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, uint newState);
        void OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        void OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        void OnDefaultDeviceChanged(int flow, int role,
            [MarshalAs(UnmanagedType.LPWStr)] string? defaultDeviceId);
        void OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId,
            IntPtr propertyKey);
    }

    [ComVisible(true)]
    private sealed class AudioNotificationClient(AudioDeviceWatcher owner) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string deviceId, uint newState) { }
        public void OnDeviceAdded(string deviceId) { }
        public void OnDeviceRemoved(string deviceId) { }
        public void OnDefaultDeviceChanged(int flow, int role, string? defaultDeviceId) =>
            owner.OnDefaultDeviceChanged(flow, role, defaultDeviceId);
        public void OnPropertyValueChanged(string deviceId, IntPtr propertyKey) { }
    }
}
