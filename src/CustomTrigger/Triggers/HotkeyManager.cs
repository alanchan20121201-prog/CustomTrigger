using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using CustomTrigger.Execution;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger.Triggers;

public sealed record HotkeyConflict(string RuleId, string RuleName, string Combination);

public sealed class HotkeyManager : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int FirstHotkeyId = 0x4000;
    private const int ProbeHotkeyId = 0x7FF0;
    private readonly TriggerRouter _router;
    private readonly HiddenNativeWindow _window = new();
    private readonly Dictionary<int, (string RuleId, string Combination)> _registered = [];
    private bool _started;

    public HotkeyManager(TriggerRouter router)
    {
        _router = router;
    }

    public event EventHandler<HotkeyConflict>? ConflictDetected;
    internal int RegisteredCount => _registered.Count;

    public void Start()
    {
        if (_started)
        {
            return;
        }
        _started = true;
        _window.Start();
        _window.MessageReceived += OnMessage;
    }

    public void Dispose()
    {
        UnregisterAll();
        _window.MessageReceived -= OnMessage;
        _window.Dispose();
    }

    public void SyncRules(IReadOnlyList<Rule> rules)
    {
        if (!_started)
        {
            return;
        }
        UnregisterAll();
        int id = FirstHotkeyId;
        foreach (Rule rule in rules.Where(rule =>
                     rule.Enabled && rule.Trigger.Type == RuleTypes.Hotkey))
        {
            string combination = PrivacyMasker.GetString(rule.Trigger.Params, "combination");
            if (!HotkeyGesture.TryParse(combination, out HotkeyGesture? gesture, out _) || gesture is null)
            {
                ConflictDetected?.Invoke(this, new HotkeyConflict(rule.Id, rule.Name, combination));
                continue;
            }

            if (!RegisterHotKey(_window.Handle, id, (uint)gesture.Modifiers, gesture.VirtualKey))
            {
                ConflictDetected?.Invoke(this, new HotkeyConflict(rule.Id, rule.Name, gesture.Canonical));
                continue;
            }

            _registered[id] = (rule.Id, gesture.Canonical);
            id++;
        }
    }

    public bool CanRegister(string combination, string? excludeRuleId = null)
    {
        if (!HotkeyGesture.TryParse(combination, out HotkeyGesture? gesture, out _) || gesture is null)
        {
            return false;
        }
        if (_registered.Values.Any(entry =>
                !string.Equals(entry.RuleId, excludeRuleId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(entry.Combination, gesture.Canonical, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        int? excludedId = _registered.FirstOrDefault(entry =>
            string.Equals(entry.Value.RuleId, excludeRuleId, StringComparison.OrdinalIgnoreCase)).Key;
        if (excludedId == 0)
        {
            excludedId = null;
        }

        try
        {
            if (excludedId.HasValue)
            {
                UnregisterHotKey(_window.Handle, excludedId.Value);
            }
            bool available = RegisterHotKey(_window.Handle, ProbeHotkeyId, (uint)gesture.Modifiers,
                gesture.VirtualKey);
            if (available)
            {
                UnregisterHotKey(_window.Handle, ProbeHotkeyId);
            }
            return available;
        }
        finally
        {
            if (excludedId.HasValue && _registered.Remove(excludedId.Value, out var entry))
            {
                HotkeyGesture.TryParse(entry.Combination, out HotkeyGesture? oldGesture, out _);
                if (oldGesture is not null)
                {
                    RegisterHotKey(_window.Handle, excludedId.Value, (uint)oldGesture.Modifiers,
                        oldGesture.VirtualKey);
                }
            }
        }
    }

    private void OnMessage(object? sender, NativeMessageEventArgs args)
    {
        if (args.Message != WmHotkey || !_registered.TryGetValue(args.WParam.ToInt32(), out var entry))
        {
            return;
        }

        _ = _router.DispatchAsync(new TriggerEvent
        {
            TriggerType = RuleTypes.Hotkey,
            Source = "hotkey",
            DeduplicationKey = entry.Combination,
            Data = new JsonObject { ["combination"] = entry.Combination }
        });
    }

    private void UnregisterAll()
    {
        if (_window.Handle == IntPtr.Zero)
        {
            return;
        }
        foreach (int id in _registered.Keys)
        {
            UnregisterHotKey(_window.Handle, id);
        }
        _registered.Clear();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
