using System.Globalization;
using System.Text.Json.Nodes;

namespace CustomTrigger.Models;

public enum TriggerOutputKind
{
    Text,
    Number,
    Bool
}

/// <summary>
/// v1.3 trigger output metadata (V1.3-PLAN §3.1). One descriptor per value the
/// rule may reference as <c>{"trigger":"usb.driveLetter"}</c>.
/// <paramref name="AvailabilityFlag"/> names a companion boolean that tells
/// whether the value could actually be read; when it is false, resolving the
/// value fails with an actionable message instead of silently using a fake value.
/// </summary>
public sealed record TriggerOutputDescriptor(
    string Name,
    string Label,
    TriggerOutputKind Kind,
    string? AvailabilityFlag = null,
    bool Sensitive = false);

public static class TriggerOutputCatalog
{
    private static readonly IReadOnlyDictionary<string, TriggerOutputDescriptor[]> ByTrigger =
        new Dictionary<string, TriggerOutputDescriptor[]>(StringComparer.Ordinal)
        {
            [RuleTypes.Usb] =
            [
                new("driveLetter", "磁碟代號", TriggerOutputKind.Text),
                new("label", "磁碟標籤", TriggerOutputKind.Text, Sensitive: true),
                new("hasLabel", "有標籤", TriggerOutputKind.Bool)
            ],
            [RuleTypes.Wifi] =
            [
                new("ssid", "Wi-Fi 名稱", TriggerOutputKind.Text, "available", Sensitive: true),
                new("profileName", "設定檔名稱", TriggerOutputKind.Text, "available", Sensitive: true),
                new("connected", "已連線", TriggerOutputKind.Bool),
                new("available", "可取得名稱", TriggerOutputKind.Bool)
            ],
            [RuleTypes.App] =
            [
                new("processName", "程式名稱", TriggerOutputKind.Text),
                new("windowTitle", "視窗標題", TriggerOutputKind.Text, Sensitive: true),
                new("executablePath", "程式路徑", TriggerOutputKind.Text, "hasPath", Sensitive: true),
                new("hasPath", "可取得路徑", TriggerOutputKind.Bool)
            ],
            [RuleTypes.ProcessStart] =
            [
                new("processName", "程式名稱", TriggerOutputKind.Text),
                new("pid", "行程編號", TriggerOutputKind.Number, "hasPid"),
                new("event", "事件", TriggerOutputKind.Text),
                new("hasPid", "有行程編號", TriggerOutputKind.Bool)
            ],
            [RuleTypes.ProcessStop] =
            [
                new("processName", "程式名稱", TriggerOutputKind.Text),
                new("pid", "行程編號", TriggerOutputKind.Number, "hasPid"),
                new("event", "事件", TriggerOutputKind.Text),
                new("hasPid", "有行程編號", TriggerOutputKind.Bool)
            ],
            [RuleTypes.FolderChange] =
            [
                new("path", "變動路徑", TriggerOutputKind.Text, Sensitive: true),
                new("changeType", "變動類型", TriggerOutputKind.Text),
                new("oldPath", "原名稱", TriggerOutputKind.Text, Sensitive: true)
            ],
            [RuleTypes.PowerSource] =
            [
                new("source", "電源來源", TriggerOutputKind.Text),
                new("percent", "電量百分比", TriggerOutputKind.Number, "hasPercent"),
                new("hasPercent", "有電量", TriggerOutputKind.Bool)
            ],
            [RuleTypes.AudioDevice] =
            [
                new("deviceName", "裝置名稱", TriggerOutputKind.Text, "available", Sensitive: true),
                new("deviceId", "裝置識別碼", TriggerOutputKind.Text, "available", Sensitive: true),
                new("event", "事件", TriggerOutputKind.Text),
                new("available", "可取得裝置", TriggerOutputKind.Bool)
            ],
            [RuleTypes.SessionLock] =
            [
                new("state", "狀態", TriggerOutputKind.Text, "available"),
                new("available", "狀態可用", TriggerOutputKind.Bool)
            ],
            [RuleTypes.Time] =
            [
                new("scheduledAt", "排定時間", TriggerOutputKind.Text),
                new("firedAt", "實際觸發", TriggerOutputKind.Text),
                new("lateSeconds", "延遲秒數", TriggerOutputKind.Number)
            ],
            [RuleTypes.Idle] =
            [
                new("idleSeconds", "閒置秒數", TriggerOutputKind.Number),
                new("thresholdSeconds", "門檻秒數", TriggerOutputKind.Number)
            ],
            [RuleTypes.Boot] =
            [
                new("bootAt", "開機時間", TriggerOutputKind.Text)
            ],
            [RuleTypes.Hotkey] = []
        };

    public static IReadOnlyList<TriggerOutputDescriptor> For(string triggerType) =>
        ByTrigger.TryGetValue(triggerType, out TriggerOutputDescriptor[]? descriptors)
            ? descriptors
            : [];

