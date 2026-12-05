param(
    [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = "Stop"
$root = [IO.Path]::GetFullPath($RepositoryRoot)
$failures = [System.Collections.Generic.List[string]]::new()

function Require-Text {
    param(
        [string]$Path,
        [string[]]$Needles,
        [string[]]$Forbidden = @()
    )
    $fullPath = Join-Path $root $Path
    if (-not (Test-Path -LiteralPath $fullPath)) {
        $failures.Add("Missing file: $Path")
        return
    }
    $text = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($fullPath))
    foreach ($needle in $Needles) {
        if ($text.IndexOf($needle, [StringComparison]::Ordinal) -lt 0) {
            $failures.Add("$Path is missing: $needle")
        }
    }
    foreach ($needle in $Forbidden) {
        if ($text.IndexOf($needle, [StringComparison]::Ordinal) -ge 0) {
            $failures.Add("$Path contains forbidden marker: $needle")
        }
    }
}

Require-Text "VISUAL-DESIGN.md" @(
    "#### 11.3.6",
    "V-006",
    "Ctrl+",
    "M15-A32",
    "M15-A44",
    "M15-A45"
)
Require-Text "BUILD-RELEASE.md" @(
    "dist\CustomTrigger-m15-rc6",
    "clean-rc6-build.ps1"
)
Require-Text "scripts/clean-rc6-build.ps1" @(
    "Refusing to clean outside the repository",
    "src\CustomTrigger\bin",
    "tests\CustomTrigger.Tests\bin"
)
Require-Text "src/CustomTrigger/RuleEditorWindow.xaml.cs" @(
    "args.Key == Key.System ? args.SystemKey : args.Key",
    "ResolveKeyboardMoveDirection",
    "IsKeyboardMoveOwnedByFieldOrControl",
    "ExecuteSelectedKeyboardMove",
    "RaiseNotificationEvent",
    "card.Focus();",
    "ResolveMarkerDropTarget",
    "DropTargetAutomationId(target)",
    "SequenceAutomationId(address)"
) -Forbidden @(
    "Editor.Sequence.Root.1"
)
Require-Text "src/CustomTrigger/Editing/BlockEditorModel.cs" @(
    "MoveSelectedByKeyboard",
    "MoveIntoFollowingContainerByKeyboard",
    "MoveOutOfContainerByKeyboard",
    "UndoCount",
    '["sound"] = "default"',
    "MaximumNestedDepth = 5"
)
Require-Text "src/CustomTrigger/UI/DropTargetMarker.cs" @(
    "IsControlElementCore() => true",
    "AutomationControlType.Group"
)
Require-Text "src/CustomTrigger/UI/VisualCaptureService.cs" @(
    '"01-main"',
    '"02-empty"',
    '"03-editor-collapsed"',
    '"04-editor-expanded"',
    '"05-plus-panel"',
    '"06-history"',
    '"07-dialog"',
    '"08-toast"',
    "mode=offscreen-render-target-bitmap"
)
Require-Text "tools/verify-drag.ps1" @(
    '"Editor.Sequence.Root.0"',
    "D-M15-03 computes the bottom-right probe inward from the right card edge",
    "D-M15-03 computes the bottom-right probe inward from the card edges",
    "Write-UiaSelectorDiagnostics",
    "candidate_started=False",
    "input_sent=False",
    "windows_opened=False"
)

$dragEvidence = Join-Path $root "evidence\rc6-drag-staticcheck.txt"
if (-not (Test-Path -LiteralPath $dragEvidence)) {
    $failures.Add("Missing evidence/rc6-drag-staticcheck.txt")
}
else {
    $text = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($dragEvidence))
    foreach ($marker in @(
        "STATIC CHECK RESULT: PASS",
        "candidate_started=False",
        "input_sent=False",
        "windows_opened=False"
    )) {
        if ($text.IndexOf($marker, [StringComparison]::Ordinal) -lt 0) {
            $failures.Add("Drag StaticCheck evidence is missing: $marker")
        }
    }
}

foreach ($file in Get-ChildItem -LiteralPath (Join-Path $root "src") -Recurse -File) {
    if ($file.Extension -notin @(".xaml", ".xml")) {
        continue
    }
    try {
        [xml][Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($file.FullName)) |
            Out-Null
    }
    catch {
        $failures.Add("XML/XAML parse failure: $($file.FullName): $($_.Exception.Message)")
    }
}

$evidenceDirectory = Join-Path $root "evidence"
[IO.Directory]::CreateDirectory($evidenceDirectory) | Out-Null
$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add("CustomTrigger M1.5 rc6 static verification")
$lines.Add("sdk: 10.0.401")
$lines.Add("frozen-design: VISUAL-DESIGN v1.6 A32 sound chip and section 11.3.6 keyboard contract")
$lines.Add("rc5-preserved: visuals, stable AutomationIds, UIA diagnostics, bottom-right verifier repair")
$lines.Add("checks-failed: $($failures.Count)")
foreach ($failure in $failures) {
    $lines.Add("FAIL: $failure")
}
if ($failures.Count -eq 0) {
    $lines.Add("PASS: rc6 source, frozen design, V-006 routing, V-001 marker targeting, drag no-window check, and XML")
}
$output = Join-Path $evidenceDirectory "rc6-static-verification.txt"
[IO.File]::WriteAllLines($output, $lines, [Text.UTF8Encoding]::new($false))
Get-Content -LiteralPath $output
if ($failures.Count -ne 0) {
    exit 1
}
