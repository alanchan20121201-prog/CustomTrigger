param(
    [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = "Stop"
$root = [IO.Path]::GetFullPath($RepositoryRoot)
$failures = [System.Collections.Generic.List[string]]::new()

function Require-Text {
    param([string]$RelativePath, [string[]]$Tokens)
    $path = Join-Path $root $RelativePath
    if (-not (Test-Path -LiteralPath $path)) {
        $script:failures.Add("Missing file: $RelativePath")
        return
    }
    $text = [IO.File]::ReadAllText($path)
    foreach ($token in $Tokens) {
        if ($text.IndexOf($token, [StringComparison]::Ordinal) -lt 0) {
            $script:failures.Add("$RelativePath is missing '$token'.")
        }
    }
}

Require-Text "src/CustomTrigger/Models/RuleModels.cs" @(
    "public int SchemaVersion { get; set; } = 3",
    'ProcessStart = "processStart"',
    'ProcessStop = "processStop"',
    'Boot = "boot"',
    'Idle = "idle"',
    'SessionLock = "sessionLock"',
    'AudioDevice = "audioDevice"',
    'PowerSource = "powerSource"',
    'FolderChange = "folderChange"',
    "DateTimeOffset? ExpiredAt",
    "ResumeCount"
)
Require-Text "src/CustomTrigger/Infrastructure/AppPaths.cs" @(
    'Path.Combine(StateDirectory, "triggers.json")',
    'Path.Combine(dataDirectory, "runs")',
    '"--test-hooks"',
    '"--test-clock-file"',
    '"--test-config"'
)
Require-Text "src/CustomTrigger/Triggers/TestHookRuntime.cs" @(
    "#if DEBUG",
    "TestEventPoller",
    "CustomTrigger-test-events"
)
Require-Text "src/CustomTrigger/RuleEditorWindow.xaml.cs" @(
    "RuleTypes.ProcessStart",
    "RuleTypes.ProcessStop",
    '"delaySeconds"',
    '"thresholdMinutes"',
    "RuleTypes.SessionLock",
    "RuleTypes.AudioDevice",
    "RuleTypes.PowerSource",
    "RuleTypes.FolderChange",
    "TriggerWeekdaysField",
    "TriggerTextWithBrowse"
)
Require-Text "src/CustomTrigger/Execution/RuleExecutionService.cs" @(
    "RunCheckpoint",
    "FifoAsyncLock",
    "RunLimitMinutes",
    "BlockLimit",
    "ResumeFromCheckpointAsync"
)
Require-Text "src/CustomTrigger/Triggers/TriggerCoordinator.cs" @(
    "EnvironmentTriggerWatcher",
    "ProcessWatcher",
    "FolderChangeWatcher",
    "AudioDeviceWatcher",
    "CheckpointRecoveryService"
)
Require-Text "README.md" @("M2", "data\state\triggers.json", "--test-hooks")
Require-Text "KNOWN_LIMITATIONS.md" @("one polling interval", "no wake timer",
    "three enabled folder-change")

$project = [IO.File]::ReadAllText((Join-Path $root "src\CustomTrigger\CustomTrigger.csproj"))
foreach ($expected in @("<Version>1.1.0</Version>", "<FileVersion>1.1.0</FileVersion>",
        "<PublishSingleFile>false</PublishSingleFile>", "<PublishTrimmed>false</PublishTrimmed>")) {
    if ($project.IndexOf($expected, [StringComparison]::Ordinal) -lt 0) {
        $failures.Add("csproj is missing $expected")
    }
}

$forbiddenNetwork = @("System.Net.Http", "HttpClient", "TcpClient", "UdpClient",
    "WebSocket", "System.Net.Sockets")
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $root "src") -Recurse -Filter "*.cs") {
    $text = [IO.File]::ReadAllText($file.FullName)
    foreach ($token in $forbiddenNetwork) {
        if ($text.IndexOf($token, [StringComparison]::Ordinal) -ge 0) {
            $failures.Add("$($file.FullName) contains $token")
        }
    }
}

$manifest = [IO.File]::ReadAllText((Join-Path $root "src\CustomTrigger\app.manifest"))
if ($manifest -match "requestedExecutionLevel[^>]*level=""(?!asInvoker)" -or
    $manifest.IndexOf("requireAdministrator", [StringComparison]::OrdinalIgnoreCase) -ge 0) {
    $failures.Add("Manifest requests elevation.")
}

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Output "FAIL: $_" }
    throw "rc-m2 static verification failed with $($failures.Count) issue(s)."
}

"PASS: rc-m2 schema, trigger types, persistence, recovery, UI, docs, Debug hooks, build controls, and no-network/no-admin contracts"
