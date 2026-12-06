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
    "public int Version { get; set; } = 3"
)
Require-Text "src/CustomTrigger/Triggers/IdleObservation.cs" @(
    "internal sealed class IdlePhaseMachine",
    "ContinuousThresholdMinutes",
    "internal sealed class IdleDispatchPump",
    "TryWrite",
    "internal sealed class IdleTraceSink",
    "DispatchCompletedAt"
)
Require-Text "src/CustomTrigger/Triggers/EnvironmentTriggerWatcher.cs" @(
    "private void TickIdle()",
    "_idleTimer.Change(_idleInterval, _idleInterval)",
    "ObserveIdleTime(completion: null)",
    "IdleDispatchPump",
    "AdvanceCanonicalIdlePhase",
    "ObserveSessionLock()",
    "DispatchObservedSessionStateAsync"
)
Require-Text "src/CustomTrigger/Triggers/SessionLockProbe.cs" @(
    "ErrorAccessDenied = 5",
    'opened.ErrorCode == ErrorAccessDenied ? "locked" : "unknown"',
    "Marshal.SetLastPInvokeError(0)",
    "Marshal.GetLastPInvokeError()",
    "_closeDesktop(opened.Handle)",
    "CloseDesktopNative"
)
Require-Text "src/CustomTrigger/Execution/TriggerRouter.cs" @(
    "AdvanceIdleRuleStates",
    "transitionCooldownExempt",
    "IdleTriggerPolicy.ThresholdFor(rule)",
    "ReadIdleSeconds"
)
Require-Text "src/CustomTrigger/Triggers/IdleTriggerPolicy.cs" @(
    "ContinuousThresholdMinutes = 1",
    "return ContinuousThresholdMinutes",
    "DefaultStartThresholdMinutes"
)
Require-Text "tests/CustomTrigger.Tests/M2dTests.cs" @(
    "TestM2dIdleApplicationLifecycleAsync",
    "System.Threading.Timer",
    "RuleExecutionService.RuleExecuted",
    "active,idle,active,idle",
    "dispatchQueued",
    "observedIdleSeconds",
    "dispatchError",
    "TestM2dIdleDispatchFailureIsolationAsync"
)
Require-Text "evidence/rc-m2d-idle-app-trace.json" @(
    '"canonicalSequence": "active,idle,active,idle"',
    '"dispatchQueued": true',
    '"observedIdleSeconds":'
)

$probe = [IO.File]::ReadAllText(
    (Join-Path $root "src/CustomTrigger/Triggers/EnvironmentStateProbe.cs"))
$lockProbe = [IO.File]::ReadAllText(
    (Join-Path $root "src/CustomTrigger/Triggers/SessionLockProbe.cs"))
foreach ($source in @($probe, $lockProbe)) {
    foreach ($forbidden in @("WTSQuerySessionInformation", "wtsapi32", "WtsInfoEx",
            "SessionFlags", "SessionInfoEx")) {
        if ($source.IndexOf($forbidden, [StringComparison]::Ordinal) -ge 0) {
            $failures.Add("Lock decision source still contains $forbidden.")
        }
    }
}
$watcher = [IO.File]::ReadAllText(
    (Join-Path $root "src/CustomTrigger/Triggers/EnvironmentTriggerWatcher.cs"))
if ($watcher.IndexOf("private async Task TickIdle", [StringComparison]::Ordinal) -ge 0) {
    $failures.Add("The idle timer callback is still async.")
}
if ($watcher.IndexOf("_idleGate", [StringComparison]::Ordinal) -ge 0) {
    $failures.Add("The idle observation path still has a blocking gate.")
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
    throw "rc-m2d static verification failed with $($failures.Count) issue(s)."
}
"PASS: rc-m2d canonical timer/trace, nonblocking dispatch, OpenInputDesktop-only lock mapping, schema 3, frozen docs, and safety contracts"
