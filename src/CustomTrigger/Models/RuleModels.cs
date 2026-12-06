using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CustomTrigger.Models;

public sealed class RulesDocument
{
    public int SchemaVersion { get; set; } = 3;
    public int Version { get; set; } = 3;
    public List<Rule> Rules { get; set; } = [];
}

public sealed class Rule
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "bolt";
    public bool Enabled { get; set; }
    public TriggerDefinition Trigger { get; set; } = new();
    private List<StepDefinition> _blocks = [];

    [JsonPropertyName("blocks")]
    public List<StepDefinition> Blocks
    {
        get => _blocks;
        set => _blocks = value ?? [];
    }

    // Kept as an internal/source compatibility alias while v1.0 callers are migrated.
    [JsonIgnore]
    public List<StepDefinition> Steps
    {
        get => _blocks;
        set => _blocks = value ?? [];
    }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? LastRunAt { get; set; }
    public string? LastResult { get; set; }
    public DateTimeOffset? ExpiredAt { get; set; }

    /// <summary>M4: the rule contains a script block and the owner ticked the consent box.</summary>
    public bool ScriptConsent { get; set; }

    public Rule Clone()
    {
        return new Rule
        {
            Id = Id,
            Name = Name,
            Icon = Icon,
            Enabled = Enabled,
            Trigger = Trigger.Clone(),
            Blocks = Blocks.Select(step => step.Clone()).ToList(),
            CreatedAt = CreatedAt,
            UpdatedAt = UpdatedAt,
            LastRunAt = LastRunAt,
            LastResult = LastResult,
            ExpiredAt = ExpiredAt,
            ScriptConsent = ScriptConsent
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
    public List<StepDefinition> Body { get; set; } = [];
    public List<StepDefinition> Then { get; set; } = [];
    public List<ElseIfBranch> ElseIf { get; set; } = [];
    public List<StepDefinition> Else { get; set; } = [];
    public List<MenuBranch> Branches { get; set; } = [];

    public StepDefinition Clone()
    {
        return new StepDefinition
        {
            Id = Id,
            Type = Type,
            Params = (JsonObject?)Params.DeepClone() ?? new JsonObject(),
            OnError = OnError,
            Confirm = Confirm,
            Body = Body.Select(block => block.Clone()).ToList(),
            Then = Then.Select(block => block.Clone()).ToList(),
            ElseIf = ElseIf.Select(branch => branch.Clone()).ToList(),
            Else = Else.Select(block => block.Clone()).ToList(),
            Branches = Branches.Select(branch => branch.Clone()).ToList()
        };
    }
}

public sealed class ElseIfBranch
{
    public JsonObject Params { get; set; } = new();
    public List<StepDefinition> Body { get; set; } = [];

    public ElseIfBranch Clone() => new()
    {
        Params = (JsonObject?)Params.DeepClone() ?? new JsonObject(),
        Body = Body.Select(block => block.Clone()).ToList()
    };
}

public sealed class MenuBranch
{
    public string Text { get; set; } = "";
    public List<StepDefinition> Body { get; set; } = [];

    public MenuBranch Clone() => new()
    {
        Text = Text,
        Body = Body.Select(block => block.Clone()).ToList()
    };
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
    public bool ResumeWaitingOnStart { get; set; } = true;
    public bool AllowScripts { get; set; }
    public int RunLimitMinutes { get; set; } = 24 * 60;
    public int BlockLimit { get; set; } = 5000;
    public int MaxParallelRunning { get; set; } = 3;
    public int MaxParallelWaiting { get; set; } = 20;
    public int QueueLimit { get; set; } = 20;

    public SettingsModel Clone() => (SettingsModel)MemberwiseClone();
}

public sealed class StepRunRecord
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public string Result { get; set; } = StepResults.Ok;
    public long DurationMs { get; set; }
    public string? Summary { get; set; }
    public string? Output { get; set; }
    public string? ErrorCode { get; set; }
    public string? Error { get; set; }
    public string? ScriptCommand { get; set; }
    public int? ScriptExitCode { get; set; }
    public long? ScriptDurationMs { get; set; }
    public string? ScriptOutputPreview { get; set; }
    public int? Iteration { get; set; }
    public int? CurrentIndex { get; set; }
    public string? CurrentItem { get; set; }

    [JsonIgnore]
    public bool IsFailure => Result is StepResults.Failed or StepResults.Timeout;
}

