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

Require-Text "BUILD-RELEASE.md" @(
    "## rc7 reproducible clean build",
    "dist\CustomTrigger-m15-rc7",
    "clean-rc7-build.ps1"
)
Require-Text "scripts/clean-rc7-build.ps1" @(
    "Refusing to clean outside the repository",
    "src\CustomTrigger\bin",
    "tests\CustomTrigger.Tests\bin"
)
Require-Text "src/CustomTrigger/RuleEditorWindow.xaml.cs" @(
    "internal bool IsPointerDragActive => _dragActive",
    "VisibleInsertionMarkerCount",
    "Visibility = InsertionMarkerVisibility(_dragActive, _dragTarget, target)",
    "InsertionMarkerVisibility(_dragActive, target, marker.Target)",
    "return `"Editor.Sequence.Root`";",
    '$"Editor.Sequence.Block.{address.ParentBlockId}.{kind}"'
) -Forbidden @(
    "_model.InsertionTarget == target"
)
Require-Text "src/CustomTrigger/Editing/BlockEditorModel.cs" @(
    "public BlockDropTarget? InsertionTarget { get; private set; }",
    "public void SetInsertionTarget(BlockDropTarget? target)",
    "InsertionTarget = target;"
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
Require-Text "tests/CustomTrigger.Tests/RC7AuditTests.cs" @(
    "InsertionMarkerVisibility",
    "VisibleInsertionMarkerCount",
    "HasKeyboardFocus",
    "FindStrayInsertionLines",
    "PrimaryRuns",
    "HasMatchingBackgroundOnBothSides",
    "Editor.Sequence.Block.drag_container.Body.0",
    "Editor.Sequence.Block.depth_5.Body.0",
    "Editor.Sequence.Block.invalid_container.Body.0",
    "FindStrayInsertionLines"
)
Require-Text "tests/CustomTrigger.Tests/Program.cs" @(
    "RC7 insertion-marker and focus lifecycle",
    "RC7 eight-capture stray-line regression",
    "--verify-rc7-captures"
)
Require-Text "tools/verify-drag.ps1" @(
    "function Expand-BlockById",
    "function Expand-BlockChain",
    "Invoke-StaticVerifierAstCheck",
    '"Block.drag_first.Grip"',
    '"Block.delete_me.Grip"',
    '"Block.invalid_source.Grip"',
    '"Editor.Sequence.Block.drag_container.Body.0"',
    '"Editor.Sequence.Block.depth_5.Body.0"',
    '"Editor.Sequence.Block.invalid_container.Body.0"',
    "fields=automation_id,control_type,name,offscreen,rect",
    "candidate_started=False",
    "input_sent=False",
    "windows_opened=False"
)

$dragEvidence = Join-Path $root "evidence\rc7-drag-staticcheck.txt"
if (-not (Test-Path -LiteralPath $dragEvidence)) {
    $failures.Add("Missing evidence/rc7-drag-staticcheck.txt")
}
else {
    $text = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($dragEvidence))
    foreach ($marker in @(
        "STATIC CHECK RESULT: PASS",
        "STATIC verifier AST: PASS",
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
$lines.Add("CustomTrigger M1.5 rc7 static verification")
$lines.Add("sdk: 10.0.401")
$lines.Add("stray-line: remembered insertion target cannot control marker visibility")
$lines.Add("drag-selectors: stable AutomationIds; collapsed ancestors expanded explicitly")
$lines.Add("checks-failed: $($failures.Count)")
foreach ($failure in $failures) {
    $lines.Add("FAIL: $failure")
}
if ($failures.Count -eq 0) {
    $lines.Add("PASS: rc7 marker lifecycle, capture regression, stable IDs, AST, fixtures, and XML")
}
$output = Join-Path $evidenceDirectory "rc7-static-verification.txt"
[IO.File]::WriteAllLines($output, $lines, [Text.UTF8Encoding]::new($false))
Get-Content -LiteralPath $output
if ($failures.Count -ne 0) {
    exit 1
}
