using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CustomTrigger.Models;

public sealed class RulesDocument
{
    public int SchemaVersion { get; set; } = 2;
    public int Version { get; set; } = 2;
    public List<Rule> Rules { get; set; } = [];
}

public sealed class Rule
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "bolt";
    public bool Enabled { get; set; }
    public TriggerDefinition Trigger { get; set; } = new();
    public List<StepDefinition> Steps { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? LastRunAt { get; set; }
    public string? LastResult { get; set; }

    public Rule Clone()
    {
        return new Rule
        {
            Id = Id,
            Name = Name,
            Icon = Icon,
            Enabled = Enabled,
            Trigger = Trigger.Clone(),
            Steps = Steps.Select(step => step.Clone()).ToList(),
            CreatedAt = CreatedAt,
            UpdatedAt = UpdatedAt,
            LastRunAt = LastRunAt,
            LastResult = LastResult
        };
    }
}

public sealed class TriggerDefinition
{
    public string Type { get; set; } = RuleTypes.Usb;
    public JsonObject Params { get; set; } = new();
    public int CooldownSeconds { get; set; } = 30;

    public TriggerDefinition Clone()
    {
        return new TriggerDefinition
        {
            Type = Type,
            Params = (JsonObject?)Params.DeepClone() ?? new JsonObject(),
            CooldownSeconds = CooldownSeconds
        };
    }
}

public sealed class StepDefinition
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = RuleTypes.Notify;
    public JsonObject Params { get; set; } = new();
    public string OnError { get; set; } = OnErrorPolicies.Stop;
    public bool? Confirm { get; set; }

    public StepDefinition Clone()
    {
        return new StepDefinition
        {
            Id = Id,
            Type = Type,
            Params = (JsonObject?)Params.DeepClone() ?? new JsonObject(),
            OnError = OnError,
            Confirm = Confirm
        };
    }
}

public sealed class SettingsModel
{
    public int SchemaVersion { get; set; } = 2;
    public int Version { get; set; } = 2;
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool ConfirmLock { get; set; } = true;
    public bool ConfirmMute { get; set; }
    public string LogLevel { get; set; } = "normal";
    public bool LogTimestamp { get; set; } = true;
    public int LogRetentionDays { get; set; } = 30;
    public int HistoryLimit { get; set; } = 200;

    public SettingsModel Clone() => (SettingsModel)MemberwiseClone();
}

public sealed class StepRunRecord
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public string Result { get; set; } = StepResults.Ok;
    public long DurationMs { get; set; }
    public string? Summary { get; set; }
    public string? ErrorCode { get; set; }
    public string? Error { get; set; }

    [JsonIgnore]
    public bool IsFailure => Result is StepResults.Failed or StepResults.Timeout;
}

public sealed class RunRecord
{
    public DateTimeOffset? Ts { get; set; }
    public string RunId { get; set; } = "";
    public string RuleId { get; set; } = "";
    public string RuleName { get; set; } = "";
    public string Trigger { get; set; } = "";
    public string Source { get; set; } = "";
    public List<StepRunRecord> Steps { get; set; } = [];
    public string Result { get; set; } = RunResults.Ok;
    public int CompletedSteps { get; set; }
    public int TotalSteps { get; set; }
    public bool Late { get; set; }
    public string? SkippedReason { get; set; }
    public string? ShutdownReason { get; set; }
    public string? ScheduledAt { get; set; }
    public string? DiscoveredAt { get; set; }
}

public sealed class TriggerEvent
{
    public string TriggerType { get; init; } = "";
    public string Source { get; init; } = "";
    public string DeduplicationKey { get; init; } = "";
    public JsonObject Data { get; init; } = new();
    public bool IsSkipped { get; init; }
    public string? SkipReason { get; init; }
    public bool Late { get; init; }
    public string? ScheduledAt { get; init; }
    public DateTimeOffset? DiscoveredAt { get; init; }
}

public static class RuleTypes
{
    public const string Usb = "usb";
    public const string Wifi = "wifi";
    public const string Time = "time";
    public const string App = "app";
    public const string Hotkey = "hotkey";

    public const string OpenFolder = "openFolder";
    public const string RunProgram = "runProgram";
    public const string LockScreen = "lockScreen";
    public const string Mute = "mute";
    public const string Notify = "notify";

    public static readonly string[] TriggerTypes = [Usb, Wifi, Time, App, Hotkey];
    public static readonly string[] StepTypes = [OpenFolder, RunProgram, LockScreen, Mute, Notify];
}

public static class OnErrorPolicies
{
    public const string Stop = "stop";
    public const string Continue = "continue";
}

public static class StepResults
{
    public const string Ok = "ok";
    public const string Failed = "failed";
    public const string Timeout = "timeout";
    public const string Skipped = "skipped";
}

public static class RunResults
{
    public const string Ok = "ok";
    public const string Partial = "partial";
    public const string Failed = "failed";
    public const string Skipped = "skipped";
    public const string Missed = "missed";
}

public sealed class ValidationResult
{
    public List<string> Errors { get; } = [];
    public List<string> Warnings { get; } = [];
    public bool IsValid => Errors.Count == 0;

    public void AddError(string message) => Errors.Add(message);
    public void AddWarning(string message) => Warnings.Add(message);
}
