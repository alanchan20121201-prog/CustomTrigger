param(
    [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$Rc11Baseline = "4ba00eae8f4dbc0118e1d924edc644e4393a51f2"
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

Require-Text "src/CustomTrigger/UI/AdaptiveChipPanel.cs" @(
    "private UIElement? TitleElement",
    "FirstOrDefault(child => !ReferenceEquals(child, _overflowIndicator))",
    "ReferenceEquals(chip, title)",
    "ReferenceEquals(chip, _overflowIndicator)",
    "M15DesignSystem.BlockRowHeight",
    "M15DesignSystem.BlockRowMaxHeight"
)
Require-Text "tests/CustomTrigger.Tests/RC12AuditTests.cs" @(
    "Rc12FixtureEditorWidth = 900",
    "Rc12FixtureEditorHeight = 600",
    "ordinaryTitle.X, overflowTitle.X",
    "overflowBounds.X >= overflow.Panel.ActualWidth / 2",
    "overflowBounds.Y >= M15DesignSystem.MinimumHitTarget",
    "overflowVisualBounds.IntersectsWith",
    "Equal(Visibility.Visible, overflowIndicator.Visibility)",
    "row-height=40/64"
) -Forbidden @(
    ".Show(",
    "SendInput",
    "Mouse.OverrideCursor"
)
Require-Text "tests/CustomTrigger.Tests/Program.cs" @(
    "RC12 D-M15-04 overflow title-slot isolation",
    "--headless"
)
Require-Text "scripts/clean-rc12-build.ps1" @(
    "Refusing to clean outside the repository",
    "src\CustomTrigger\bin",
    "tests\CustomTrigger.Tests\obj"
)
Require-Text "scripts/verify-rc12-repro.ps1" @(
    "byte_identical",
    "Publish-Clean",
    "scripts/clean-rc12-build.ps1"
)
Require-Text "scripts/verify-rc12-package.ps1" @(
    "CustomTrigger-m15-rc12",
    "CustomTrigger-m15-rc11",
    "PACKAGE-MANIFEST.sha256",
    "SHA256SUMS.txt"
)
Require-Text "BUILD-RELEASE.md" @(
    "## rc12 reproducible clean build",
    "dist\CustomTrigger-m15-rc12",
    "clean-rc12-build.ps1"
)
Require-Text "RC12-VERIFICATION.md" @(
    "D-M15-04",
    "Root cause",
    "frozen",
    "Remaining Reviewer-only checks"
)

$changedSource = @(& git -C $root diff --name-only $Rc11Baseline -- src |
    Where-Object { $_ } | ForEach-Object { $_.Replace("\", "/") } |
    Sort-Object -CaseSensitive)
if (($changedSource -join "`n") -ne
    "src/CustomTrigger/UI/AdaptiveChipPanel.cs") {
    $failures.Add("Production source changed outside D-M15-04: $($changedSource -join ', ')")
}

$changedTests = @(& git -C $root diff --name-only $Rc11Baseline -- tests |
    Where-Object { $_ } | ForEach-Object { $_.Replace("\", "/") } |
    Sort-Object -CaseSensitive)
foreach ($path in $changedTests) {
    if ($path -notin @(
        "tests/CustomTrigger.Tests/Program.cs",
        "tests/CustomTrigger.Tests/RC12AuditTests.cs"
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
$lines.Add("CustomTrigger M1.5 rc12 static verification")
$lines.Add("sdk: 10.0.401")
$lines.Add("D-M15-04: title resolved by identity, never by visual-child index")
$lines.Add("D-M15-04: +N is positioned only on the right half of the second row")
$lines.Add("D-M15-04: frozen 900x600 headless fixture checks title/chip geometry")
$lines.Add("source-scope: $($changedSource -join ', ')")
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
    $lines.Add("PASS: D-M15-04 scope, layout, rc12 controls, protected refs, and XML/XAML")
}
$output = Join-Path $evidenceDirectory "rc12-static-verification.txt"
[IO.File]::WriteAllLines($output, $lines, [Text.UTF8Encoding]::new($false))
Get-Content -LiteralPath $output
if ($failures.Count -ne 0) {
    exit 1
}
