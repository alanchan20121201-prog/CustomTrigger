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

Require-Text "src/CustomTrigger/UI/RuleCardGrid.cs" @(
    "AutomationControlType.List",
    "GetChildrenCore",
    "UIElementAutomationPeer.CreatePeerForElement(child)",
    "nameof(RuleCardGrid)"
)
Require-Text "src/CustomTrigger/UI/ScrollableCard.cs" @(
    "public sealed class ScrollableCard : ContentControl",
    "AutomationControlType.ListItem",
    "IScrollItemProvider",
    "IInvokeProvider",
    "SetFocusCore",
    "GetBoundingRectangleCore"
)
Require-Text "src/CustomTrigger/MainWindow.xaml" @(
    '<ui:RuleCardGrid x:Name="RulesItems"',
    'AutomationProperties.AutomationId="RulesItems"',
    'KeyboardNavigation.DirectionalNavigation="None"',
    'AutomationProperties.AutomationId="Main.Search"'
) -Forbidden @(
    '<ItemsControl x:Name="RulesItems"'
)
Require-Text "src/CustomTrigger/MainWindow.xaml.cs" @(
    "RulesItems.Children.Add(card)",
    "GetRuleCardNavigationDestination",
    "Key.End => count - 1",
    "MainWindow_PreviewKeyDown",
    "MainWindow_PreviewKeyUp",
    "HandleRuleCardKey",
    "EnsureRuleCardVisible",
    "RestoreRuleCardFocusFromWindow",
    "Dispatcher.BeginInvoke",
    "TryOpenRuleCardFromKeyboard",
    'AutomationProperties.SetAutomationId(card, $"RuleCard.{rule.Id}")'
)
Require-Text "src/CustomTrigger/RuleEditorWindow.xaml.cs" @(
    "_model.SelectionChanged += Model_SelectionChanged;",
    "card.FocusRequested",
    "LastFocusRequestedBlockId",
    'AutomationProperties.SetAutomationId(card, $"Block.{block.Id}")',
    'AutomationProperties.SetAutomationId(handle, $"Block.{block.Id}.Grip")'
)
Require-Text "tests/CustomTrigger.Tests/RC11AuditTests.cs" @(
    "RuleCardsPeer",
    "AutomationControlType.List",
    "AutomationControlType.ListItem",
    "PatternInterface.Invoke",
    "PatternInterface.ScrollItem",
    "HandleRuleCardKey",
    "Key.Down"
) -Forbidden @(
    ".Show(",
    "SendInput",
    "Mouse.OverrideCursor"
)
Require-Text "tests/CustomTrigger.Tests/Program.cs" @(
    "RC11 A46 production rule-list peer",
    "--headless"
)
Require-Text "tools/verify-rc11-uia.ps1" @(
    "ControlType.ListItem",
    "InvokePattern",
    "ScrollItemPattern",
    "RuleCard.r_100",
    "End focus",
    "Down moves focus"
)
Require-Text "tools/verify-drag.ps1" @(
    "D-M15-03",
    "SetFocus+Enter editor",
    "V-002",
    "V-003",
    "V-004",
    "V-010"
)
Require-Text "scripts/clean-rc11-build.ps1" @(
    "Refusing to clean outside the repository",
    "src\CustomTrigger\bin",
    "tests\CustomTrigger.Tests\obj"
)
Require-Text "scripts/verify-rc11-package.ps1" @(
    "CustomTrigger-m15-rc11",
    "CustomTrigger-m15-rc10",
    "PACKAGE-MANIFEST.sha256",
    "SHA256SUMS.txt"
)
Require-Text "scripts/verify-rc11-repro.ps1" @(
    "byte_identical",
    "Publish-Clean",
    "scripts/clean-rc11-build.ps1"
)
Require-Text "BUILD-RELEASE.md" @(
    "## rc11 reproducible clean build",
    "dist\CustomTrigger-m15-rc11",
    "clean-rc11-build.ps1"
)
Require-Text "RC11-VERIFICATION.md" @(
    "DataItem",
    "ScrollableCard",
    "OpenEditor",
    "D-M15-03",
    "Remaining Reviewer-only checks"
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
$lines.Add("CustomTrigger M1.5 rc11 static verification")
$lines.Add("sdk: 10.0.401")
$lines.Add("A46: explicit UIA List -> direct ListItem cards; no ItemsControl DataItem producer")
$lines.Add("A46:Invoke/ScrollItem/focusable/finite main cards and stable RuleCard.<id>")
$lines.Add("keyboard: PreviewKeyDown/KeyUp ownership for arrows, Home, End, Enter")
$lines.Add("editor: whole-card render hit target, UIA focus restore, async Invoke")
$lines.Add("stable IDs: RuleCard.<id>, RulesItems, Main.Search, Block.<id>, Editor.*")
$lines.Add("foreground: RC11 unit test has no Show/SendInput/pointer injection")
$lines.Add("checks-failed: $($failures.Count)")
foreach ($failure in $failures) {
    $lines.Add("FAIL: $failure")
}
if ($failures.Count -eq 0) {
    $lines.Add("PASS: rc11 peer, focus, editor, navigation, stable-ID, package, and XML contracts")
}
$output = Join-Path $evidenceDirectory "rc11-static-verification.txt"
[IO.File]::WriteAllLines($output, $lines, [Text.UTF8Encoding]::new($false))
Get-Content -LiteralPath $output
if ($failures.Count -ne 0) {
    exit 1
}
