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
    'SessionLock = "sessionLock"',
    'PowerSource = "powerSource"',
    "DateTimeOffset? ExpiredAt",
    "public int ExecutedBlocks"
)
Require-Text "src/CustomTrigger/Execution/RuleExecutionService.cs" @(
    "RuleStartedEventArgs",
    "ActiveRunInfo",
    "Counters = Counters",
    "context.ExecutedBlocks >= _settings.BlockLimit",
    "ExecutedBlocks = context.ExecutedBlocks"
)
Require-Text "src/CustomTrigger/Execution/RunCheckpointStore.cs" @(
    "public int ExecutedBlocks"
)
Require-Text "src/CustomTrigger/Infrastructure/TriggerStateStore.cs" @(
    "EnvironmentTransitionState",
    "SessionLockState",
    "IdlePhasesByThreshold",
    "PowerSource",
    "AdvanceIdlePhase",
    "AdvanceSessionLockState",
    "AdvancePowerSource"
)
Require-Text "src/CustomTrigger/Triggers/EnvironmentStateProbe.cs" @(
    "IEnvironmentStateProbe",
    "SessionLockState",
    "WTSQuerySessionInformationW",
    "OpenInputDesktop"
)
Require-Text "src/CustomTrigger/Triggers/EnvironmentTriggerWatcher.cs" @(
    "InitializeState()",
    "ObserveSessionStateAsync",
    "ObserveIdlePhaseAsync",
    "ObservePowerSourceAsync"
)
Require-Text "src/CustomTrigger/MainWindow.xaml.cs" @(
    "CancelRun_Click",
    "menu.Opened",
    "_controller.SelectRun"
)
Require-Text "src/CustomTrigger/HistoryWindow.xaml.cs" @(
    "BuildActiveRun",
    "CancelActiveRun_Click",
    "History.Cancel.",
    "RunsChanged"
)
Require-Text "src/CustomTrigger/UI/TrayIconService.cs" @(
    "CancelCurrentRequested",
    "CancelAllRequested",
    "UpdateActiveRuns"
)
Require-Text "src/CustomTrigger/Triggers/TestHookRuntime.cs" @(
    "#if DEBUG",
    "TestEventPoller",
    "CustomTrigger-test-events"
)
Require-Text "tests/CustomTrigger.Tests/M2Tests.cs" @(
    "TestM2PairedTriggerTransitionsAsync",
    "TestM2ReleaseIsolationAsync",
    "TestM2RunStartCancellationRoutingAsync",
    "ExecutedBlocks = 50",
    "2031-01-01T10:00:00+08:00"
)

$appPaths = [IO.File]::ReadAllText((Join-Path $root "src/CustomTrigger/Infrastructure/AppPaths.cs"))
$debugStart = $appPaths.IndexOf("#if DEBUG", [StringComparison]::Ordinal)
$debugEnd = $appPaths.IndexOf("#endif", $debugStart, [StringComparison]::Ordinal)
if ($debugStart -lt 0 -or $debugEnd -le $debugStart) {
    $failures.Add("AppPaths does not contain a Debug-only test-argument region.")
}
else {
    $debugRegion = $appPaths.Substring($debugStart, $debugEnd - $debugStart)
    foreach ($token in @('"--expand-blocks"', '"--smoke-test"',
            '"--tray-exit-smoke-test"', '"--test-hooks"',
            '"--test-clock-file"', '"--test-config"')) {
        $outside = $appPaths.Remove($debugStart, $debugEnd - $debugStart)
        if ($outside.IndexOf($token, [StringComparison]::Ordinal) -ge 0) {
            $failures.Add("Test-only argument $token is parsed outside #if DEBUG.")
        }
        if ($debugRegion.IndexOf($token, [StringComparison]::Ordinal) -lt 0) {
            $failures.Add("Debug test-argument region is missing $token.")
        }
    }
}

$app = [IO.File]::ReadAllText((Join-Path $root "src/CustomTrigger/App.xaml.cs"))
foreach ($rawSmoke in @('"--tray-exit-smoke-test"', '"--old-rule-smoke-test"',
        '"--drag-acceptance-test"', '"--empty-state-smoke-test"')) {
    if ($app.IndexOf("e.Args.Any(argument =>", [StringComparison]::Ordinal) -ge 0 -and
        $app.IndexOf("argument.Equals($rawSmoke", [StringComparison]::Ordinal) -ge 0) {
        $failures.Add("App.xaml.cs still enables $rawSmoke directly from raw arguments.")
    }
}

$project = [IO.File]::ReadAllText((Join-Path $root "src/CustomTrigger/CustomTrigger.csproj"))
foreach ($expected in @("<Version>1.1.0</Version>", "<FileVersion>1.1.0</FileVersion>",
        "<PublishSingleFile>false</PublishSingleFile>",
        "<PublishTrimmed>false</PublishTrimmed>")) {
    if ($project.IndexOf($expected, [StringComparison]::Ordinal) -lt 0) {
        $failures.Add("csproj is missing $expected")
    }
}

foreach ($frozen in @("TEST_PLAN.md", "MAPPING.md", "DESIGN.md", "VISUAL-DESIGN.md")) {
    & git -C $root diff --quiet HEAD -- $frozen
    if ($LASTEXITCODE -ne 0) {
        $failures.Add("Reviewer/frozen document changed: $frozen")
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

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Output "FAIL: $_" }
    throw "rc-m2b static verification failed with $($failures.Count) issue(s)."
}
"PASS: rc-m2b schema, paired state, loop counters, cancellation routes, Release test isolation, frozen docs, and safety contracts"
