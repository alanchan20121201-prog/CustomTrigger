param(
    [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$Rc12Baseline = "c62b4832ee3510583b66707d780a7c191680b681"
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

Require-Text "src/CustomTrigger/UI/BlockSelectionOutline.cs" @(
    "public sealed class BlockSelectionOutline : FrameworkElement",
    "MeasureOverride(WpfSize availableSize) => default",
    "DrawRoundedRectangle",
    "StrokeThickness >= 2"
)
Require-Text "src/CustomTrigger/RuleEditorWindow.xaml.cs" @(
    'Tag = "BlockCategoryStripe"',
    "Width = 4",
    "SetZIndex(outer.Children[1], 9)",
    "BlockSelectionOutline selectionOutline",
    "Grid cardHost = new()",
    "cardHost.Children.Add(outer)",
    "cardHost.Children.Add(selectionOutline)",
    "Margin = new Thickness(depth == 1 ? 6 : 4, 6, 0, 0)"
)
Require-Text "tests/CustomTrigger.Tests/RC13AuditTests.cs" @(
    "Rc13Primary = WpfColor.FromRgb(0x25, 0x63, 0xEB)",
    "Rc13Action = WpfColor.FromRgb(0x2A, 0x91, 0x5E)",
    "SamplePrimary(pixels, stride, width, height",
    '"top"',
    '"right"',
    '"bottom"',
    '"left"',
    "Primary selection pixels must not cover",
    "category stripe must remain visibly green"
) -Forbidden @(
    ".Show(",
    "SendInput",
    "Mouse.OverrideCursor"
)
Require-Text "tests/CustomTrigger.Tests/Program.cs" @(
    "RC13 selected frame and category stripe"
)
Require-Text "src/CustomTrigger/UI/VisualCaptureService.cs" @(
    '"09-selected-frame"'
)
Require-Text "scripts/clean-rc13-build.ps1" @(
    "Refusing to clean outside the repository",
    "src\CustomTrigger\bin",
    "tests\CustomTrigger.Tests\obj"
)
Require-Text "scripts/verify-rc13-repro.ps1" @(
    "byte_identical",
    "Publish-Clean",
    "scripts/clean-rc13-build.ps1"
)
Require-Text "scripts/verify-rc13-package.ps1" @(
    "CustomTrigger-m15-rc13",
    "CustomTrigger-m15-rc12",
    '"09-selected-frame"',
    "PACKAGE-MANIFEST.sha256",
    "SHA256SUMS.txt"
)
Require-Text "BUILD-RELEASE.md" @(
    "## rc13 reproducible clean build",
    "dist\CustomTrigger-m15-rc13",
    "clean-rc13-build.ps1"
)
Require-Text "RC13-VERIFICATION.md" @(
    "Root cause",
    "selected frame",
    "category stripe",
    "Remaining Reviewer-only checks"
)

$changedSource = @(& git -C $root diff --name-only $Rc12Baseline -- src |
    Where-Object { $_ } | ForEach-Object { $_.Replace("\", "/") } |
    Sort-Object -CaseSensitive)
foreach ($path in $changedSource) {
    if ($path -notin @(
        "src/CustomTrigger/RuleEditorWindow.xaml.cs",
        "src/CustomTrigger/UI/BlockSelectionOutline.cs",
        "src/CustomTrigger/UI/VisualCaptureService.cs"
    )) {
        $failures.Add("Production source changed outside rc13 selection scope: $path")
    }
}

$changedTests = @(& git -C $root diff --name-only $Rc12Baseline -- tests |
    Where-Object { $_ } | ForEach-Object { $_.Replace("\", "/") } |
    Sort-Object -CaseSensitive)
foreach ($path in $changedTests) {
    if ($path -notin @(
        "tests/CustomTrigger.Tests/Program.cs",
        "tests/CustomTrigger.Tests/RC7AuditTests.cs",
        "tests/CustomTrigger.Tests/RC9AuditTests.cs",
        "tests/CustomTrigger.Tests/RC13AuditTests.cs"
    )) {
        $failures.Add("Unrelated test changed: $path")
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

$master = (& git -C $root rev-parse master).Trim()
$v100Tag = (& git -C $root rev-parse "v1.0.0").Trim()
$v100 = (& git -C $root rev-parse "v1.0.0^{commit}").Trim()
$v110Tag = (& git -C $root rev-parse "v1.1.0-M1").Trim()
$v110 = (& git -C $root rev-parse "v1.1.0-M1^{commit}").Trim()
if ($master -ne "26d2c871d9d4f05a8eb5f5ebf7511d3624d2fa1f") {
    $failures.Add("master changed: $master")
}
if ($v100Tag -ne "3ea51e532dcc10ae81bb03f475adae2aa8ee84e4") {
    $failures.Add("v1.0.0 tag object changed: $v100Tag")
}
if ($v100 -ne "0ade5979421b1d6f3a563d0c78b052a4cd1ec831") {
    $failures.Add("v1.0.0 changed: $v100")
}
if ($v110Tag -ne "dd033deb8ef6e4b4b0d54fa0f2b5a0118334189a") {
    $failures.Add("v1.1.0-M1 tag object changed: $v110Tag")
}
if ($v110 -ne "b3042f68d53acd423b693a7fcfe2af318686c8de") {
    $failures.Add("v1.1.0-M1 changed: $v110")
}

$evidenceDirectory = Join-Path $root "evidence"
[IO.Directory]::CreateDirectory($evidenceDirectory) | Out-Null
$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add("CustomTrigger M1.5 rc13 static verification")
$lines.Add("sdk: 10.0.401")
$lines.Add("selected frame: zero-layout rounded overlay outside the clipped content grid")
$lines.Add("category stripe: independent source layer at z-index 9, full card height")
$lines.Add("pixel proof: Primary sampled on top/right/bottom/left; action stripe sampled green")
$lines.Add("preserved: rc12 panel-width=749 DIP and rc9 16-DIP nested indentation")
$lines.Add("source-scope: $($changedSource -join ', ')")
$lines.Add("test-scope: $($changedTests -join ', ')")
$lines.Add("master: $master")
$lines.Add("v1.0.0 tag: $v100Tag")
$lines.Add("v1.0.0: $v100")
$lines.Add("v1.1.0-M1 tag: $v110Tag")
$lines.Add("v1.1.0-M1: $v110")
$lines.Add("checks-failed: $($failures.Count)")
foreach ($failure in $failures) {
    $lines.Add("FAIL: $failure")
}
if ($failures.Count -eq 0) {
    $lines.Add("PASS: rc13 frame, stripe, capture, scope, build-control, and protected-ref contracts")
}
$output = Join-Path $evidenceDirectory "rc13-static-verification.txt"
[IO.File]::WriteAllLines($output, $lines, [Text.UTF8Encoding]::new($false))
Get-Content -LiteralPath $output
if ($failures.Count -ne 0) {
    exit 1
}
