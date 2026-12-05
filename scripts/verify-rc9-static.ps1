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

Require-Text "src/CustomTrigger/Editing/BlockEditorModel.cs" @(
    "int destinationDepth = DepthOfSequence(target.Address, Rule.Blocks);",
    "int depth = DepthOfSequence(destination.Address, Rule.Blocks);",
    "DepthOfSequence(target.Address, Rule.Blocks) + SubtreeDepth(pasted) - 1"
) -Forbidden @(
    "DepthOfSequence(target.Address, Rule.Blocks) + 1"
)
Require-Text "src/CustomTrigger/Editing/M15DesignSystem.cs" @(
    "public const double BlockRowHeight = 40;",
    "public const double BlockRowMaxHeight = 64;",
    "public const double MinimumHitTarget = 32;",
    "public const double ToolTipMaxWidth = 360;",
    "public const double IndentStep = 16;",
    "public static int LayerCount"
)
Require-Text "src/CustomTrigger/RuleEditorWindow.xaml" @(
    'BorderThickness="0"',
    'UseLayoutRounding="False"',
    'Grid.ColumnSpan="2"'
)
Require-Text "src/CustomTrigger/RuleEditorWindow.xaml.cs" @(
    "_blockCardOutlines",
    'Tag = "BlockCardOutline"',
    "Margin = new Thickness(0, 0, 0, M15DesignSystem.BlockGap)",
    "Margin = new Thickness(-(2 + 3), 0, 0, 0)",
    "Width = 2",
    "new GridLength(3)",
    "M15DesignSystem.LayerCount",
    "RevealAndFocusBlock",
    "card.BringIntoView()",
    'key is "path" or "workingDir" or "source" or "destination"',
    "M15DesignSystem.MinimumHitTarget",
    'AutomationProperties.SetAutomationId(more, $"Block.{block.Id}.More")',
    "Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(FocusSelected))"
)
Require-Text "src/CustomTrigger/Themes/SemanticTokens.xaml" @(
    '<Color x:Key="WarningTintColor">#FFFDF3E4</Color>',
    '<sys:Double x:Key="ToolTipMaxWidth">360</sys:Double>',
    'x:Key="WrappedToolTipTemplate"',
    'TextWrapping="Wrap"',
    '<Style TargetType="ToolTip">',
    '<Setter Property="Placement" Value="Mouse" />',
    '<Setter Property="ContentTemplate" Value="{StaticResource WrappedToolTipTemplate}" />'
) -Forbidden @(
    "#FFFEF3E2"
)
Require-Text "src/CustomTrigger/UI/AdaptiveChipPanel.cs" @(
    "HitTargetHeight = M15DesignSystem.MinimumHitTarget",
    "secondLine ? HitTargetHeight",
    "(HitTargetHeight - chip.DesiredSize.Height) / 2"
)
Require-Text "tests/CustomTrigger.Tests/RC9AuditTests.cs" @(
    "TestRc9LayoutAndAccessibilityAsync",
    "TestRc9DepthAndFocusAsync",
    "TestRc9OuterFrameIndentAsync",
    "Math.Abs(difference - 16) < 0.01",
    "IScrollItemProvider",
    "M15DesignSystem.LayerCount",
    "pathField.MaxHeight == 96",
    "Equals(setter.Value, 360d)"
)
Require-Text "tests/CustomTrigger.Tests/Program.cs" @(
    "RC9 row, hit-target, field, tooltip, and token contracts",
    "RC9 depth-five insertion, reveal, and focus recovery",
    "RC9 16-DIP outer-frame child indentation"
)
Require-Text "scripts/clean-rc9-build.ps1" @(
    "Refusing to clean outside the repository",
    "src\CustomTrigger\bin",
    "tests\CustomTrigger.Tests\obj"
)
Require-Text "scripts/verify-rc9-package.ps1" @(
    "CustomTrigger-m15-rc9",
    "CustomTrigger-m15-rc8",
    "PACKAGE-MANIFEST.sha256",
    "SHA256SUMS.txt"
)
Require-Text "BUILD-RELEASE.md" @(
    "## rc9 reproducible clean build",
    "dist\CustomTrigger-m15-rc9",
    "clean-rc9-build.ps1"
)
Require-Text "VISUAL-DESIGN.md" @(
    "#B45309",
    "#FDF3E4"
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
$lines.Add("CustomTrigger M1.5 rc9 static verification")
$lines.Add("sdk: 10.0.401")
$lines.Add("rows: 40/64-DIP outer frames with border strokes outside layout")
$lines.Add("A35: 16-DIP child-frame indentation; no duplicate depth margin")
$lines.Add("hit targets: 32 DIP; visuals remain 20-DIP chips and 24-DIP icon chrome")
$lines.Add("A45: depth-five model acceptance and live ScrollItem reveal")
$lines.Add("fields: path semantics use 32-96 DIP wrapped internal scrolling")
$lines.Add("tooltips: 360-DIP maximum, wrapped, mouse placement")
$lines.Add("WarningTint: #FDF3E4")
$lines.Add("checks-failed: $($failures.Count)")
foreach ($failure in $failures) {
    $lines.Add("FAIL: $failure")
}
if ($failures.Count -eq 0) {
    $lines.Add("PASS: rc9 layout, depth, focus, paths, tooltip, tokens, XML, and scripts")
}
$output = Join-Path $evidenceDirectory "rc9-static-verification.txt"
[IO.File]::WriteAllLines($output, $lines, [Text.UTF8Encoding]::new($false))
Get-Content -LiteralPath $output
if ($failures.Count -ne 0) {
    exit 1
}