public sealed class RunRecord
{
    public DateTimeOffset? Ts { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string RunId { get; set; } = "";
    public string RuleId { get; set; } = "";
    public string RuleName { get; set; } = "";
    public string Trigger { get; set; } = "";
    public string Source { get; set; } = "";
    public List<StepRunRecord> Steps { get; set; } = [];
    public string Result { get; set; } = RunResults.Ok;
    public int CompletedSteps { get; set; }
    public int ExecutedBlocks { get; set; }
    public int TotalSteps { get; set; }
    public bool Late { get; set; }
    public int ResumeCount { get; set; }
    public string? SkippedReason { get; set; }
    public string? ShutdownReason { get; set; }
    public string? ScheduledAt { get; set; }
    public string? DiscoveredAt { get; set; }
    public List<LoopIterationSummary> LoopSummaries { get; set; } = [];
}

public sealed record LoopIterationSummary(
    string LoopBlockId,
    int Iteration,
    int? CurrentIndex,
    string? CurrentItem,
    int SkippedBlocks,
    string Result,
    string Summary);

public sealed class TriggerEvent
{
    public string TriggerType { get; init; } = "";
    public string? TargetRuleId { get; init; }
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
    public const string None = "";
    public const string Usb = "usb";
    public const string Wifi = "wifi";
    public const string Time = "time";
    public const string App = "app";
    public const string Hotkey = "hotkey";
    public const string ProcessStart = "processStart";
    public const string ProcessStop = "processStop";
    public const string Boot = "boot";
    public const string Idle = "idle";
    public const string SessionLock = "sessionLock";
    public const string AudioDevice = "audioDevice";
    public const string PowerSource = "powerSource";
    public const string FolderChange = "folderChange";

    public const string OpenFolder = "openFolder";
    public const string OpenFile = "openFile";
    public const string RunProgram = "runProgram";
    public const string LockScreen = "lockScreen";
    public const string Mute = "mute";
    public const string Notify = "notify";
    public const string Power = "power";
    public const string FileOp = "fileOp";
    public const string WriteFile = "writeFile";
    public const string Clipboard = "clipboard";
    public const string PlaySound = "playSound";
    public const string Dialog = "dialog";

    public const string Wait = "wait";
    public const string Repeat = "repeat";
    public const string ForEach = "forEach";
    public const string If = "if";
    public const string Menu = "menu";
    public const string Stop = "stop";
    public const string Skip = "skip";

    public const string SetVar = "setVar";
    public const string Text = "text";
    public const string Number = "number";
    public const string List = "list";
    public const string Dictionary = "dictionary";
    public const string GetItem = "getItem";
    public const string Count = "count";
    public const string GetKey = "getKey";
    public const string ParseJson = "parseJson";
    public const string RegexBlock = "regex";
    public const string StringOp = "stringOp";
    public const string Script = "script";

    public static readonly string[] TriggerTypes =
    [
        Usb, Wifi, Time, App, Hotkey, ProcessStart, ProcessStop, Boot, Idle, SessionLock,
        AudioDevice, PowerSource, FolderChange
    ];
    public static readonly string[] ActionTypes =
    [
        OpenFolder, OpenFile, RunProgram, Notify, LockScreen, Mute, Power, FileOp, WriteFile,
        Clipboard, PlaySound, Dialog
    ];
    public static readonly string[] ControlFlowTypes = [Wait, Repeat, ForEach, If, Menu, Stop, Skip];
    public static readonly string[] DataBlockTypes =
    [
        SetVar, Text, Number, List, Dictionary, GetItem, Count, GetKey, ParseJson, RegexBlock,
        StringOp
    ];
    public static readonly string[] ScriptBlockTypes = [Script];
    public static readonly string[] StepTypes =
        [.. ActionTypes, .. ControlFlowTypes, .. DataBlockTypes, .. ScriptBlockTypes];
    public static readonly string[] ContainerTypes = [Repeat, ForEach, If, Menu];
    public static readonly string[] TerminalActionTypes = [LockScreen, Power];
    public static readonly string[] OutputBlockTypes =
    [
        Text, Number, List, Dictionary, GetItem, Count, GetKey, ParseJson, RegexBlock, StringOp,
        ForEach, Menu, Dialog, Clipboard, FileOp, Script
    ];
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
    public const string Stopped = "stopped";
}

public static class RunResults
{
    public const string Ok = "ok";
    public const string Partial = "partial";
    public const string Failed = "failed";
    public const string Skipped = "skipped";
    public const string Stopped = "stopped";
    public const string Cancelled = "cancelled";
    public const string Missed = "missed";
    public const string Interrupted = "interrupted";
}

public sealed class ValidationResult
{
    public List<ValidationIssue> Issues { get; } = [];
    public List<string> Errors => Issues.Select(issue => issue.Message).ToList();
    public List<string> Warnings { get; } = [];
    public bool IsValid => Errors.Count == 0;

    public void AddError(string message, string? blockId = null, string? path = null) =>
        Issues.Add(new ValidationIssue(message, blockId, path));
    public void AddWarning(string message) => Warnings.Add(message);
}

public sealed record ValidationIssue(string Message, string? BlockId = null, string? Path = null);
