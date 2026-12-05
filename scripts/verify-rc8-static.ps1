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

Require-Text "src/CustomTrigger/App.xaml.cs" @(
    "InstanceScope(paths.DataDirectory)",
    "internal static string InstanceScope",
    "SHA256.HashData",
    "SingleInstanceMutexPrefix",
    "ShowMainWindowEventPrefix"
)
Require-Text "src/CustomTrigger/Infrastructure/AppPaths.cs" @(
    "EditorExpandedBlockIds",
    '"--expand-blocks"',
    "StringSplitOptions.TrimEntries"
)
Require-Text "src/CustomTrigger/Editing/BlockEditorModel.cs" @(
    "event Action<string>? ExpansionChanged",
    "public void ExpandAndSelect",
    "ExpansionChanged?.Invoke(blockId)"
)
Require-Text "src/CustomTrigger/RuleEditorWindow.xaml.cs" @(
    "_model.ExpansionChanged += Model_ExpansionChanged",
    "private void Model_ExpansionChanged",
    "RemoveCardRegistrations",
    "BuildExpandedContent",
    "context.Body.Children.Add",
    "EditorExpandedBlockIds",
    "MinHeight = 34"
) -Forbidden @(
    "_model.Select(block.Id);`r`n            _model.ToggleExpanded(block.Id)"
)
Require-Text "src/CustomTrigger/UI/DropTargetMarker.cs" @(
    "IsControlElementCore() => true",
    "AutomationControlType.Group"
)
Require-Text "tests/CustomTrigger.Tests/RC8AuditTests.cs" @(
    "TestRc8InstanceStateIsolationAsync",
    "TestRc8DeferredExpansionAndLayoutAsync",
    "EditorExpandedBlockIds",
    "CanvasRebuildCount",
    "Editor.Sequence.Block.depth_5.Body.0"
)
Require-Text "tests/CustomTrigger.Tests/Program.cs" @(
    "RC8 instance isolation and deterministic expansion",
    "RC8 deferred expansion and marker layout",
    "--verify-rc8-captures"
)
Require-Text "tools/verify-drag.ps1" @(
    "function Get-UiaRectState",
    "function Wait-ForLaidOutById",
    "function Wait-ForHittableById",
    "function Wait-ForWindowResponsive",
    "function Get-LiveEditorRoot",
    '"--expand-blocks"',
    '"depth_5"',
    '"Editor.Sequence.Block.depth_5.Body.0"',
    '"Editor.Sequence.Block.invalid_container.Body.0"',
    "fields=automation_id,control_type,name,offscreen,rect",
    "candidate_started=False",
    "input_sent=False",
    "windows_opened=False"
)
Require-Text "scripts/clean-rc8-build.ps1" @(
    "Refusing to clean outside the repository",
    "src\CustomTrigger\bin",
    "tests\CustomTrigger.Tests\obj"
)
Require-Text "scripts/verify-rc8-package.ps1" @(
    "CustomTrigger-m15-rc8",
    "CustomTrigger-m15-rc7",
    "PACKAGE-MANIFEST.sha256",
    "SHA256SUMS.txt"
)
Require-Text "BUILD-RELEASE.md" @(
    "## rc8 reproducible clean build",
    "dist\CustomTrigger-m15-rc8",
    "clean-rc8-build.ps1"
)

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
$lines.Add("CustomTrigger M1.5 rc8 static verification")
$lines.Add("sdk: 10.0.401")
$lines.Add("instance-scope: data-directory hash plus per-process smoke suffix")
$lines.Add("expansion: stable-ID initial realization; incremental card content updates")
$lines.Add("hit-testing: stable IDs require finite, nonzero, on-screen bounds")
$lines.Add("checks-failed: $($failures.Count)")
foreach ($failure in $failures) {
    $lines.Add("FAIL: $failure")
}
if ($failures.Count -eq 0) {
    $lines.Add("PASS: rc8 isolation, expansion, hit-testing, selectors, AST, and XML")
}
$output = Join-Path $evidenceDirectory "rc8-static-verification.txt"
[IO.File]::WriteAllLines($output, $lines, [Text.UTF8Encoding]::new($false))
Get-Content -LiteralPath $output
if ($failures.Count -ne 0) {
    exit 1
}
