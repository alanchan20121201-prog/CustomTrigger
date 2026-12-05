param(
    [string]$ProtectedBaseline = "cf2922abd1704b574632f78360e6db4a329c4c94",
    [string]$FrozenDesign = "a88cf67"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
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
    $text = Get-Content -LiteralPath $fullPath -Raw -Encoding UTF8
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

Require-Text -Path "DESIGN.md" -Needles @(
    "v1.10",
    "M15-A47"
)
Require-Text -Path "VISUAL-DESIGN.md" -Needles @(
    "v1.6",
    "### 4.3",
    "### 4.4",
    "| M15-A47 |",
    "| M15-A57 |",
    "tooltip"
)
Require-Text -Path "mockups/MOCKUP-WPF-MAPPING.md" -Needles @(
    "### 8.4",
    '`TranslateTransform Y=-1`',
    "Margin=0,0,0,56"
)
Require-Text -Path "mockups/RC3-AUDIT.md" -Needles @(
    "## 1.",
    "## 7.",
    "## 9."
)

Require-Text -Path "src/CustomTrigger/Themes/SemanticTokens.xaml" -Needles @(
    "Segoe UI Variable Text, Segoe UI, Microsoft JhengHei UI, Microsoft JhengHei, Microsoft YaHei UI, Microsoft YaHei",
    "#FF68707E",
    "#FF0F7A52",
    "TextDisplayStyle",
    "TextMonoStyle",
    "#FFF7F8FB",
    "#FFEEF1F6",
    "#FFF1F3F7",
    "#FFE9EDF3",
    "#FFD3D9E3",
    "#FFFCFDFF",
    "#FFF7F9FC",
    "#FFEEF2F8",
    "#FFD9DFE9",
    "#FFE6EBF3",
    "#FFF9FAFC",
    "#FFF3F5F9",
    "#FFC9CFDA",
    "#FFAEB6C4",
    "#FF98A2B3",
    'Property="Width" Value="8"',
    'Property="MinHeight" Value="32"',
    "ui:MotionBehavior.ButtonPressEnabled",
    'Margin="-2"'
)

Require-Text -Path "src/CustomTrigger/MainWindow.xaml" -Needles @(
    'VirtualizingPanel.IsVirtualizing="False"',
    'AutomationProperties.AutomationId="Main.Search"',
    'Width="250" Height="160"',
    'Margin="0,120,0,120"'
)
Require-Text -Path "src/CustomTrigger/RuleEditorWindow.xaml" -Needles @(
    'MinHeight="40" MaxHeight="64"',
    'MaxHeight="{StaticResource ParamsMaxHeight}"',
    'AutomationProperties.AutomationId="Editor.Save"',
    'AutomationProperties.AutomationId="Editor.Validate"',
    'AutomationProperties.AutomationId="Editor.Test"',
    'AutomationProperties.AutomationId="Editor.Trigger"',
    'Background="#570F172A"',
    'Height="40" MaxWidth="480"',
    'Opacity="0.6"',
    'ScaleX="1.01"',
    'VirtualizingPanel.IsVirtualizing="False"'
)
Require-Text -Path "src/CustomTrigger/RuleEditorWindow.xaml.cs" -Needles @(
    'AutomationProperties.SetAutomationId(handle, $"Block.{block.Id}.Grip");',
    "KeyboardMoveDirection.IntoFollowingContainer",
    "RaiseNotificationEvent",
    "ToolTipService.SetShowOnDisabled",
    "SetTriggerParametersVisible",
    "timings.ChipOpen",
    "closeTimings.ChipClose",
    "AnimatePlusPanelOpen",
    "MotionPreferences.ToastDuration",
    "StrokeDashArray = new DoubleCollection([2, 2])",
    "source.Opacity = 0.4"
)
Require-Text -Path "src/CustomTrigger/Editing/BlockEditorModel.cs" -Needles @(
    "RuleTypes.TerminalActionTypes",
    "MoveIntoFollowingContainerByKeyboard",
    "{MaximumNestedDepth}"
)
Require-Text -Path "src/CustomTrigger/UI/MotionPreferences.cs" -Needles @(
    "TimeSpan.FromMilliseconds(120)",
    "TimeSpan.FromMilliseconds(80)",
    "TimeSpan.FromMilliseconds(140)",
    "TimeSpan.FromMilliseconds(180)",
    "TimeSpan.FromMilliseconds(2600)",
    "CUSTOMTRIGGER_REDUCE_MOTION",
    "ClientAreaAnimation"
)
Require-Text -Path "src/CustomTrigger/UI/RuleVisualPalette.cs" -Needles @(
    '"blue"', '"cyan"', '"purple"', '"amber"', '"green"',
    "0x25, 0x63, 0xEB",
    "0x0E, 0x74, 0x90",
    "0x6D, 0x4A, 0xD8",
    "0xB4, 0x53, 0x09",
    "0x0F, 0x7A, 0x52"
)
Require-Text -Path "src/CustomTrigger/UI/ScrollableCard.cs" -Needles @(
    "IScrollItemProvider",
    "ScrollItem",
    "BringIntoView"
)
Require-Text -Path "src/CustomTrigger/UI/VisualCaptureService.cs" -Needles @(
    "RenderTargetBitmap",
    "fixtureSha256=",
    "mode=offscreen-render-target-bitmap",
    '"01-main"', '"02-empty"', '"03-editor-collapsed"',
    '"04-editor-expanded"', '"05-plus-panel"', '"06-history"',
    '"07-dialog"', '"08-toast"'
)
Require-Text -Path "src/CustomTrigger/App.xaml.cs" -Needles @(
    '"--capture"',
    '"--capture-commit"',
    "VisualCaptureService.Capture"
)
Require-Text -Path "tools/verify-drag.ps1" -Needles @(
    '$script:blockGripAutomationIdPrefix = "Block."',
    '$script:blockGripAutomationIdSuffix = ".Grip"',
    '$button.Current.AutomationId'
) -Forbidden @(
    "blockGripNamePrefix"
)

# Design snapshots must be exact frozen copies, not reinterpretations.
foreach ($path in @(
    "DESIGN.md",
    "VISUAL-DESIGN.md",
    "mockups/MOCKUP-WPF-MAPPING.md",
    "mockups/RC3-AUDIT.md"
)) {
    $working = (git -C $root hash-object -- $path).Trim()
    $frozen = (git -C $root rev-parse "${FrozenDesign}:$path").Trim()
    if ($working -ne $frozen) {
        $failures.Add("$path does not exactly match frozen baseline $FrozenDesign.")
    }
}

$fontExtensions = @(".ttf", ".otf", ".ttc", ".woff", ".woff2")
foreach ($folder in @("src", "dist")) {
    $path = Join-Path $root $folder
    if (Test-Path -LiteralPath $path) {
        Get-ChildItem -LiteralPath $path -Recurse -File |
            Where-Object { $fontExtensions -contains $_.Extension.ToLowerInvariant() } |
            ForEach-Object {
                $failures.Add("Packaged/source font file is forbidden: $($_.FullName)")
            }
    }
}

$protectedPaths = @(
    "src/CustomTrigger/Models/RuleModels.cs",
    "src/CustomTrigger/Services/RuleRepository.cs",
    "src/CustomTrigger/Services/RuleValidator.cs",
    "src/CustomTrigger/Services/RunLogStore.cs",
    "src/CustomTrigger/Execution/RuleExecutionService.cs",
    "src/CustomTrigger/Triggers",
    "src/CustomTrigger/UI/TrayIconService.cs"
)
& git -C $root diff --quiet $ProtectedBaseline -- @protectedPaths
if ($LASTEXITCODE -ne 0) {
    $failures.Add("Protected M1 engine/trigger source changed relative to $ProtectedBaseline.")
}

$head = (& git -C $root rev-parse HEAD).Trim()
$master = (& git -C $root rev-parse master).Trim()
$v100 = (& git -C $root rev-parse "v1.0.0^{commit}").Trim()
$designCommit = (& git -C $root rev-parse "${FrozenDesign}^{commit}").Trim()
$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add("CustomTrigger M1.5 rc3 static verification")
$lines.Add("HEAD: $head")
$lines.Add("master: $master")
$lines.Add("v1.0.0: $v100")
$lines.Add("frozen-design: $designCommit")
$lines.Add("protected-baseline: $ProtectedBaseline")
$lines.Add("checks-failed: $($failures.Count)")
foreach ($failure in $failures) {
    $lines.Add("FAIL: $failure")
}
if ($failures.Count -eq 0) {
    $lines.Add("PASS: frozen docs, A32-A57 tokens/interactions, typography, automation peers, capture harness, no bundled fonts, and protected refs")
}

$evidenceDir = Join-Path $root "evidence"
New-Item -ItemType Directory -Path $evidenceDir -Force | Out-Null
$evidencePath = Join-Path $evidenceDir "m15-static-verification.txt"
Set-Content -LiteralPath $evidencePath -Value $lines -Encoding UTF8
Get-Content -LiteralPath $evidencePath
if ($failures.Count -ne 0) {
    exit 1
}
