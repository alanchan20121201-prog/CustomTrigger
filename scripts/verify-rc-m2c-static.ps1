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

& powershell.exe -NoProfile -ExecutionPolicy Bypass `
    -File (Join-Path $root "scripts\verify-rc-m2b-static.ps1") `
    -RepositoryRoot $root
if ($LASTEXITCODE -ne 0) {
    throw "The inherited rc-m2b static contract failed with exit $LASTEXITCODE."
}

Require-Text "src/CustomTrigger/Triggers/IdleTriggerPolicy.cs" @(
    "ThresholdFor",
    "CanonicalThreshold",
    "ContinuousThresholdMinutes = 1",
    'ReadMode(rule), "end"'
)
Require-Text "src/CustomTrigger/Triggers/EnvironmentTriggerWatcher.cs" @(
    "ObserveIdleTimeAsync()",
    "IdleTriggerPolicy.ThresholdFor",
    "ObserveCurrentSessionLockStateAsync",
    "_sessionLockProbePending"
)
Require-Text "src/CustomTrigger/Triggers/EnvironmentStateProbe.cs" @(
    "internal WindowsEnvironmentStateProbe(Func<string?> querySessionLockState",
    'return "unknown"',
    "OpenInputDesktopNative"
)
Require-Text "src/CustomTrigger/Execution/TriggerRouter.cs" @(
    "IsKnownSessionLockState",
    "IdleTriggerPolicy.ThresholdFor"
)
Require-Text "src/CustomTrigger/Infrastructure/TriggerStateStore.cs" @(
    "IsKnownSessionLockState",
    'string.Equals(state, "locked"',
    'string.Equals(state, "unlocked"'
)
Require-Text "tests/CustomTrigger.Tests/M2Tests.cs" @(
    "TestM2IdleWatcherSegmentsAsync",
    "TestM2LockProbeUnknownRetryAsync",
    "V-051 watcher sequence: idle-start=1, idle-end=1, idle-start=2",
    "thresholdless end-only",
    "OpenInputDesktop failure=unknown",
    "no false action"
)

$probe = [IO.File]::ReadAllText(
    (Join-Path $root "src/CustomTrigger/Triggers/EnvironmentStateProbe.cs"))
if ($probe.IndexOf('return "locked"', [StringComparison]::Ordinal) -ge 0) {
    $failures.Add("A probe failure path still maps to locked.")
}

foreach ($frozen in @("TEST_PLAN.md", "MAPPING.md", "DESIGN.md", "VISUAL-DESIGN.md")) {
    & git -C $root diff --quiet HEAD -- $frozen
    if ($LASTEXITCODE -ne 0) {
        $failures.Add("Reviewer/frozen document changed: $frozen")
    }
}

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Output "FAIL: $_" }
    throw "rc-m2c static verification failed with $($failures.Count) issue(s)."
}
"PASS: rc-m2c thresholdless idle-end grouping, canonical observation, unknown lock probe retry, inherited M2 contracts, and frozen docs"
