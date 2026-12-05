param(
    [string]$Baseline = "cf2922abd1704b574632f78360e6db4a329c4c94"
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

Require-Text -Path "src/CustomTrigger/Themes/SemanticTokens.xaml" -Needles @(
    '#FFF4F5F8',
    '#FFE6E9EF',
    '#FFEEF0F5',
    '#FF2563EB',
    'BlockRowHeight">40',
    'BlockColumnGap">6',
    'ChipHeight">20',
    'FieldHeight">32',
    'IndentStep">16',
    'PanelWidth">560',
    'EditorContentMaxWidth">920',
    'RadiusBlock">10',
    'RadiusCard">14',
    'RadiusPanel">16',
    'BorderThickness="2"'
)

Require-Text -Path "src/CustomTrigger/MainWindow.xaml" -Needles @(
    'Width="1180"',
    'Height="760"',
    'MinWidth="900"',
    'MinHeight="600"',
    'MaxWidth="1040"',
    'HorizontalScrollBarVisibility="Disabled"',
    'Main.Empty.Templates'
) -Forbidden @(
    'TemplatePanel',
    'Width="280"'
)

Require-Text -Path "src/CustomTrigger/RuleEditorWindow.xaml" -Needles @(
    'Width="1180"',
    'Height="760"',
    'MinWidth="900"',
    'MinHeight="600"',
    'MaxWidth="{StaticResource EditorContentMaxWidth}"',
    'Background="#570F172A"',
    'KeyboardNavigation.TabNavigation="Cycle"',
    'AutomationProperties.Name=',
    'AutomationProperties.AutomationId="PlusPanel.Search"',
    'Padding="12" Margin="0,4,0,0"',
    '<TabControl x:Name="PanelTabs"'
) -Forbidden @(
    'Width="280"'
)

Require-Text -Path "src/CustomTrigger/RuleEditorWindow.xaml.cs" -Needles @(
    'TriggerRow.Height = HasSelectedTrigger ? 40 : 44',
    'Height = expanded ? double.NaN : M15DesignSystem.BlockRowHeight',
    'Style = (Style)FindResource("ChipButton")',
    '_triggerChipButtons.Add(chip)',
    'FindVisualChild<TextBox>(TriggerParamsContentPanel)?.Focus()',
    'FocusTriggerChip(_activeTriggerChipIndex)',
    'AutomationProperties.SetName(chip',
    'AutomationProperties.SetAutomationId(chip',
    'M15DesignSystem.BlockAutomationName',
    'TemplatesTab.IsEnabled = IsBlankCanvas'
)

Require-Text -Path "src/CustomTrigger/HistoryWindow.xaml.cs" -Needles @(
    'Height = M15DesignSystem.HistoryRowHeight',
    'Height = M15DesignSystem.HistoryStepHeight',
    'HistoryViewLogic.Filter',
    'TextSecondaryBrush'
)

$protectedPaths = @(
    "src/CustomTrigger/App.xaml.cs",
    "src/CustomTrigger/Models/RuleModels.cs",
    "src/CustomTrigger/Services/RuleRepository.cs",
    "src/CustomTrigger/Services/RuleValidator.cs",
    "src/CustomTrigger/Services/RunLogStore.cs",
    "src/CustomTrigger/Execution/RuleExecutionService.cs",
    "src/CustomTrigger/Triggers",
    "src/CustomTrigger/UI/TrayIconService.cs"
)
& git -C $root diff --quiet $Baseline -- @protectedPaths
if ($LASTEXITCODE -ne 0) {
    $failures.Add("Protected M1 behavior source changed relative to $Baseline.")
}

$head = (& git -C $root rev-parse HEAD).Trim()
$master = (& git -C $root rev-parse master).Trim()
$v100 = (& git -C $root rev-parse "v1.0.0^{commit}").Trim()
$designCommit = (& git -C $root rev-parse "941bdec^{commit}").Trim()

$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add("CustomTrigger M1.5 static verification")
$lines.Add("Generated: $([DateTimeOffset]::Now.ToString('O'))")
$lines.Add("HEAD: $head")
$lines.Add("master: $master")
$lines.Add("v1.0.0: $v100")
$lines.Add("frozen-design: $designCommit")
$lines.Add("protected-baseline: $Baseline")
$lines.Add("checks-failed: $($failures.Count)")
foreach ($failure in $failures) {
    $lines.Add("FAIL: $failure")
}
if ($failures.Count -eq 0) {
    $lines.Add("PASS: tokens, layout, chip-only parameters, panel scrim, history dimensions, protected source, and ref identities")
}

$evidenceDir = Join-Path $root "evidence"
New-Item -ItemType Directory -Path $evidenceDir -Force | Out-Null
$evidencePath = Join-Path $evidenceDir "m15-static-verification.txt"
Set-Content -LiteralPath $evidencePath -Value $lines -Encoding UTF8
Get-Content -LiteralPath $evidencePath
if ($failures.Count -ne 0) {
    exit 1
}