    public static TriggerOutputDescriptor? Find(string triggerType, string name) =>
        For(triggerType).FirstOrDefault(descriptor =>
            string.Equals(descriptor.Name, name, StringComparison.Ordinal));

    public static string PrefixFor(string triggerType) => triggerType switch
    {
        RuleTypes.Usb => "usb",
        RuleTypes.Wifi => "wifi",
        RuleTypes.App => "app",
        RuleTypes.ProcessStart or RuleTypes.ProcessStop => "process",
        RuleTypes.FolderChange => "folder",
        RuleTypes.PowerSource => "power",
        RuleTypes.AudioDevice => "audio",
        RuleTypes.SessionLock => "session",
        RuleTypes.Time => "time",
        RuleTypes.Idle => "idle",
        RuleTypes.Boot => "boot",
        _ => ""
    };

    public static string DisplayNameFor(string triggerType) => PrefixFor(triggerType) switch
    {
        "usb" => "USB",
        "wifi" => "Wi-Fi",
        "app" => "前景程式",
        "process" => "程式啟動／結束",
        "folder" => "資料夾變動",
        "power" => "電源",
        "audio" => "音訊裝置",
        "session" => "鎖屏／解鎖",
        "time" => "時間",
        "idle" => "閒置",
        "boot" => "開機",
        _ => triggerType
    };

    public static bool TrySplit(string reference, out string prefix, out string name)
    {
        prefix = "";
        name = "";
        int dot = reference.IndexOf('.');
        if (dot <= 0 || dot == reference.Length - 1 ||
            reference.IndexOf('.', dot + 1) >= 0)
        {
            return false;
        }
        prefix = reference[..dot];
        name = reference[(dot + 1)..];
        return prefix.Length > 0 && name.Length > 0;
    }
}

/// <summary>
/// Builds the immutable value snapshot at trigger time (V1.3-PLAN §3.3). The
/// watchers already resolve volatile OS state when they emit the event, so the
/// snapshot only maps those fields; it never re-queries the system later.
/// </summary>
public static class TriggerOutputSnapshot
{
    public const int MaximumBytes = 8 * 1024;
    private const int MaximumTextLength = 1024;

    public static JsonObject Capture(TriggerEvent triggerEvent, Rule rule)
    {
        string triggerType = rule.Trigger.Type;
        JsonObject outputs = new();
        foreach (TriggerOutputDescriptor descriptor in TriggerOutputCatalog.For(triggerType))
        {
            outputs[descriptor.Name] = DefaultFor(descriptor.Kind);
        }
        if (outputs.Count == 0)
        {
            return outputs;
        }

        JsonObject data = triggerEvent.Data;
        switch (triggerType)
        {
            case RuleTypes.Usb:
            {
                string label = ReadString(data, "volumeLabel");
                string driveLetter = ReadString(data, "driveLetter");
                outputs["driveLetter"] = driveLetter.Length == 0
                    ? ""
                    : driveLetter.EndsWith(':') ? driveLetter : driveLetter + ":";
                outputs["label"] = label;
                outputs["hasLabel"] = label.Length > 0;
                break;
            }
            case RuleTypes.Wifi:
            {
                string ssid = ReadString(data, "ssid");
                bool available = ReadBool(data, "ssidKnown", ssid.Length > 0);
                outputs["ssid"] = ssid;
                string profile = ReadString(data, "profileName");
                outputs["profileName"] = profile.Length == 0 ? ssid : profile;
                outputs["connected"] = ReadBool(data, "connected", true);
                outputs["available"] = available;
                break;
            }
            case RuleTypes.App:
            {
                string executablePath = ReadString(data, "executablePath");
                outputs["processName"] = ReadString(data, "processName",
                    ReadString(data, "exeName"));
                outputs["windowTitle"] = ReadString(data, "windowTitle");
                outputs["executablePath"] = executablePath;
                outputs["hasPath"] = ReadBool(data, "hasPath", executablePath.Length > 0);
                break;
            }
            case RuleTypes.ProcessStart:
            case RuleTypes.ProcessStop:
            {
                bool hasPid = data["pid"] is not null;
                outputs["processName"] = ReadString(data, "processName");
                outputs["pid"] = data["pid"]?.DeepClone() ?? JsonValue.Create(0);
                outputs["event"] = triggerType == RuleTypes.ProcessStart ? "start" : "stop";
                outputs["hasPid"] = hasPid;
                break;
            }
            case RuleTypes.FolderChange:
            {
                string changedPath = ReadString(data, "changedPath");
                outputs["path"] = changedPath.Length == 0 ? ReadString(data, "path") : changedPath;
                string change = ReadString(data, "event");
                outputs["changeType"] = change == "changed" ? "modified" : change;
                outputs["oldPath"] = ReadString(data, "oldPath");
                break;
            }
            case RuleTypes.PowerSource:
            {
                outputs["source"] = ReadString(data, "source");
                bool hasPercent = ReadBool(data, "hasPercent", data["percent"] is not null);
                outputs["percent"] = hasPercent
                    ? data["percent"]?.DeepClone() ?? JsonValue.Create(0)
                    : JsonValue.Create(0);
                outputs["hasPercent"] = hasPercent;
                break;
            }
            case RuleTypes.AudioDevice:
            {
                bool available = ReadBool(data, "available",
                    ReadString(data, "deviceId").Length > 0);
                outputs["deviceName"] = ReadString(data, "deviceName");
                outputs["deviceId"] = ReadString(data, "deviceId");
                outputs["event"] = ReadString(data, "transition") switch
                {
                    "connect" => "connected",
                    "disconnect" => "disconnected",
                    "default" => "defaultChanged",
                    var other => other
                };
                outputs["available"] = available;
                break;
            }
            case RuleTypes.SessionLock:
            {
                string state = ReadString(data, "state");
                outputs["state"] = state.Length == 0 ? "unknown" : state;
                outputs["available"] = ReadBool(data, "available",
                    state is "locked" or "unlocked");
                break;
            }
            case RuleTypes.Time:
            {
                string scheduledAt = triggerEvent.ScheduledAt ?? "";
                DateTimeOffset firedAt = triggerEvent.DiscoveredAt ?? DateTimeOffset.Now;
                outputs["scheduledAt"] = scheduledAt;
                outputs["firedAt"] = firedAt.ToString("O", CultureInfo.InvariantCulture);
                double lateSeconds = 0;
                if (DateTimeOffset.TryParse(scheduledAt, CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out DateTimeOffset scheduled))
                {
                    lateSeconds = Math.Max(0, (firedAt - scheduled).TotalSeconds);
                }
                outputs["lateSeconds"] = JsonValue.Create(Math.Floor(lateSeconds));
                break;
            }
            case RuleTypes.Idle:
            {
                double idleSeconds = ReadNumber(data, "idleSeconds", 0);
                double thresholdMinutes = ReadNumber(data, "thresholdMinutes",
                    ReadNumber(rule.Trigger.Params, "thresholdMinutes", 10));
                outputs["idleSeconds"] = JsonValue.Create(idleSeconds);
                outputs["thresholdSeconds"] = JsonValue.Create(
                    Math.Max(0, Math.Floor(thresholdMinutes * 60)));
                break;
            }
            case RuleTypes.Boot:
            {
                string bootAt = ReadString(data, "bootAt");
                if (bootAt.Length == 0)
                {
                    bootAt = DateTimeOffset.Now
                        .AddMilliseconds(-Environment.TickCount64)
                        .ToString("O", CultureInfo.InvariantCulture);
                }
                outputs["bootAt"] = bootAt;
                break;
            }
        }
        return Cap(outputs);
    }

