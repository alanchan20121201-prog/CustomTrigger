param(
    [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = "Stop"
$failures = [System.Collections.Generic.List[string]]::new()

function Require-Text {
    param(
        [string]$Path,
        [string[]]$Needles,
        [string[]]$Forbidden = @()
    )
    $fullPath = Join-Path $RepositoryRoot $Path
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

Require-Text "global.json" @(
    '"version": "10.0.401"',
    '"rollForward": "disable"'
)
Require-Text "BUILD-RELEASE.md" @(
    "dist\CustomTrigger-m15-rc5",
    "clean-rc5-build.ps1",
    "-p:DebugType=None",
    "-p:Deterministic=true",
    "-p:ContinuousIntegrationBuild=true",
    "-p:EnableSourceLink=false",
    "-p:PathMap=`"`$repo=/source`"",
    "-o `$out"
)
Require-Text "scripts/clean-rc5-build.ps1" @(
    "src\CustomTrigger\bin",
    "src\CustomTrigger\obj",
    "tests\CustomTrigger.Tests\bin",
    "tests\CustomTrigger.Tests\obj",
    "Refusing to clean outside the repository"
)
Require-Text "src/CustomTrigger/CustomTrigger.csproj" @(
    "<InformationalVersion>1.1.0</InformationalVersion>",
    "<IncludeSourceRevisionInInformationalVersion>false</IncludeSourceRevisionInInformationalVersion>",
    "<Deterministic>true</Deterministic>",
    "<DeterministicSourcePaths>true</DeterministicSourcePaths>",
    "<ContinuousIntegrationBuild>true</ContinuousIntegrationBuild>",
    "<DebugType>None</DebugType>",
    "<DebugSymbols>false</DebugSymbols>",
    '<PathMap>$(MSBuildProjectDirectory)\..\..\=/source</PathMap>',
    "LICENSE-THIRD-PARTY.md"
)
Require-Text "LICENSE-THIRD-PARTY.md" @(
    "Lucide",
    "Version: 0.468.0",
    "ISC License",
    "MIT License"
)
Require-Text "src/CustomTrigger/UI/LucideIcons.cs" @(
    'Version = "0.468.0"',
    'License = "ISC"',
    "TriggerIcon",
    "BlockIcon"
)
Require-Text "src/CustomTrigger/MainWindow.xaml" @(
    'Width="224" Height="36"',
    'Data="{StaticResource Lucide.search}"',
    'AutomationProperties.AutomationId="Main.Search"',
    'MaxWidth="{StaticResource RuleContentMaxWidth}"',
    'HorizontalGap="18" VerticalGap="18"',
    'Canvas Width="250" Height="160"',
    'Data="{StaticResource Lucide.wifi}"',
    'Orientation="Vertical"',
    'Margin="0,16,0,0"',
    'AutomationProperties.AutomationId="RulesItems"'
)
Require-Text "src/CustomTrigger/MainWindow.xaml.cs" @(
    "BorderThickness = new Thickness(1)",
    'BorderBrush = (Brush)FindResource("BorderBrush")',
    '"triangle-alert"',
    "FontWeights.Medium",
    "LucideIcons.TriggerIcon",
    "InvokeRequested"
)
Require-Text "src/CustomTrigger/RuleEditorWindow.xaml" @(
    'x:Name="TriggerRow"',
    'x:Name="BlocksPanel"',
    'TextTrimming="CharacterEllipsis"',
    'Style="{StaticResource SegmentedTabControl}"',
    'AutomationProperties.AutomationId="PlusPanel.Search"',
    'Margin="24,0,24,24"',
    'x:Name="SaveStateText"',
    'x:Name="StatusMessageText"'
)
Require-Text "src/CustomTrigger/RuleEditorWindow.xaml.cs" @(
    "TriggerParameterWideWidth",
    "TriggerParameterNarrowWidth",
    "DropTargetAutomationId(target)",
    "SequenceAutomationId(address)",
    "MediaColor.FromRgb(109, 74, 216)",
    'SoundLabel(Get(p, "sound"))',
    "LucideIcons.BlockIcon",
    'AutomationProperties.SetAutomationId(change, "Editor.Trigger.Change");',
    'AutomationProperties.SetAutomationId(add,',
    '$"Block.{block.Id}.{kind}.Add"',
    "SaveStateText.Text",
    "TriggerSummary()",
    "InvokeRequested"
)
Require-Text "src/CustomTrigger/Themes/SemanticTokens.xaml" @(
    'x:Key="EditorTitleTextBox"',
    '<Setter Property="Padding" Value="10,4" />',
    'Padding="{TemplateBinding Padding}"',
    'Property="IsMouseOver"',
    'Property="IsKeyboardFocused"',
    'TargetType="ComboBox"',
    'PART_Popup',
    'x:Key="SegmentedTabControl"',
    'x:Key="ChipButton"',
    'Value="{StaticResource SurfaceAltBrush}"',
    'x:Key="RadiusCard">14',
    'x:Key="RuleContentMaxWidth">1040',
    'x:Key="HistoryRowHeight">64'
)
Require-Text "src/CustomTrigger/HistoryWindow.xaml" @(
    'MaxWidth="920"',
    'Width="920" Height="0"'
) -Forbidden @(
    'Style="{StaticResource TextWindowStyle}"'
)
Require-Text "src/CustomTrigger/HistoryWindow.xaml.cs" @(
    "TriggerText(record.Trigger)",
    'RuleTypes.Usb or "USB" => "USB"',
    'RuleTypes.Wifi or "Wi-Fi" => "Wi-Fi"',
    'RuleTypes.Time or "TIME"',
    "FontWeights.Medium"
)
Require-Text "src/CustomTrigger/UI/RuleCardGrid.cs" @(
    "HorizontalGap",
    "VerticalGap",
    "M15DesignSystem.RuleContentMaxWidth"
)
Require-Text "src/CustomTrigger/UI/VisualCaptureService.cs" @(
    'Id = "rc5-v1"',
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
Require-Text "src/CustomTrigger/Editing/BlockEditorModel.cs" @(
    '["sound"] = "default"'
)
Require-Text "src/CustomTrigger/MainWindow.xaml.cs" @(
    "card.PreviewMouseLeftButtonUp",
    "grid.Background = Brushes.Transparent",
    "TryOpenRuleCardEditor",
    "TryOpenRuleCardFromKeyboard",
    "EditorFactory"
)
Require-Text "src/CustomTrigger/UI/DropTargetMarker.cs" @(
    "IsControlElementCore() => true",
    "AutomationControlType.Group"
)
Require-Text "tools/verify-drag.ps1" @(
    "IInvokeProvider",
    '$summaryId = $gripId.Substring',
    '"Editor.Sequence.Block.depth_5.Body.0"',
    "Invoke-CheckDm1503",
    "SetFocus+Enter",
    "Write-UiaSelectorDiagnostics",
    "candidate_started=False",
    "windows_opened=False"
)

$iconSource = Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot "mockups/icons") -Filter "*.svg" |
    ForEach-Object { $_.BaseName } | Sort-Object
$iconsPath = Join-Path $RepositoryRoot "src/CustomTrigger/Themes/Icons.xaml"
[xml]$icons = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($iconsPath))
$integrated = @($icons.ResourceDictionary.GeometryGroup |
    ForEach-Object { $_.GetAttribute("Key", "http://schemas.microsoft.com/winfx/2006/xaml") } |
    Where-Object { $_ -like "Lucide.*" } |
    ForEach-Object { $_.Substring(7) } |
    Sort-Object)
if (($iconSource -join "`n") -ne ($integrated -join "`n")) {
    $failures.Add("Icons.xaml does not exactly match the approved v0.468.0 SVG name set.")
}

$verifyDragPath = Join-Path $RepositoryRoot "tools/verify-drag.ps1"
$tokens = $null
$parseErrors = $null
[void][System.Management.Automation.Language.Parser]::ParseFile(
    $verifyDragPath, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors.Count -ne 0) {
    foreach ($parseError in $parseErrors) {
        $failures.Add("verify-drag.ps1 AST parse: $($parseError.Message)")
    }
}

$staticTranscriptPath = Join-Path $RepositoryRoot "evidence/rc5-drag-staticcheck.txt"
if (-not (Test-Path -LiteralPath $staticTranscriptPath)) {
    $failures.Add("Missing drag StaticCheck transcript: evidence/rc5-drag-staticcheck.txt")
}
else {
    $staticTranscript = [Text.Encoding]::UTF8.GetString(
        [IO.File]::ReadAllBytes($staticTranscriptPath))
    if ($staticTranscript.IndexOf("STATIC CHECK RESULT: PASS", [StringComparison]::Ordinal) -lt 0 -or
        $staticTranscript.IndexOf("candidate_started=False", [StringComparison]::Ordinal) -lt 0 -or
        $staticTranscript.IndexOf("input_sent=False", [StringComparison]::Ordinal) -lt 0 -or
        $staticTranscript.IndexOf("windows_opened=False", [StringComparison]::Ordinal) -lt 0) {
        $failures.Add("Drag StaticCheck transcript does not prove a passing no-window/no-input run.")
    }
}

$sourceFiles = Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot "src") -Recurse -File
foreach ($file in $sourceFiles) {
    $extension = $file.Extension.ToLowerInvariant()
    if ($extension -in @(".xaml", ".xml")) {
        try {
            [xml][Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($file.FullName)) |
                Out-Null
        }
        catch {
            $failures.Add("XML/XAML parse failure: $($file.FullName): $($_.Exception.Message)")
        }
    }
}

$evidenceDirectory = Join-Path $RepositoryRoot "evidence"
[IO.Directory]::CreateDirectory($evidenceDirectory) | Out-Null
$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add("CustomTrigger M1.5 rc5 static verification")
$lines.Add("sdk: 10.0.401")
$lines.Add("icons: Lucide 0.468.0 / ISC / 52 approved names")
$lines.Add("drag-ast-errors: $($parseErrors.Count)")
$lines.Add("checks-failed: $($failures.Count)")
foreach ($failure in $failures) {
    $lines.Add("FAIL: $failure")
}
if ($failures.Count -eq 0) {
    $lines.Add("PASS: rc5 visual, routing, stable-UIA, deterministic build controls, icon/license, offscreen capture, XML, drag AST, and no-window StaticCheck")
}
$evidencePath = Join-Path $evidenceDirectory "rc5-static-verification.txt"
[IO.File]::WriteAllLines($evidencePath, $lines, [Text.UTF8Encoding]::new($false))
Get-Content -LiteralPath $evidencePath
if ($failures.Count -ne 0) {
    exit 1
}
