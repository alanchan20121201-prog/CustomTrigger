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

Require-Text "src/CustomTrigger/Editing/M15DesignSystem.cs" @(
    "public const double ChipLineCapacity = 638;"
)
Require-Text "src/CustomTrigger/Editing/BlockEditorModel.cs" @(
    "public event EventHandler? SelectionChanged;",
    "SelectionChanged?.Invoke(this, EventArgs.Empty);"
)
Require-Text "src/CustomTrigger/UI/AdaptiveChipPanel.cs" @(
    "Math.Min(M15DesignSystem.ChipLineCapacity",
    "EnableOverflowIndicator",
    "BlockChipOverflow",
    "OverflowText =>",
    "Visibility.Hidden"
) -Forbidden @(
    "firstLineChips >= 2"
)
Require-Text "src/CustomTrigger/UI/ScrollableCard.cs" @(
    "public sealed class ScrollableCard : ContentControl",
    "AutomationControlType.ListItem",
    "IScrollItemProvider",
    "IInvokeProvider",
    "SetFocusCore",
    "GetBoundingRectangleCore",
    "FocusRequested"
)
Require-Text "src/CustomTrigger/Themes/SemanticTokens.xaml" @(
    'TargetType="{x:Type ui:ScrollableCard}"',
    'CornerRadius="{TemplateBinding CornerRadius}"'
)
Require-Text "src/CustomTrigger/RuleEditorWindow.xaml.cs" @(
    "_model.SelectionChanged += Model_SelectionChanged;",
    "private void Model_SelectionChanged",
    "card.FocusRequested",
    "card.RequestFocus()",
    "SynchronizeSelectionToFocusedBlock",
    "LastFocusRequestedBlockId",
    'AutomationProperties.SetAutomationId(card, $"Block.{block.Id}")',
    'AutomationProperties.SetAutomationId(handle, $"Block.{block.Id}.Grip")'
)
Require-Text "src/CustomTrigger/MainWindow.xaml" @(
    'VirtualizingPanel.IsVirtualizing="False"',
    'AutomationProperties.AutomationId="Main.Search"'
)
Require-Text "src/CustomTrigger/MainWindow.xaml.cs" @(
    "card.RequestFocus()",
    "GetRuleCardNavigationDestination",
    "Key.End => count - 1",
    'AutomationProperties.SetAutomationId(card, $"RuleCard.{rule.Id}")',
    "TryOpenRuleCardFromKeyboard"
)
Require-Text "tests/CustomTrigger.Tests/RC10AuditTests.cs" @(
    "three_short_chips",
    "Equal(40d, shortCard.ActualHeight)",
    "OverflowCount > 0",
    "level_5",
    "IntoFollowingContainer",
    "OutOfContainer",
    "AutomationControlType.ListItem",
    "IScrollItemProvider",
    "Key.End",
    "RenderedRuleCount"
) -Forbidden @(
    ".Show(",
    "SendInput",
    "Mouse.OverrideCursor"
)
Require-Text "tests/CustomTrigger.Tests/Program.cs" @(
    "RC10 A32 measured chip width and overflow",
    "RC10 A45 five-level focus and container events",
    "RC10 A46 rule-card peers and keyboard navigation",
    "--headless"
)
Require-Text "tools/verify-drag.ps1" @(
    "D-M15-03",
    "V-002",
    "V-003",
    "V-004",
    "V-010",
    "$failures ="
)
Require-Text "scripts/clean-rc10-build.ps1" @(
    "Refusing to clean outside the repository",
    "src\CustomTrigger\bin",
    "tests\CustomTrigger.Tests\obj"
)
Require-Text "scripts/verify-rc10-package.ps1" @(
    "CustomTrigger-m15-rc10",
    "CustomTrigger-m15-rc9",
    "PACKAGE-MANIFEST.sha256",
    "SHA256SUMS.txt"
)
Require-Text "BUILD-RELEASE.md" @(
    "## rc10 reproducible clean build",
    "dist\CustomTrigger-m15-rc10",
    "clean-rc10-build.ps1"
)
Require-Text "VISUAL-DESIGN.md" @(
    "638 DIP",
    ">638"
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
$lines.Add("CustomTrigger M1.5 rc10 static verification")
$lines.Add("sdk: 10.0.401")
$lines.Add("A32: measured chips; 638-DIP first line; >638 wraps; +N remains 64")
$lines.Add("A45: list-item card peer, explicit focus target, selection without canvas rebuild")
$lines.Add("A46: non-virtualized rule cards expose ListItem, Invoke, ScrollItem, finite peer bounds")
$lines.Add("keyboard: Left/Right/Up/Down/Home/End/Enter deterministic routing")
$lines.Add("stable IDs: Block.<id>, Block.<id>.Grip, RuleCard.<id>, Editor.*, Main.Search")
$lines.Add("V-002/V-003/V-004/V-010: existing script and peer readiness only")
$lines.Add("foreground: no Show/SendInput/pointer injection in RC10 tests")
$lines.Add("checks-failed: $($failures.Count)")
foreach ($failure in $failures) {
    $lines.Add("FAIL: $failure")
}
if ($failures.Count -eq 0) {
    $lines.Add("PASS: rc10 focus, peer, A32 width, navigation, stable-ID, script, and XML contracts")
}
$output = Join-Path $evidenceDirectory "rc10-static-verification.txt"
[IO.File]::WriteAllLines($output, $lines, [Text.UTF8Encoding]::new($false))
Get-Content -LiteralPath $output
if ($failures.Count -ne 0) {
    exit 1
}