    /// <summary>V1.3-PLAN §3.3: keep a checkpoint snapshot under 8 KB.</summary>
    private static JsonObject Cap(JsonObject outputs)
    {
        foreach ((string key, JsonNode? node) in outputs.ToList())
        {
            if (node is JsonValue value && value.TryGetValue(out string? text) &&
                text is { Length: > MaximumTextLength })
            {
                outputs[key] = text[..MaximumTextLength] + "…";
            }
        }
        if (outputs.ToJsonString().Length <= MaximumBytes)
        {
            return outputs;
        }
        // Pathological input: drop the largest text values first, keeping the
        // availability flags so callers still see why a value is missing.
        foreach ((string key, JsonNode? node) in outputs.ToList()
                     .OrderByDescending(pair => pair.Value?.ToJsonString().Length ?? 0))
        {
            if (node is JsonValue value && value.TryGetValue(out string? _))
            {
                outputs[key] = "";
                if (outputs.ToJsonString().Length <= MaximumBytes)
                {
                    break;
                }
            }
        }
        return outputs;
    }

    private static JsonNode DefaultFor(TriggerOutputKind kind) => kind switch
    {
        TriggerOutputKind.Number => JsonValue.Create(0),
        TriggerOutputKind.Bool => JsonValue.Create(false),
        _ => JsonValue.Create("")
    };

    private static string ReadString(JsonObject obj, string key, string fallback = "")
    {
        JsonNode? node = obj[key];
        if (node is null)
        {
            return fallback;
        }
        try
        {
            return node.GetValue<string>() ?? fallback;
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return node.ToString();
        }
    }

    private static bool ReadBool(JsonObject obj, string key, bool fallback)
    {
        JsonNode? node = obj[key];
        if (node is null)
        {
            return fallback;
        }
        try
        {
            return node.GetValue<bool>();
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return bool.TryParse(node.ToString(), out bool parsed) ? parsed : fallback;
        }
    }

    private static double ReadNumber(JsonObject obj, string key, double fallback)
    {
        JsonNode? node = obj[key];
        if (node is null)
        {
            return fallback;
        }
        try
        {
            return node.GetValue<double>();
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return double.TryParse(node.ToString(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out double parsed) ? parsed : fallback;
        }
    }
}
