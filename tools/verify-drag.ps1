[CmdletBinding()]
param(
    [string]$ExePath = "",
    [ValidateRange(5, 300)]
    [int]$TimeoutSeconds = 30,
    [string]$ConfigPath = "",
    [string]$OutputPath = "",
    [ValidateSet("D-M15-03", "V-001", "V-002", "V-003", "V-004-delete", "V-004-escape", "V-010")]
    [string]$OnlyCheck = "",
    [string[]]$OnlyChecks = @(),
    [switch]$SelfTestOnly,
    [switch]$StaticCheck
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

$script:transcript = New-Object 'System.Collections.Generic.List[string]'
$script:clock = [System.Diagnostics.Stopwatch]::StartNew()
$script:appProcess = $null
$script:configDirectory = $null
$script:configDirectories = New-Object 'System.Collections.Generic.List[string]'
$script:configRoot = $null
$script:outputFullPath = $null
$script:failed = $false
$script:editor = $null
$script:mainWindow = $null
$script:blockGripAutomationIdPrefix = "Block."
$script:blockGripAutomationIdSuffix = ".Grip"
$script:lastMissingSelectorRoot = $null
$script:lastMissingSelectorId = $null

if ($OnlyChecks.Count -eq 1 -and $OnlyChecks[0].Contains(",")) {
    $OnlyChecks = @($OnlyChecks[0].Split(",",
        [StringSplitOptions]::RemoveEmptyEntries) | ForEach-Object { $_.Trim() })
}
$allowedChecks = @(
    "D-M15-03", "V-001", "V-002", "V-003", "V-004-delete", "V-004-escape", "V-010")
foreach ($checkName in $OnlyChecks) {
    if ($allowedChecks -notcontains $checkName) {
        throw "Unknown -OnlyChecks value: $checkName"
    }
}

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
if ([string]::IsNullOrWhiteSpace($ExePath)) {
    $ExePath = Join-Path $repoRoot "dist\CustomTrigger-m1-rc2\CustomTrigger.exe"
}
if (-not [IO.Path]::IsPathRooted($ExePath)) {
    $ExePath = [IO.Path]::GetFullPath((Join-Path (Get-Location).Path $ExePath))
}
if (-not [string]::IsNullOrWhiteSpace($OutputPath) -and
    -not [IO.Path]::IsPathRooted($OutputPath)) {
    $OutputPath = [IO.Path]::GetFullPath((Join-Path (Get-Location).Path $OutputPath))
}
$script:outputFullPath = $OutputPath

function Write-Log {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Message
    )

    $line = "[{0,9:N1} ms] {1}" -f $script:clock.Elapsed.TotalMilliseconds, $Message
    $script:transcript.Add($line)
    [Console]::Out.WriteLine($line)
}

function Write-TranscriptFile {
    if ([string]::IsNullOrWhiteSpace($script:outputFullPath)) {
        return
    }

    $parent = [IO.Path]::GetDirectoryName($script:outputFullPath)
    if (-not [string]::IsNullOrWhiteSpace($parent)) {
        [IO.Directory]::CreateDirectory($parent) | Out-Null
    }
    [IO.File]::WriteAllLines(
        $script:outputFullPath,
        $script:transcript,
        (New-Object Text.UTF8Encoding($true)))
}

function Format-Rect {
    param($Rect)

    if ($null -eq $Rect -or $Rect.IsEmpty) {
        return "empty"
    }
    return ("x={0:N1},y={1:N1},w={2:N1},h={3:N1}" -f
        $Rect.X, $Rect.Y, $Rect.Width, $Rect.Height)
}

function Get-UiaRectState {
    param([object]$Element)

    if ($null -eq $Element) {
        return "missing"
    }
    try {
        $current = $Element.Current
        $rect = $current.BoundingRectangle
        if ($rect.IsEmpty) {
            return "layout-empty"
        }
        if ([double]::IsNaN($rect.X) -or [double]::IsInfinity($rect.X) -or
            [double]::IsNaN($rect.Y) -or [double]::IsInfinity($rect.Y) -or
            [double]::IsNaN($rect.Width) -or [double]::IsInfinity($rect.Width) -or
            [double]::IsNaN($rect.Height) -or [double]::IsInfinity($rect.Height)) {
            return "layout-nonfinite"
        }
        if ($rect.Width -le 0 -or $rect.Height -le 0) {
            return "layout-zero"
        }
        if ($current.IsOffscreen) {
            return "offscreen-laid-out"
        }
        return "hittable"
    }
    catch {
        return "unavailable"
    }
}

function Wait-ForLaidOutById {
    param(
        [object]$Root,
        [string]$Id,
        [string]$Reason
    )

    return Wait-Until $Reason {
        $candidate = Find-ById $Root $Id
        $state = Get-UiaRectState $candidate
        if ($state -in @("hittable", "offscreen-laid-out")) {
            return $candidate
        }
        $script:lastMissingSelectorRoot = $Root
        $script:lastMissingSelectorId = "$Id ($state)"
        return $null
    }
}

function Wait-ForHittableById {
    param(
        [object]$Root,
        [string]$Id,
        [string]$Reason
    )

    $candidate = Wait-Until $Reason {
        $current = Find-ById $Root $Id
        if ((Get-UiaRectState $current) -eq "hittable") {
            return $current
        }
        $script:lastMissingSelectorRoot = $Root
        $script:lastMissingSelectorId = "$Id ($(Get-UiaRectState $current))"
        return $null
    }
    Write-Log ("laid-out peer: id='{0}'; state={1}; {2}" -f
        $Id, (Get-UiaRectState $candidate), (Get-ElementDetails $candidate "peer"))
    return $candidate
}

function Format-NativeRect {
    param($Rect)

    return ("left={0},top={1},right={2},bottom={3},w={4},h={5}" -f
        $Rect.Left, $Rect.Top, $Rect.Right, $Rect.Bottom,
        ($Rect.Right - $Rect.Left), ($Rect.Bottom - $Rect.Top))
}

function Test-True {
    param(
        [bool]$Condition,
        [string]$Message
    )

    if (-not $Condition) {
        throw $Message
    }
}

function Get-RuleCardAutomationId {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RuleId
    )

    if ([string]::IsNullOrWhiteSpace($RuleId)) {
        throw "The fixture rule id is empty; the M1.5 rule-card selector cannot be built."
    }
    return "RuleCard.$RuleId"
}

function Assert-StaticSourceContains {
    param(
        [string]$Path,
        [string]$Fragment,
        [string]$Description
    )

    if (-not [IO.File]::Exists($Path)) {
        throw "Static-check source file does not exist: $Path"
    }
    $text = [IO.File]::ReadAllText($Path)
    if ($text.IndexOf($Fragment, [StringComparison]::Ordinal) -lt 0) {
        throw ("M1.5 static check failed: {0}; expected fragment was not found in {1}: {2}" -f
            $Description, $Path, $Fragment)
    }
    Write-Log ("STATIC metadata: PASS; {0}; source={1}" -f $Description, $Path)
}

function Assert-StaticXamlName {
    param(
        [string]$Path,
        [string]$Name
    )

    if (-not [IO.File]::Exists($Path)) {
        throw "Static-check XAML file does not exist: $Path"
    }
    [xml]$document = $null
    try {
        $document = [xml][IO.File]::ReadAllText($Path)
    }
    catch {
        throw "Static-check XAML is not parseable: $Path; $($_.Exception.Message)"
    }

    foreach ($element in $document.SelectNodes("//*")) {
        foreach ($attribute in $element.Attributes) {
            if ($attribute.LocalName -eq "Name" -and $attribute.Value -eq $Name) {
                Write-Log ("STATIC XAML control: PASS; x:Name='{0}'; element='{1}'; source={2}" -f
                    $Name, $element.LocalName, $Path)
                return
            }
        }
    }
    throw "M1.5 static check failed: XAML control x:Name='$Name' was not found in $Path."
}

function Invoke-StaticVerifierAstCheck {
    $parseTokens = $null
    $parseErrors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile(
        [IO.Path]::GetFullPath($PSCommandPath), [ref]$parseTokens, [ref]$parseErrors)
    if ($parseErrors.Count -gt 0) {
        throw "Verifier AST parse failed: $($parseErrors[0].Message)"
    }

    $functions = @($ast.FindAll({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst]
    }, $true))
    $requirements = [ordered]@{
        "Invoke-CheckV002" = @(
            "Block.drag_container",
            "Block.drag_first.Grip",
            "Editor.Sequence.Block.drag_container.Body.0")
        "Invoke-CheckV003" = @(
            "depth_0",
            "depth_4",
            "depth_5",
            "--expand-blocks",
            "Block.depth_6_candidate.Grip",
            "Editor.Sequence.Block.depth_5.Body.0")
        "Invoke-CheckV004Delete" = @("Block.delete_me.Grip")
        "Invoke-CheckV010" = @(
            "Block.invalid_source.Grip",
            "Block.invalid_container",
            "Editor.Sequence.Block.invalid_container.Body.0")
        "Expand-BlockChain" = @("Block.")
    }
    foreach ($entry in $requirements.GetEnumerator()) {
        $definition = $functions |
            Where-Object Name -eq $entry.Key |
            Select-Object -First 1
        if ($null -eq $definition) {
            throw "Verifier AST is missing function '$($entry.Key)'."
        }
        $strings = @($definition.FindAll({
            param($node)
            $node -is [System.Management.Automation.Language.StringConstantExpressionAst]
        }, $true) | ForEach-Object Value)
        foreach ($expected in $entry.Value) {
            if ($strings -notcontains $expected) {
                throw ("Verifier AST function '{0}' is missing stable id '{1}'." -f
                    $entry.Key, $expected)
            }
        }
    }

    $requiredCommands = [ordered]@{
        "Invoke-CheckV002" = "Wait-ForHittableById"
        "Invoke-CheckV003" = "Wait-ForHittableById"
        "Invoke-CheckV010" = "Wait-ForHittableById"
        "Expand-BlockChain" = "Wait-ForLaidOutById"
    }
    foreach ($entry in $requiredCommands.GetEnumerator()) {
        $definition = $functions |
            Where-Object Name -eq $entry.Key |
            Select-Object -First 1
        $commands = @($definition.FindAll({
            param($node)
            $node -is [System.Management.Automation.Language.CommandAst]
        }, $true) | ForEach-Object { $_.GetCommandName() })
        if ($commands -notcontains $entry.Value) {
            throw ("Verifier AST function '{0}' must wait for {1} before hit testing." -f
                $entry.Key, $entry.Value)
        }
    }

    foreach ($name in @("Invoke-CheckV002", "Invoke-CheckV003",
                       "Invoke-CheckV004Delete", "Invoke-CheckV010")) {
        $definition = $functions |
            Where-Object Name -eq $name |
            Select-Object -First 1
        $commands = @($definition.FindAll({
            param($node)
            $node -is [System.Management.Automation.Language.CommandAst]
        }, $true) | ForEach-Object { $_.GetCommandName() })
        if ($commands -notcontains "Find-ById") {
            throw "Verifier AST function '$name' does not resolve targets with Find-ById."
        }
        if ($commands -contains "Get-ChildMarkerForLabel" -or
            $commands -contains "Get-DeepestChildMarker" -or
            $commands -contains "Get-VisibleInsertionMarker" -or
            $commands -contains "Get-RepeatBodyMarker") {
            throw "Verifier AST function '$name' still uses geometry-derived marker lookup."
        }
    }

    $v004 = $functions | Where-Object Name -eq "Invoke-CheckV004Delete" |
        Select-Object -First 1
    $v004Commands = @($v004.FindAll({
        param($node)
        $node -is [System.Management.Automation.Language.CommandAst]
    }, $true) | ForEach-Object { $_.GetCommandName() })
    if ($v004Commands -contains "Collapse-FirstTwoBlocks" -or
        $v004Commands -contains "Collapse-BlockAtIndex") {
        throw "V-004 must not toggle default-collapsed rows before source selection."
    }
    Write-Log (("STATIC verifier AST: PASS; functions={0}; automation_id_only=true; " +
        "V004_source=Block.delete_me.Grip") -f $requirements.Count)
}

function Invoke-StaticRuleEntryCheck {
    $mainXaml = Join-Path $repoRoot "src/CustomTrigger/MainWindow.xaml"
    $mainCode = Join-Path $repoRoot "src/CustomTrigger/MainWindow.xaml.cs"
    $editorXaml = Join-Path $repoRoot "src/CustomTrigger/RuleEditorWindow.xaml"
    $editorCode = Join-Path $repoRoot "src/CustomTrigger/RuleEditorWindow.xaml.cs"

    Write-Log "STATIC ENTRY PATH: RulesItems > Border[AutomationId='RuleCard.<fixture-rule-id>'] > TextBlock[Name='<fixture-rule-name>'] > foreground SendInput click via MouseLeftButtonUp"
    Assert-StaticXamlName $mainXaml "RulesItems"
    Assert-StaticXamlName $editorXaml "CanvasScroller"
    Assert-StaticXamlName $editorXaml "BlocksPanel"
    Assert-StaticXamlName $editorXaml "SaveButton"

    $gripDeclarationFragment = "Button handle = new()"
    Assert-StaticSourceContains $editorCode $gripDeclarationFragment `
        "the code-built block grip is a Button"
    $gripAutomationIdFragment =
        'AutomationProperties.SetAutomationId(handle, $"Block.{block.Id}.Grip");'
    Assert-StaticSourceContains $editorCode $gripAutomationIdFragment `
        "the block grip exposes the stable Block.<id>.Grip AutomationId"
    $branchMarkerFragment =
        'AutomationProperties.SetAutomationId(add,'
    Assert-StaticSourceContains $editorCode $branchMarkerFragment `
        "nested child markers expose a stable block/sequence AutomationId"
    Assert-StaticSourceContains $editorCode '$"Block.{block.Id}.{kind}.Add"' `
        "nested child marker AutomationId uses the block and sequence identity"
    Assert-StaticSourceContains $editorCode "DropTargetAutomationId(target)" `
        "every drag marker exposes a target-local stable AutomationId"
    Assert-StaticSourceContains $editorCode "SequenceAutomationId(address)" `
        "every container body exposes a sequence-local stable AutomationId"
    Assert-StaticSourceContains `
        (Join-Path $repoRoot "src/CustomTrigger/UI/DropTargetMarker.cs") `
        "IsControlElementCore() => true" `
        "drop-target markers are exposed in the UIA control view"
    Write-Log ("STATIC selector: PASS; block_grips=ControlType.Button+AutomationId('Block.*.Grip'); " +
        "drop_targets=AutomationId('Editor.Sequence.*'); source=RuleEditorWindow.xaml.cs")

    $scrollableCard = Join-Path $repoRoot "src/CustomTrigger/UI/ScrollableCard.cs"
    Assert-StaticSourceContains $scrollableCard "IInvokeProvider" `
        "the adaptive block summary card exposes the standard Invoke peer"
    Assert-StaticSourceContains $scrollableCard "public void Invoke()" `
        "the adaptive block summary peer routes Invoke to the card"
    $summaryLookupFragment = '$summaryId = $gripId.Substring(0, $gripId.Length -'
    Assert-StaticSourceContains ([IO.Path]::GetFullPath($PSCommandPath)) $summaryLookupFragment `
        "the block summary lookup derives the adjacent summary AutomationId from the grip"
    Assert-StaticSourceContains ([IO.Path]::GetFullPath($PSCommandPath)) `
        '"Editor.Sequence.Block.depth_5.Body.0"' `
        "V-003 resolves the audited deepest child marker by stable AutomationId"

    $automationIdFragment =
        'AutomationProperties.SetAutomationId(card, $"RuleCard.{rule.Id}");'
    Assert-StaticSourceContains $mainCode $automationIdFragment `
        "the product exposes RuleCard.<rule.Id> as the card AutomationId"

    $code = [IO.File]::ReadAllText($mainCode)
    $namePattern = 'AutomationProperties\.SetName\(card,\s*\$"\{rule\.Name\}'
    if (-not [regex]::IsMatch($code, $namePattern)) {
        throw ("M1.5 static check failed: the rule-card UIA Name does not include " +
            "rule.Name in $mainCode.")
    }
    Write-Log "STATIC metadata: PASS; rule-card UIA Name includes the fixture title"

    $clickPattern =
        '(?s)card\.PreviewMouseLeftButtonUp\s*\+=\s*\(_,\s*args\)\s*=>\s*\{\s*' +
        'MotionPreferences\.AnimateTranslate\(card,\s*-1,[^;]+;\s*' +
        'args\.Handled\s*=\s*TryOpenRuleCardEditor\(card\);\s*\}'
    if (-not [regex]::IsMatch($code, $clickPattern)) {
        throw ("M1.5 static check failed: the card MouseLeftButtonUp handler does not " +
            "open the rule editor in $mainCode.")
    }
    Write-Log "STATIC metadata: PASS; actual rule-card single-click handler opens the editor"
    Assert-StaticSourceContains $mainCode "grid.Background = Brushes.Transparent" `
        "the rule-card content area has a transparent full-surface hit background"
    Assert-StaticSourceContains $mainCode "TryOpenRuleCardFromKeyboard" `
        "the rule-card item wrapper routes Enter/Space to the editor"
    Assert-StaticSourceContains ([IO.Path]::GetFullPath($PSCommandPath)) `
        'FromRight = $true' `
        "D-M15-03 computes the bottom-right probe inward from the right card edge"
    Assert-StaticSourceContains ([IO.Path]::GetFullPath($PSCommandPath)) `
        'FromBottom = $true' `
        "D-M15-03 computes the bottom-right probe inward from the card edges"
    Assert-StaticSourceContains ([IO.Path]::GetFullPath($PSCommandPath)) `
        '"Editor.Sequence.Root.0"' `
        "V-001 moves the second block to the marker before the first block"
    Assert-StaticSourceContains ([IO.Path]::GetFullPath($PSCommandPath)) `
        '"Editor.Sequence.Block.depth_5.Body.0"' `
        "V-003 uses the complete deepest sequence AutomationId"
    Assert-StaticSourceContains ([IO.Path]::GetFullPath($PSCommandPath)) `
        '"Editor.Sequence.Block.invalid_container.Body.0"' `
        "V-010 uses the fixture Repeat body AutomationId"
    Assert-StaticSourceContains ([IO.Path]::GetFullPath($PSCommandPath)) `
        '"Block.delete_me.Grip"' `
        "V-004 selects its source explicitly by AutomationId"
    Assert-StaticSourceContains ([IO.Path]::GetFullPath($PSCommandPath)) `
        'fields=automation_id,control_type,name,offscreen,rect' `
        "selector failures dump bounded AutomationId, type, name, and geometry"

    $expectedRules = [ordered]@{
        "drag-verification.rules.json" = [pscustomobject]@{
            RuleId = "r_drag_verification"
            RuleName = "Drag verification"
        }
        "drag-verification-v002.rules.json" = [pscustomobject]@{
            RuleId = "r_drag_v002"
            RuleName = "Drag verification V002"
        }
        "drag-verification-v003.rules.json" = [pscustomobject]@{
            RuleId = "r_drag_v003"
            RuleName = "Drag verification V003"
        }
        "drag-verification-v004.rules.json" = [pscustomobject]@{
            RuleId = "r_drag_v004"
            RuleName = "Drag verification V004"
        }
        "drag-verification-v010.rules.json" = [pscustomobject]@{
            RuleId = "r_drag_v010"
            RuleName = "Drag verification V010"
        }
    }

    foreach ($entry in $expectedRules.GetEnumerator()) {
        $fixturePath = Join-Path $PSScriptRoot ("fixtures/" + $entry.Key)
        if (-not [IO.File]::Exists($fixturePath)) {
            throw "Static-check fixture does not exist: $fixturePath"
        }
        try {
            $document = [IO.File]::ReadAllText($fixturePath) | ConvertFrom-Json
        }
        catch {
            throw "Static-check fixture is not valid JSON: $fixturePath; $($_.Exception.Message)"
        }
        $rules = @($document.rules)
        if ($rules.Count -ne 1) {
            throw "Static-check fixture must contain exactly one rule: $fixturePath"
        }
        $actualRuleId = [string]$rules[0].id
        $actualRuleName = [string]$rules[0].name
        Test-True ($actualRuleId -ceq $entry.Value.RuleId) `
            ("Static-check fixture '{0}' rule id changed: expected='{1}', actual='{2}'." -f
                $entry.Key, $entry.Value.RuleId, $actualRuleId)
        Test-True ($actualRuleName -ceq $entry.Value.RuleName) `
            ("Static-check fixture '{0}' title changed: expected='{1}', actual='{2}'." -f
                $entry.Key, $entry.Value.RuleName, $actualRuleName)

        $selector = Get-RuleCardAutomationId $actualRuleId
        Test-True ($selector -cmatch '^RuleCard\.[A-Za-z0-9_.-]+$') `
            "Static-check rule-card selector is not a stable UIA AutomationId: '$selector'."
        $fixtureLine = ("STATIC fixture selector: PASS; fixture={0}; expected_title='{1}'; " +
            "automation_id='{2}'; path=RulesItems > {2} > title TextBlock") -f
            $entry.Key, $actualRuleName, $selector
        Write-Log $fixtureLine
    }

    Invoke-StaticVerifierAstCheck
    Write-Log (("STATIC CHECK RESULT: PASS; selector_count={0}; candidate_started=False; " +
        "input_sent=False; windows_opened=False") -f $expectedRules.Count)
}

if ($StaticCheck) {
    $staticExitCode = 1
    try {
        Write-Log ("STATIC RUN_TIMESTAMP: {0:o}" -f [DateTimeOffset]::Now)
        Invoke-StaticRuleEntryCheck
        $staticExitCode = 0
    }
    catch {
        Write-Log ("STATIC CHECK RESULT: FAIL; {0}" -f $_.Exception.ToString())
    }
    finally {
        Write-TranscriptFile
    }
    exit $staticExitCode
}

if (-not ("CustomTriggerVerifyNative" -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class CustomTriggerVerifyNative
{
    public const uint INPUT_MOUSE = 0;
    public const uint INPUT_KEYBOARD = 1;
    public const uint MOUSEEVENTF_MOVE = 0x0001;
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
    public const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    public const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
    public const uint KEYEVENTF_KEYUP = 0x0002;
    public const ushort VK_ESCAPE = 0x001B;
    public const ushort VK_RETURN = 0x000D;
    public const uint CURSOR_SHOWING = 0x00000001;
    public static readonly IntPtr IDC_NO = new IntPtr(32648);
    public const int SM_XVIRTUALSCREEN = 76;
    public const int SM_YVIRTUALSCREEN = 77;
    public const int SM_CXVIRTUALSCREEN = 78;
    public const int SM_CYVIRTUALSCREEN = 79;
    public const uint MONITOR_DEFAULTTONEAREST = 2;
    public const int SW_MAXIMIZE = 3;
    public const int SW_RESTORE = 9;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct INPUT
    {
        [FieldOffset(0)]
        public uint type;

        [FieldOffset(8)]
        public MOUSEINPUT mi;

        [FieldOffset(8)]
        public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CURSORINFO
    {
        public int cbSize;
        public uint flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    [DllImport("shcore.dll", SetLastError = true)]
    public static extern int SetProcessDpiAwareness(int value);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetProcessDPIAware();

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetClientRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SendMessageTimeout(
        IntPtr hwnd,
        uint message,
        UIntPtr wParam,
        IntPtr lParam,
        uint flags,
        uint timeout,
        out UIntPtr result);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(
        uint count,
        [In] INPUT[] inputs,
        int size);

    public static uint SendMouse(int x, int y, uint flags)
    {
        INPUT nativeInput = new INPUT();
        nativeInput.type = INPUT_MOUSE;
        nativeInput.mi.dx = x;
        nativeInput.mi.dy = y;
        nativeInput.mi.mouseData = 0;
        nativeInput.mi.dwFlags = flags;
        nativeInput.mi.time = 0;
        nativeInput.mi.dwExtraInfo = UIntPtr.Zero;
        return SendInput(1, new INPUT[] { nativeInput }, Marshal.SizeOf(typeof(INPUT)));
    }

    public static uint SendKey(ushort virtualKey, uint flags)
    {
        INPUT nativeInput = new INPUT();
        nativeInput.type = INPUT_KEYBOARD;
        nativeInput.ki.wVk = virtualKey;
        nativeInput.ki.wScan = 0;
        nativeInput.ki.dwFlags = flags;
        nativeInput.ki.time = 0;
        nativeInput.ki.dwExtraInfo = UIntPtr.Zero;
        return SendInput(1, new INPUT[] { nativeInput }, Marshal.SizeOf(typeof(INPUT)));
    }

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool MoveWindow(
        IntPtr hwnd, int x, int y, int width, int height, bool repaint);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetCursorInfo(ref CURSORINFO info);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr LoadCursor(IntPtr instance, IntPtr cursorName);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool AttachThreadInput(uint sourceThread, uint targetThread, bool attach);

    [DllImport("user32.dll")]
    public static extern bool BringWindowToTop(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern IntPtr SetFocus(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int count);
}
"@
}

function Enable-PerMonitorDpiAwareness {
    $lastError = 0
    try {
        $applied = [CustomTriggerVerifyNative]::SetProcessDpiAwarenessContext([IntPtr](-4))
        $lastError = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
        if ($applied) {
            return "SetProcessDpiAwarenessContext(PER_MONITOR_AWARE_V2)"
        }
        if ($lastError -eq 5) {
            return "already DPI-aware (SetProcessDpiAwarenessContext returned access denied)"
        }
    }
    catch {
        $lastError = $_.Exception.HResult
    }

    try {
        $result = [CustomTriggerVerifyNative]::SetProcessDpiAwareness(2)
        if ($result -eq 0) {
            return "SetProcessDpiAwareness(PER_MONITOR_DPI_AWARE)"
        }
        if ($result -eq -2147024891) {
            return "already DPI-aware (SetProcessDpiAwareness access denied)"
        }
    }
    catch {
        $lastError = $_.Exception.HResult
    }

    $fallback = [CustomTriggerVerifyNative]::SetProcessDPIAware()
    if ($fallback) {
        return "SetProcessDPIAware (system DPI aware fallback)"
    }
    throw "Unable to make the verifier per-monitor DPI-aware (last error $lastError)."
}

function Convert-OffsetToScreenPoint {
    param(
        [double]$ClientX,
        [double]$ClientY,
        [double]$Scale,
        [double]$OffsetXDip,
        [double]$OffsetYDip
    )

    return [pscustomobject]@{
        X = $ClientX + ($OffsetXDip * $Scale)
        Y = $ClientY + ($OffsetYDip * $Scale)
    }
}

function Convert-ScreenPointToClientOffset {
    param(
        [double]$ScreenX,
        [double]$ScreenY,
        [double]$ClientX,
        [double]$ClientY,
        [double]$Scale
    )

    return [pscustomobject]@{
        X = $ScreenX - $ClientX
        Y = $ScreenY - $ClientY
        DipX = ($ScreenX - $ClientX) / $Scale
        DipY = ($ScreenY - $ClientY) / $Scale
    }
}

function Get-VirtualDesktop {
    $x = [CustomTriggerVerifyNative]::GetSystemMetrics(
        [CustomTriggerVerifyNative]::SM_XVIRTUALSCREEN)
    $y = [CustomTriggerVerifyNative]::GetSystemMetrics(
        [CustomTriggerVerifyNative]::SM_YVIRTUALSCREEN)
    $width = [CustomTriggerVerifyNative]::GetSystemMetrics(
        [CustomTriggerVerifyNative]::SM_CXVIRTUALSCREEN)
    $height = [CustomTriggerVerifyNative]::GetSystemMetrics(
        [CustomTriggerVerifyNative]::SM_CYVIRTUALSCREEN)
    return [pscustomobject]@{ X = $x; Y = $y; Width = $width; Height = $height }
}

function Get-NativeCursorState {
    $info = New-Object CustomTriggerVerifyNative+CURSORINFO
    $info.cbSize = [Runtime.InteropServices.Marshal]::SizeOf(
        [type][CustomTriggerVerifyNative+CURSORINFO])
    if (-not [CustomTriggerVerifyNative]::GetCursorInfo([ref]$info)) {
        $errorCode = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
        throw "GetCursorInfo failed; Win32Error=$errorCode."
    }
    $forbidden = [CustomTriggerVerifyNative]::LoadCursor(
        [IntPtr]::Zero, [CustomTriggerVerifyNative]::IDC_NO)
    return [pscustomobject]@{
        Visible = ($info.flags -band [CustomTriggerVerifyNative]::CURSOR_SHOWING) -ne 0
        Handle = $info.hCursor
        X = $info.ptScreenPos.X
        Y = $info.ptScreenPos.Y
        ForbiddenHandle = $forbidden
        IsForbidden = $info.hCursor -ne [IntPtr]::Zero -and $info.hCursor -eq $forbidden
    }
}

function Write-CursorDiagnostics {
    param(
        [string]$Label,
        [object]$Metrics
    )

    $cursor = Get-NativeCursorState
    $relative = Convert-ScreenPointToClientOffset `
        $cursor.X $cursor.Y $Metrics.ClientOrigin.X $Metrics.ClientOrigin.Y $Metrics.Scale
    $line = "CURSOR {0}: visible={1}; handle=0x{2:X}; forbidden_handle=0x{3:X}; " +
        "is_forbidden={4}; screen=({5},{6}); client_dip=({7:N2},{8:N2})"
    Write-Log ($line -f
        $Label, $cursor.Visible, $cursor.Handle.ToInt64(),
        $cursor.ForbiddenHandle.ToInt64(), $cursor.IsForbidden,
        $cursor.X, $cursor.Y, $relative.DipX, $relative.DipY)
    return $cursor
}

function Convert-ToAbsoluteCoordinate {
    param(
        [double]$Value,
        [double]$Origin,
        [double]$Size
    )

    if ($Size -le 1) {
        return 0
    }
    return [int][Math]::Round((($Value - $Origin) * 65535.0) / ($Size - 1.0))
}

function Convert-FromAbsoluteCoordinate {
    param(
        [int]$Value,
        [double]$Origin,
        [double]$Size
    )

    if ($Size -le 1) {
        return $Origin
    }
    return $Origin + (($Value * ($Size - 1.0)) / 65535.0)
}

function Get-NormalizedMousePoint {
    param(
        [double]$X,
        [double]$Y,
        [object]$Desktop
    )

    return [pscustomobject]@{
        X = Convert-ToAbsoluteCoordinate $X $Desktop.X $Desktop.Width
        Y = Convert-ToAbsoluteCoordinate $Y $Desktop.Y $Desktop.Height
    }
}

function Invoke-CoordinateSelfTest {
    $desktop = Get-VirtualDesktop
    $cases = @(
        [pscustomobject]@{
            Name = "100-percent"
            Scale = 1.0
            WindowX = 100
            WindowY = 50
            ClientOffsetX = 16
            ClientOffsetY = 39
            PointOffsetXDip = 27
            PointOffsetYDip = 18
        },
        [pscustomobject]@{
            Name = "150-percent"
            Scale = 1.5
            WindowX = 240
            WindowY = 70
            ClientOffsetX = 24
            ClientOffsetY = 58
            PointOffsetXDip = 27
            PointOffsetYDip = 18
        }
    )

    $allPassed = $true
    foreach ($case in $cases) {
        $clientX = $case.WindowX + ($case.ClientOffsetX * $case.Scale)
        $clientY = $case.WindowY + ($case.ClientOffsetY * $case.Scale)
        $point = Convert-OffsetToScreenPoint `
            $clientX $clientY $case.Scale $case.PointOffsetXDip $case.PointOffsetYDip
        $relative = Convert-ScreenPointToClientOffset `
            $point.X $point.Y $clientX $clientY $case.Scale
        $normalized = Get-NormalizedMousePoint $point.X $point.Y $desktop
        $restoredX = Convert-FromAbsoluteCoordinate `
            $normalized.X $desktop.X $desktop.Width
        $restoredY = Convert-FromAbsoluteCoordinate `
            $normalized.Y $desktop.Y $desktop.Height

        $relativeOk = [Math]::Abs($relative.DipX - $case.PointOffsetXDip) -lt 0.001 -and
                      [Math]::Abs($relative.DipY - $case.PointOffsetYDip) -lt 0.001
        $absoluteOk = [Math]::Abs($restoredX - $point.X) -le 1.01 -and
                      [Math]::Abs($restoredY - $point.Y) -le 1.01
        $passed = $relativeOk -and $absoluteOk
        if (-not $passed) {
            $allPassed = $false
        }

        $status = if ($passed) { "PASS" } else { "FAIL" }
        $selfTestFormat = "SELF-TEST {0}: {1}; scale={2:N1}; window=({3},{4}); " +
            "client=({5:N1},{6:N1}); control_dip=({7:N1},{8:N1}); " +
            "screen=({9:N1},{10:N1}); normalized=({11},{12}); " +
            "restored=({13:N2},{14:N2})"
        $selfTestLine = $selfTestFormat -f $case.Name, $status, $case.Scale,
            $case.WindowX, $case.WindowY, $clientX, $clientY,
            $case.PointOffsetXDip, $case.PointOffsetYDip, $point.X, $point.Y,
            $normalized.X, $normalized.Y, $restoredX, $restoredY
        Write-Log $selfTestLine
        if (-not $relativeOk) {
            Write-Log ("SELF-TEST {0}: FAIL relative DIP round-trip was ({1:N4},{2:N4})." -f
                $case.Name, $relative.DipX, $relative.DipY)
        }
        if (-not $absoluteOk) {
            Write-Log ("SELF-TEST {0}: FAIL absolute coordinate round-trip exceeded 1 px." -f
                $case.Name)
        }
    }

    $result = if ($allPassed) { "PASS" } else { "FAIL" }
    Write-Log ("SELF-TEST RESULT: {0}. virtual_desktop=({1},{2},{3},{4})" -f
        $result, $desktop.X, $desktop.Y, $desktop.Width, $desktop.Height)
    return $allPassed
}

$dpiMode = Enable-PerMonitorDpiAwareness
Write-Log ("DPI: {0}; GetDpiForWindow supports live per-window scale." -f $dpiMode)

if ($SelfTestOnly) {
    try {
        $selfTestPassed = Invoke-CoordinateSelfTest
        $exitCode = if ($selfTestPassed) { 0 } else { 1 }
    }
    catch {
        Write-Log ("SELF-TEST FATAL: {0}" -f $_.Exception.ToString())
        $exitCode = 1
    }
    finally {
        Write-TranscriptFile
    }
    exit $exitCode
}

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$AutomationElement = [Windows.Automation.AutomationElement]
$TreeScope = [Windows.Automation.TreeScope]
$ControlType = [Windows.Automation.ControlType]

function Wait-WithLog {
    param(
        [string]$Reason,
        [int]$Milliseconds
    )

    Write-Log ("wait begin: {0} ({1} ms)" -f $Reason, $Milliseconds)
    Start-Sleep -Milliseconds $Milliseconds
    Write-Log ("wait end: {0}" -f $Reason)
}

function Wait-ForWindowResponsive {
    param(
        [IntPtr]$Hwnd,
        [string]$Reason
    )

    return Wait-Until $Reason {
        $result = [UIntPtr]::Zero
        $sent = [CustomTriggerVerifyNative]::SendMessageTimeout(
            $Hwnd, 0, [UIntPtr]::Zero, [IntPtr]::Zero, 0x0002, 500, [ref]$result)
        if ($sent -ne [IntPtr]::Zero) {
            return $true
        }
        return $null
    }
}

function Write-UiaSelectorDiagnostics {
    param(
        [object]$Root,
        [string]$Selector
    )

    Write-Log (("UIA selector diagnostics: missing='{0}'; fragment_limit=30; " +
        "fields=automation_id,control_type,name,offscreen,rect") -f $Selector)
    if ($null -eq $Root) {
        Write-Log "UIA selector diagnostics: root=<null>"
        return
    }
    $descendants = @($Root.FindAll(
        $TreeScope::Descendants,
        [Windows.Automation.Condition]::TrueCondition))
    $diagnosticCount = 0
    foreach ($current in $descendants) {
        try {
            if ([string]::IsNullOrWhiteSpace($current.Current.AutomationId)) {
                continue
            }
            Write-Log ("UIA-ID[{0}]: {1}" -f
                $diagnosticCount, (Get-ElementDetails $current "node"))
            $diagnosticCount++
            if ($diagnosticCount -ge 30) {
                break
            }
        }
        catch {
        }
    }
    Write-Log ("UIA selector diagnostics: emitted={0}" -f $diagnosticCount)
}

function Wait-Until {
    param(
        [string]$Reason,
        [scriptblock]$Probe,
        [int]$TimeoutSeconds = $TimeoutSeconds
    )

    Write-Log ("wait begin: {0} (timeout {1}s)" -f $Reason, $TimeoutSeconds)
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $lastError = $null
    while ([DateTime]::UtcNow -lt $deadline) {
        $script:lastMissingSelectorRoot = $null
        $script:lastMissingSelectorId = $null
        try {
            $value = & $Probe
            if ($null -ne $value) {
                Write-Log ("wait end: {0}; PASS" -f $Reason)
                return $value
            }
        }
        catch {
            $lastError = $_.Exception
        }
        Start-Sleep -Milliseconds 100
    }
    Write-Log ("wait end: {0}; FAIL" -f $Reason)
    if ($null -ne $script:lastMissingSelectorRoot -and
        -not [string]::IsNullOrWhiteSpace($script:lastMissingSelectorId)) {
        Write-UiaSelectorDiagnostics `
            $script:lastMissingSelectorRoot $script:lastMissingSelectorId
    }
    if ($null -ne $lastError) {
        throw ("Timed out waiting for {0}. Last error: {1}" -f
            $Reason, $lastError.Message)
    }
    throw ("Timed out waiting for {0}." -f $Reason)
}

function New-UiaCondition {
    param(
        [object[]]$Conditions
    )

    if ($Conditions.Count -eq 1) {
        return $Conditions[0]
    }
    $items = New-Object 'System.Collections.Generic.List[Windows.Automation.Condition]'
    foreach ($condition in $Conditions) {
        $items.Add($condition)
    }
    return New-Object Windows.Automation.AndCondition($items)
}

function Get-AppWindows {
    param([int]$ProcessId)

    $condition = New-UiaCondition @(
        (New-Object Windows.Automation.PropertyCondition(
            $AutomationElement::ProcessIdProperty, $ProcessId)),
        (New-Object Windows.Automation.PropertyCondition(
            $AutomationElement::ControlTypeProperty, $ControlType::Window))
    )
    return @($AutomationElement::RootElement.FindAll($TreeScope::Descendants, $condition))
}

function Find-WindowByTitle {
    param(
        [int]$ProcessId,
        [string]$Title
    )

    $condition = New-UiaCondition @(
        (New-Object Windows.Automation.PropertyCondition(
            $AutomationElement::ProcessIdProperty, $ProcessId)),
        (New-Object Windows.Automation.PropertyCondition(
            $AutomationElement::ControlTypeProperty, $ControlType::Window)),
        (New-Object Windows.Automation.PropertyCondition(
            $AutomationElement::NameProperty, $Title))
    )
    return $AutomationElement::RootElement.FindFirst($TreeScope::Descendants, $condition)
}

function Find-ById {
    param(
        [object]$Root,
        [string]$Id
    )

    $found = $Root.FindFirst(
        $TreeScope::Descendants,
        (New-Object Windows.Automation.PropertyCondition(
            $AutomationElement::AutomationIdProperty, $Id)))
    if ($null -eq $found) {
        $script:lastMissingSelectorRoot = $Root
        $script:lastMissingSelectorId = $Id
    }
    return $found
}

function Get-LiveEditorRoot {
    param([object]$Editor)

    try {
        $handle = [IntPtr]$Editor.Current.NativeWindowHandle
        if ($handle -eq [IntPtr]::Zero) {
            throw "Editor window handle is zero."
        }
        return $AutomationElement::FromHandle($handle)
    }
    catch {
        throw "Could not refresh the editor UIA root: $($_.Exception.Message)"
    }
}

function Find-ByControlType {
    param(
        [object]$Root,
        [object]$Type
    )

    return @($Root.FindAll(
        $TreeScope::Descendants,
        (New-Object Windows.Automation.PropertyCondition(
            $AutomationElement::ControlTypeProperty, $Type))))
}

function Find-ByName {
    param(
        [object]$Root,
        [string]$Name,
        [object]$Type = $null
    )

    $properties = New-Object 'System.Collections.Generic.List[Windows.Automation.Condition]'
    $properties.Add((New-Object Windows.Automation.PropertyCondition(
        $AutomationElement::NameProperty, $Name)))
    if ($null -ne $Type) {
        $properties.Add((New-Object Windows.Automation.PropertyCondition(
            $AutomationElement::ControlTypeProperty, $Type)))
    }
    return $Root.FindFirst($TreeScope::Descendants, (New-UiaCondition @($properties.ToArray())))
}

function Find-ProcessMenuItems {
    param([int]$ProcessId)

    $condition = New-UiaCondition @(
        (New-Object Windows.Automation.PropertyCondition(
            $AutomationElement::ProcessIdProperty, $ProcessId)),
        (New-Object Windows.Automation.PropertyCondition(
            $AutomationElement::ControlTypeProperty, $ControlType::MenuItem))
    )
    return @($AutomationElement::RootElement.FindAll(
        $TreeScope::Descendants, $condition) |
        Sort-Object { $_.Current.BoundingRectangle.Y })
}

function Get-ElementDetails {
    param(
        [object]$Element,
        [string]$Role
    )

    if ($null -eq $Element) {
        return ("{0}=<not found>" -f $Role)
    }
    try {
        $current = $Element.Current
        $format = "{0}: type={1}; name='{2}'; automation_id='{3}'; class='{4}'; " +
            "offscreen={5}; rect={6}"
        return $format -f
            $Role,
            $current.ControlType.ProgrammaticName,
            $current.Name,
            $current.AutomationId,
            $current.ClassName,
            $current.IsOffscreen,
            (Format-Rect $current.BoundingRectangle)
    }
    catch {
        return ("{0}=<unavailable: {1}>" -f $Role, $_.Exception.Message)
    }
}

function Get-WindowText {
    param([IntPtr]$Hwnd)

    $buffer = New-Object Text.StringBuilder 512
    [void][CustomTriggerVerifyNative]::GetWindowText($Hwnd, $buffer, $buffer.Capacity)
    return $buffer.ToString()
}

function Get-ClientOrigin {
    param([IntPtr]$Hwnd)

    $point = New-Object CustomTriggerVerifyNative+POINT
    $point.X = 0
    $point.Y = 0
    if (-not [CustomTriggerVerifyNative]::ClientToScreen($Hwnd, [ref]$point)) {
        throw "ClientToScreen failed for HWND $Hwnd."
    }
    return [pscustomobject]@{ X = $point.X; Y = $point.Y }
}

function Get-WindowMetrics {
    param(
        [IntPtr]$Hwnd,
        [string]$Label
    )

    $windowRect = New-Object CustomTriggerVerifyNative+RECT
    $clientRect = New-Object CustomTriggerVerifyNative+RECT
    if (-not [CustomTriggerVerifyNative]::GetWindowRect($Hwnd, [ref]$windowRect)) {
        throw "GetWindowRect failed for HWND $Hwnd."
    }
    if (-not [CustomTriggerVerifyNative]::GetClientRect($Hwnd, [ref]$clientRect)) {
        throw "GetClientRect failed for HWND $Hwnd."
    }

    $clientOrigin = Get-ClientOrigin $Hwnd
    $dpi = [CustomTriggerVerifyNative]::GetDpiForWindow($Hwnd)
    if ($dpi -eq 0) {
        throw "GetDpiForWindow returned 0 for HWND $Hwnd."
    }
    $scale = $dpi / 96.0

    $monitor = [CustomTriggerVerifyNative]::MonitorFromWindow(
        $Hwnd, [CustomTriggerVerifyNative]::MONITOR_DEFAULTTONEAREST)
    $monitorInfo = New-Object CustomTriggerVerifyNative+MONITORINFO
    $monitorInfo.cbSize = [uint32][Runtime.InteropServices.Marshal]::SizeOf(
        [type][CustomTriggerVerifyNative+MONITORINFO])
    if (-not [CustomTriggerVerifyNative]::GetMonitorInfo($monitor, [ref]$monitorInfo)) {
        throw "GetMonitorInfo failed for HWND $Hwnd."
    }

    return [pscustomobject]@{
        Hwnd = $Hwnd
        Title = Get-WindowText $Hwnd
        WindowRect = $windowRect
        ClientRect = $clientRect
        ClientOrigin = $clientOrigin
        Dpi = $dpi
        Scale = $scale
        MonitorRect = $monitorInfo.rcMonitor
        WorkArea = $monitorInfo.rcWork
        Label = $Label
    }
}

function Write-WindowDiagnostics {
    param(
        [IntPtr]$Hwnd,
        [string]$Label
    )

    $metrics = Get-WindowMetrics $Hwnd $Label
    Write-Log ("{0}: hwnd=0x{1:X}; title='{2}'; dpi={3}; scale={4:N4}" -f
        $Label, $Hwnd.ToInt64(), $metrics.Title, $metrics.Dpi, $metrics.Scale)
    Write-Log ("{0}.window_rect: {1}" -f
        $Label, (Format-NativeRect $metrics.WindowRect))
    $clientFormat = "{0}.client_rect: {1}; origin=({2},{3}); size={4}x{5}"
    Write-Log ($clientFormat -f
        $Label,
        (Format-NativeRect $metrics.ClientRect),
        $metrics.ClientOrigin.X,
        $metrics.ClientOrigin.Y,
        $metrics.ClientRect.Right,
        $metrics.ClientRect.Bottom)
    Write-Log ("{0}.monitor_rect: {1}; work_area: {2}" -f
        $Label,
        (Format-NativeRect $metrics.MonitorRect),
        (Format-NativeRect $metrics.WorkArea))
    return $metrics
}

function Invoke-UiPattern {
    param(
        [object]$Element,
        [object]$Pattern
    )

    $provider = [Windows.Automation.InvokePattern]$Element.GetCurrentPattern($Pattern)
    $provider.Invoke()
}

function Get-UiCenter {
    param(
        [object]$Element,
        [object]$Metrics
    )

    $rect = $Element.Current.BoundingRectangle
    if ($rect.IsEmpty -or $rect.Width -le 0 -or $rect.Height -le 0) {
        throw "UI element has an empty rectangle."
    }
    $screenX = $rect.X + ($rect.Width / 2.0)
    $screenY = $rect.Y + ($rect.Height / 2.0)
    $relative = Convert-ScreenPointToClientOffset `
        $screenX $screenY $Metrics.ClientOrigin.X $Metrics.ClientOrigin.Y $Metrics.Scale
    return [pscustomobject]@{
        X = $screenX
        Y = $screenY
        DipX = $relative.DipX
        DipY = $relative.DipY
    }
}

function Send-MouseInput {
    param(
        [double]$ScreenX,
        [double]$ScreenY,
        [uint32]$Flags,
        [string]$Event,
        [string]$Target,
        [object]$Metrics
    )

    $desktop = Get-VirtualDesktop
    $normalized = Get-NormalizedMousePoint $ScreenX $ScreenY $desktop
    $relative = Convert-ScreenPointToClientOffset `
        $ScreenX $ScreenY $Metrics.ClientOrigin.X $Metrics.ClientOrigin.Y $Metrics.Scale

    $sent = [CustomTriggerVerifyNative]::SendMouse(
        $normalized.X, $normalized.Y, $Flags)
    if ($sent -ne 1) {
        $errorCode = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
        throw ("SendInput failed for {0}; Win32Error={1}." -f $Event, $errorCode)
    }
    $cursor = Get-NativeCursorState

    $inputFormat = "{0}: target={1}; screen=({2:N1},{3:N1}); " +
        "client_offset_px=({4:N1},{5:N1}); client_offset_dip=({6:N2},{7:N2}); " +
        "absolute=({8},{9}); flags=0x{10:X4}; cursor=({11},{12}); " +
        "cursor_handle=0x{13:X}; forbidden_cursor={14}"
    Write-Log ($inputFormat -f
        $Event,
        $Target,
        $ScreenX,
        $ScreenY,
        $relative.X,
        $relative.Y,
        $relative.DipX,
        $relative.DipY,
        $normalized.X,
        $normalized.Y,
        $Flags,
        $cursor.X,
        $cursor.Y,
        $cursor.Handle.ToInt64(),
        $cursor.IsForbidden)
    if ([Math]::Abs($cursor.X - $ScreenX) -gt 1.5 -or
        [Math]::Abs($cursor.Y - $ScreenY) -gt 1.5) {
        $cursorErrorFormat = "Cursor position mismatch after {0}: " +
            "expected=({1:N1},{2:N1}), actual=({3},{4})."
        throw ($cursorErrorFormat -f $Event, $ScreenX, $ScreenY, $cursor.X, $cursor.Y)
    }
}

function Send-KeyInput {
    param(
        [uint16]$VirtualKey,
        [string]$KeyName,
        [string]$Target
    )

    $downSent = [CustomTriggerVerifyNative]::SendKey($VirtualKey, 0)
    if ($downSent -ne 1) {
        $errorCode = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
        throw ("SendInput key-down failed for {0}; Win32Error={1}." -f $KeyName, $errorCode)
    }
    Write-Log ("key_down: target={0}; key={1}; vk=0x{2:X4}" -f
        $Target, $KeyName, $VirtualKey)
    Wait-WithLog ("{0} key-down settle" -f $KeyName) 80

    $upSent = [CustomTriggerVerifyNative]::SendKey(
        $VirtualKey, [CustomTriggerVerifyNative]::KEYEVENTF_KEYUP)
    if ($upSent -ne 1) {
        $errorCode = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
        throw ("SendInput key-up failed for {0}; Win32Error={1}." -f $KeyName, $errorCode)
    }
    Write-Log ("key_up: target={0}; key={1}; vk=0x{2:X4}" -f
        $Target, $KeyName, $VirtualKey)
    Wait-WithLog ("{0} key-up settle" -f $KeyName) 100
}

function Release-LeftMouseButtonSafely {
    try {
        $cursor = Get-NativeCursorState
        $flags = [CustomTriggerVerifyNative]::MOUSEEVENTF_MOVE -bor
                 [CustomTriggerVerifyNative]::MOUSEEVENTF_ABSOLUTE -bor
                 [CustomTriggerVerifyNative]::MOUSEEVENTF_VIRTUALDESK -bor
                 [CustomTriggerVerifyNative]::MOUSEEVENTF_LEFTUP
        $desktop = Get-VirtualDesktop
        $normalized = Get-NormalizedMousePoint $cursor.X $cursor.Y $desktop
        $sent = [CustomTriggerVerifyNative]::SendMouse(
            $normalized.X, $normalized.Y, $flags)
        Write-Log ("mouse_up_recovery: cursor=({0},{1}); sent={2}; flags=0x{3:X4}" -f
            $cursor.X, $cursor.Y, $sent, $flags)
    }
    catch {
        Write-Log ("mouse_up_recovery: FAIL; {0}" -f $_.Exception.Message)
    }
}

function Set-ForegroundWindow {
    param(
        [IntPtr]$Hwnd,
        [string]$Reason
    )

    $foreground = [CustomTriggerVerifyNative]::GetForegroundWindow()
    $foregroundProcessId = [uint32]0
    $foregroundThread = [CustomTriggerVerifyNative]::GetWindowThreadProcessId(
        $foreground, [ref]$foregroundProcessId)
    $currentThread = [CustomTriggerVerifyNative]::GetCurrentThreadId()
    $attached = $false
    if ($foregroundThread -ne 0 -and $foregroundThread -ne $currentThread) {
        $attached = [CustomTriggerVerifyNative]::AttachThreadInput(
            $currentThread, $foregroundThread, $true)
    }
    try {
        if ([CustomTriggerVerifyNative]::IsIconic($Hwnd)) {
            [void][CustomTriggerVerifyNative]::ShowWindow(
                $Hwnd, [CustomTriggerVerifyNative]::SW_RESTORE)
        }
        [void][CustomTriggerVerifyNative]::BringWindowToTop($Hwnd)
        [void][CustomTriggerVerifyNative]::SetForegroundWindow($Hwnd)
        [void][CustomTriggerVerifyNative]::SetFocus($Hwnd)
    }
    finally {
        if ($attached) {
            [void][CustomTriggerVerifyNative]::AttachThreadInput(
                $currentThread, $foregroundThread, $false)
        }
    }
    Start-Sleep -Milliseconds 150
    $foreground = [CustomTriggerVerifyNative]::GetForegroundWindow()
    if ($foreground -ne $Hwnd) {
        throw ("Could not bring {0} to the foreground. expected=0x{1:X}, actual=0x{2:X}" -f
            $Reason, $Hwnd.ToInt64(), $foreground.ToInt64())
    }
    Write-Log ("foreground: {0}; hwnd=0x{1:X}; PASS" -f $Reason, $Hwnd.ToInt64())
}

function Invoke-SendClick {
    param(
        [object]$Element,
        [object]$Metrics,
        [string]$Target
    )

    Set-ForegroundWindow $Metrics.Hwnd "click target $Target"
    $point = Get-UiCenter $Element $Metrics
    $moveFlags = [CustomTriggerVerifyNative]::MOUSEEVENTF_MOVE -bor
                 [CustomTriggerVerifyNative]::MOUSEEVENTF_ABSOLUTE -bor
                 [CustomTriggerVerifyNative]::MOUSEEVENTF_VIRTUALDESK
    Send-MouseInput $point.X $point.Y $moveFlags "mouse_hover" $Target $Metrics
    Wait-WithLog "hover settle before click" 120
    Send-MouseInput $point.X $point.Y `
        ($moveFlags -bor [CustomTriggerVerifyNative]::MOUSEEVENTF_LEFTDOWN) `
        "mouse_down" $Target $Metrics
    Wait-WithLog "click press settle" 80
    Send-MouseInput $point.X $point.Y `
        ($moveFlags -bor [CustomTriggerVerifyNative]::MOUSEEVENTF_LEFTUP) `
        "mouse_up" $Target $Metrics
    Wait-WithLog "click release settle" 250
}

function Invoke-SendClickAtOffset {
    param(
        [object]$Element,
        [object]$Metrics,
        [double]$OffsetXDip,
        [double]$OffsetYDip,
        [string]$Target,
        [switch]$FromRight,
        [switch]$FromBottom
    )

    Set-ForegroundWindow $Metrics.Hwnd "click target $Target"
    $rect = $Element.Current.BoundingRectangle
    if ($rect.IsEmpty -or $rect.Width -le 0 -or $rect.Height -le 0) {
        throw "Click target has an empty rectangle: $Target"
    }
    $resolvedXDip = if ($FromRight) {
        ($rect.Width / $Metrics.Scale) - $OffsetXDip
    }
    else {
        $OffsetXDip
    }
    $resolvedYDip = if ($FromBottom) {
        ($rect.Height / $Metrics.Scale) - $OffsetYDip
    }
    else {
        $OffsetYDip
    }
    $screenX = $rect.X + ($resolvedXDip * $Metrics.Scale)
    $screenY = $rect.Y + ($resolvedYDip * $Metrics.Scale)
    if ($screenX -lt $rect.X -or $screenX -gt $rect.Right -or
        $screenY -lt $rect.Y -or $screenY -gt $rect.Bottom) {
        throw ("Click offset is outside the target rectangle: target='{0}', " +
            "offset=({1:N2},{2:N2}), rect={3}") -f
            $Target, $OffsetXDip, $OffsetYDip, (Format-Rect $rect)
    }
    $moveFlags = [CustomTriggerVerifyNative]::MOUSEEVENTF_MOVE -bor
                 [CustomTriggerVerifyNative]::MOUSEEVENTF_ABSOLUTE -bor
                 [CustomTriggerVerifyNative]::MOUSEEVENTF_VIRTUALDESK
    Send-MouseInput $screenX $screenY $moveFlags "mouse_hover" $Target $Metrics
    Wait-WithLog "hover settle before offset click" 120
    Send-MouseInput $screenX $screenY `
        ($moveFlags -bor [CustomTriggerVerifyNative]::MOUSEEVENTF_LEFTDOWN) `
        "mouse_down" $Target $Metrics
    Wait-WithLog "offset click press settle" 80
    Send-MouseInput $screenX $screenY `
        ($moveFlags -bor [CustomTriggerVerifyNative]::MOUSEEVENTF_LEFTUP) `
        "mouse_up" $Target $Metrics
    Wait-WithLog "offset click release settle" 250
    return [pscustomobject]@{
        ScreenX = $screenX
        ScreenY = $screenY
        OffsetXDip = $OffsetXDip
        OffsetYDip = $OffsetYDip
    }
}

function Close-EditorWindow {
    param(
        [object]$Editor,
        [string]$Label
    )

    $handle = [int64]$Editor.Current.NativeWindowHandle
    $windowPattern = [Windows.Automation.WindowPattern]$Editor.GetCurrentPattern(
        [Windows.Automation.WindowPattern]::Pattern)
    $windowPattern.Close()
    [void](Wait-Until "$Label editor close" {
        foreach ($window in (Get-AppWindows $script:appProcess.Id)) {
            if ([int64]$window.Current.NativeWindowHandle -eq $handle) {
                return $null
            }
        }
        return $true
    })
    Wait-WithLog "$Label editor close settle" 250
}

function Get-BlockGrips {
    param(
        [object]$Editor
    )

    $result = New-Object System.Collections.Generic.List[object]
    foreach ($button in (Find-ByControlType $Editor $ControlType::Button)) {
        try {
            if ($button.Current.ControlType -eq $ControlType::Button -and
                ([string]$button.Current.AutomationId).StartsWith(
                    $script:blockGripAutomationIdPrefix, [StringComparison]::Ordinal) -and
                ([string]$button.Current.AutomationId).EndsWith(
                    $script:blockGripAutomationIdSuffix, [StringComparison]::Ordinal)) {
                $result.Add($button)
            }
        }
        catch {
        }
    }
    return @($result | Sort-Object { $_.Current.BoundingRectangle.Y })
}

function Get-VisibleBlockGrips {
    param(
        [object]$Editor,
        [object]$Scroller
    )

    $scrollerRect = $Scroller.Current.BoundingRectangle
    $result = New-Object System.Collections.Generic.List[object]
    foreach ($grip in (Get-BlockGrips $Editor)) {
        try {
            $rect = $grip.Current.BoundingRectangle
            $centerX = $rect.X + ($rect.Width / 2.0)
            $centerY = $rect.Y + ($rect.Height / 2.0)
            if ($grip.Current.IsOffscreen -or $rect.IsEmpty -or
                $centerX -lt $scrollerRect.X -or $centerX -gt $scrollerRect.Right -or
                $centerY -lt $scrollerRect.Y -or $centerY -gt $scrollerRect.Bottom) {
                continue
            }
            $result.Add($grip)
        }
        catch {
        }
    }
    return @($result | Sort-Object { $_.Current.BoundingRectangle.Y })
}

function Get-NearestSummaryButton {
    param(
        [object]$Editor,
        [object]$Grip,
        [double]$Scale
    )

    $gripId = [string]$Grip.Current.AutomationId
    if ($gripId.EndsWith(
            $script:blockGripAutomationIdSuffix, [StringComparison]::Ordinal)) {
        $summaryId = $gripId.Substring(0, $gripId.Length -
            $script:blockGripAutomationIdSuffix.Length)
        $summary = Find-ById $Editor $summaryId
        if ($null -ne $summary) {
            return $summary
        }
    }

    $gripRect = $Grip.Current.BoundingRectangle
    $candidates = New-Object System.Collections.Generic.List[object]
    foreach ($button in (Find-ByControlType $Editor $ControlType::Button)) {
        try {
            $rect = $button.Current.BoundingRectangle
            if ($rect.IsEmpty -or $rect.Width -le 0 -or $rect.Height -le 0) {
                continue
            }
            $minimumY = $gripRect.Y + $gripRect.Height + (5 * $Scale)
            $maximumY = $gripRect.Y + $gripRect.Height + (100 * $Scale)
            if ($rect.Y -lt $minimumY -or $rect.Y -gt $maximumY) {
                continue
            }
            if ($rect.X -lt $gripRect.X - (5 * $Scale) -or
                $rect.X -gt $gripRect.X + (300 * $Scale)) {
                continue
            }
            if ([string]::IsNullOrWhiteSpace($button.Current.Name)) {
                continue
            }
            if ($button.Current.ControlType -eq $ControlType::Button -and
                ([string]$button.Current.AutomationId).StartsWith(
                    $script:blockGripAutomationIdPrefix, [StringComparison]::Ordinal) -and
                ([string]$button.Current.AutomationId).EndsWith(
                    $script:blockGripAutomationIdSuffix, [StringComparison]::Ordinal)) {
                continue
            }
            $candidates.Add($button)
        }
        catch {
        }
    }

    $summary = $candidates |
        Sort-Object { $_.Current.BoundingRectangle.Y } |
        Select-Object -First 1
    return $summary
}

function Collapse-FirstTwoBlocks {
    param(
        [object]$Editor,
        [double]$Scale
    )

    for ($index = 0; $index -lt 2; $index++) {
        $grips = Get-BlockGrips $Editor
        if ($grips.Count -le $index) {
            throw "Expected at least $($index + 1) block grips; found $($grips.Count)."
        }
        $summary = Get-NearestSummaryButton $Editor $grips[$index] $Scale
        if ($null -eq $summary) {
            throw "Could not locate the summary control for block index $index."
        }
        Write-Log ("collapse block {0}: {1}" -f
            $index, (Get-ElementDetails $summary "summary"))
        Invoke-UiPattern $summary ([Windows.Automation.InvokePattern]::Pattern)
        Wait-WithLog "block $index collapse and canvas rebuild" 250
    }
}

function Collapse-BlockAtIndex {
    param(
        [object]$Editor,
        [int]$Index,
        [double]$Scale
    )

    $grips = Get-BlockGrips $Editor
    if ($grips.Count -le $Index) {
        throw "Expected at least $($Index + 1) block grips; found $($grips.Count)."
    }
    $summary = Get-NearestSummaryButton $Editor $grips[$Index] $Scale
    if ($null -eq $summary) {
        throw "Could not locate the summary control for block index $Index."
    }
    Write-Log ("collapse block {0}: {1}" -f
        $Index, (Get-ElementDetails $summary "summary"))
    Invoke-UiPattern $summary ([Windows.Automation.InvokePattern]::Pattern)
    Wait-WithLog "block $Index collapse and canvas rebuild" 250
}

function Expand-BlockById {
    param(
        [object]$Editor,
        [string]$BlockId,
        [object]$Metrics
    )

    $liveEditor = Get-LiveEditorRoot $Editor
    $summary = Wait-Until "block '$BlockId' before stable-ID expansion" {
        Find-ById $liveEditor $BlockId
    }
    $collapsed = -join @([char]0x6536, [char]0x5408)
    $expanded = -join @([char]0x5C55, [char]0x958B)
    if ($summary.Current.Name.IndexOf($expanded, [StringComparison]::Ordinal) -ge 0) {
        Write-Log ("stable-ID expansion: block={0}; already_expanded=true" -f $BlockId)
        return $summary
    }
    if ($summary.Current.Name.IndexOf($collapsed, [StringComparison]::Ordinal) -lt 0) {
        throw "Block '$BlockId' does not expose a collapsed/expanded state name."
    }
    Invoke-SendClick $summary $Metrics "block '$BlockId' stable-ID expansion"
    Wait-WithLog "block '$BlockId' realized subtree layout response" 250
    [void](Wait-ForWindowResponsive $Metrics.Hwnd `
        "block '$BlockId' window responsive after realized subtree layout")
    $liveEditor = Get-LiveEditorRoot $Editor
    $expandedSummary = Wait-Until "block '$BlockId' stable-ID expansion" {
        $candidate = Find-ById $liveEditor $BlockId
        if ($null -ne $candidate -and
            $candidate.Current.Name.IndexOf($expanded, [StringComparison]::Ordinal) -ge 0) {
            return $candidate
        }
        return $null
    }
    [void](Wait-ForLaidOutById $liveEditor $BlockId "block '$BlockId' expanded laid-out peer")
    Write-Log ("stable-ID expansion: block={0}; already_expanded=false" -f $BlockId)
    return $expandedSummary
}

function Expand-BlockChain {
    param(
        [object]$Editor,
        [string[]]$BlockIds,
        [object]$Metrics
    )

    $liveEditor = Get-LiveEditorRoot $Editor
    for ($index = 0; $index -lt $BlockIds.Count; $index++) {
        $blockId = $BlockIds[$index]
        $automationId = "Block." + $blockId
        [void](Wait-ForLaidOutById $liveEditor $automationId `
            "ancestor '$automationId' realized before expansion")
        [void](Expand-BlockById $liveEditor $automationId $Metrics)
        $liveEditor = Get-LiveEditorRoot $liveEditor
        if ($index + 1 -lt $BlockIds.Count) {
            $nextId = "Block." + $BlockIds[$index + 1]
            [void](Wait-ForLaidOutById $liveEditor $nextId `
                "descendant '$nextId' realized after expanding '$automationId'")
            Write-Log ("ancestor expansion: {0} -> {1}; stable-ID peer realized" -f
                $automationId, $nextId)
        }
    }
}

function Get-VisibleTextsByName {
    param(
        [object]$Editor,
        [object]$Scroller,
        [string]$Name
    )

    $scrollerRect = $Scroller.Current.BoundingRectangle
    $result = New-Object System.Collections.Generic.List[object]
    foreach ($text in (Find-ByControlType $Editor $ControlType::Text)) {
        try {
            $rect = $text.Current.BoundingRectangle
            if ($text.Current.Name -ne $Name -or $text.Current.IsOffscreen -or
                $rect.IsEmpty -or $rect.Width -le 0 -or $rect.Height -le 0) {
                continue
            }
            $centerX = $rect.X + ($rect.Width / 2.0)
            $centerY = $rect.Y + ($rect.Height / 2.0)
            if ($centerX -lt $scrollerRect.X -or $centerX -gt $scrollerRect.Right -or
                $centerY -lt $scrollerRect.Y -or $centerY -gt $scrollerRect.Bottom) {
                continue
            }
            $result.Add($text)
        }
        catch {
        }
    }
    return @($result | Sort-Object { $_.Current.BoundingRectangle.Y })
}

function Get-ChildMarkerForLabel {
    param(
        [object]$Editor,
        [object]$BodyLabel,
        [string]$PlusGlyph,
        [double]$Scale
    )

    $labelRect = $BodyLabel.Current.BoundingRectangle
    $markers = New-Object System.Collections.Generic.List[object]
    foreach ($button in (Find-ByControlType $Editor $ControlType::Button)) {
        try {
            $rect = $button.Current.BoundingRectangle
            if ($button.Current.Name -ne $PlusGlyph -or $button.Current.IsOffscreen -or
                $rect.IsEmpty -or $rect.Width -le 0 -or $rect.Height -le 0) {
                continue
            }
            if ($rect.X -lt $labelRect.X - (10 * $Scale) -or
                $rect.Y -lt $labelRect.Y -or
                $rect.Y -gt $labelRect.Bottom + (80 * $Scale)) {
                continue
            }
            $markers.Add($button)
        }
        catch {
        }
    }
    return $markers |
        Sort-Object { $_.Current.BoundingRectangle.Y } |
        Select-Object -First 1
}

function Get-DeepestChildMarker {
    param(
        [object]$Editor,
        [object]$Scroller,
        [string]$Label,
        [string]$PlusGlyph,
        [double]$Scale
    )

    $labels = @(Get-VisibleTextsByName $Editor $Scroller $Label)
    if ($labels.Count -eq 0) {
        return $null
    }
    $deepestLabel = $labels[$labels.Count - 1]
    Write-Log (Get-ElementDetails $deepestLabel "deepest_child_label")
    return Get-ChildMarkerForLabel $Editor $deepestLabel $PlusGlyph $Scale
}

function Get-VisibleReasonText {
    param(
        [object]$Editor,
        [string]$Contains
    )

    $editorRect = $Editor.Current.BoundingRectangle
    foreach ($reason in (Find-ByControlType $Editor $ControlType::Text)) {
        try {
            if ([string]::IsNullOrWhiteSpace($reason.Current.Name) -or
                ($Contains.Length -gt 0 -and
                 $reason.Current.Name.IndexOf(
                    $Contains, [StringComparison]::Ordinal) -lt 0)) {
                continue
            }
            $rect = $reason.Current.BoundingRectangle
            if ($rect.IsEmpty -or $rect.Width -le 0 -or $rect.Height -le 0) {
                continue
            }
            if ($rect.Bottom -le $editorRect.Top -or $rect.Top -ge $editorRect.Bottom -or
                $rect.Right -le $editorRect.Left -or $rect.X -ge $editorRect.Right) {
                continue
            }
            return $reason
        }
        catch {
        }
    }
    $walker = [Windows.Automation.TreeWalker]::RawViewWalker
    $pending = New-Object 'System.Collections.Generic.Queue[object]'
    $pending.Enqueue($Editor)
    for ($visited = 0; $visited -lt 500 -and $pending.Count -gt 0; $visited++) {
        $current = $pending.Dequeue()
        try {
            $name = $current.Current.Name
            if (-not [string]::IsNullOrWhiteSpace($name) -and
                ($Contains.Length -eq 0 -or
                 $name.IndexOf($Contains, [StringComparison]::Ordinal) -ge 0)) {
                $rect = $current.Current.BoundingRectangle
                if (-not $rect.IsEmpty -and $rect.Width -gt 0 -and $rect.Height -gt 0) {
                    if ($rect.Bottom -gt $editorRect.Top -and $rect.Top -lt $editorRect.Bottom -and
                        $rect.Right -gt $editorRect.Left -and $rect.X -lt $editorRect.Right) {
                        return $current
                    }
                }
            }
        }
        catch {
        }
        try {
            for ($child = $walker.GetFirstChild($current);
                 $null -ne $child;
                 $child = $walker.GetNextSibling($child)) {
                $pending.Enqueue($child)
            }
        }
        catch {
        }
    }
    return $null
}

function Get-DistanceOutsideUiRect {
    param(
        [double]$ScreenX,
        [double]$ScreenY,
        [object]$Rect
    )

    $dx = if ($ScreenX -lt $Rect.X) {
        $Rect.X - $ScreenX
    }
    elseif ($ScreenX -gt $Rect.Right) {
        $ScreenX - $Rect.Right
    }
    else {
        0
    }
    $dy = if ($ScreenY -lt $Rect.Y) {
        $Rect.Y - $ScreenY
    }
    elseif ($ScreenY -gt $Rect.Bottom) {
        $ScreenY - $Rect.Bottom
    }
    else {
        0
    }
    return [Math]::Sqrt(($dx * $dx) + ($dy * $dy))
}

function Get-VisibleInsertionMarker {
    param(
        [object]$Editor,
        [object]$Scroller,
        [string]$PlusGlyph
    )

    $scrollerRect = $Scroller.Current.BoundingRectangle
    $markers = New-Object System.Collections.Generic.List[object]
    foreach ($button in (Find-ByControlType $Editor $ControlType::Button)) {
        try {
            $rect = $button.Current.BoundingRectangle
            if ($button.Current.Name -ne $PlusGlyph -or
                $rect.IsEmpty -or $rect.Width -le 0 -or $rect.Height -le 0) {
                continue
            }
            $centerX = $rect.X + ($rect.Width / 2.0)
            $centerY = $rect.Y + ($rect.Height / 2.0)
            if ($centerX -lt $scrollerRect.X -or
                $centerX -gt $scrollerRect.Right -or
                $centerY -lt $scrollerRect.Y -or
                $centerY -gt $scrollerRect.Bottom) {
                continue
            }
            $markers.Add($button)
        }
        catch {
        }
    }
    return $markers |
        Sort-Object { $_.Current.BoundingRectangle.Y } |
        Select-Object -First 1
}

function Get-RepeatBodyMarker {
    param(
        [object]$Editor,
        [object]$BodyLabel,
        [string]$PlusGlyph,
        [double]$Scale
    )

    $labelRect = $BodyLabel.Current.BoundingRectangle
    $markers = New-Object System.Collections.Generic.List[object]
    foreach ($button in (Find-ByControlType $Editor $ControlType::Button)) {
        try {
            $rect = $button.Current.BoundingRectangle
            if ($button.Current.Name -ne $PlusGlyph -or
                $rect.IsEmpty -or $rect.Width -le 0 -or $rect.Height -le 0) {
                continue
            }
            if ($rect.X -lt $labelRect.X - (10 * $Scale) -or
                $rect.Y -lt $labelRect.Y -or
                $rect.Y -gt $labelRect.Bottom + (60 * $Scale)) {
                continue
            }
            $markers.Add($button)
        }
        catch {
        }
    }
    return $markers |
        Sort-Object { $_.Current.BoundingRectangle.Y } |
        Select-Object -First 1
}

function Set-ScrollTop {
    param([object]$Scroller)

    try {
        $pattern = [Windows.Automation.ScrollPattern]$Scroller.GetCurrentPattern(
            [Windows.Automation.ScrollPattern]::Pattern)
        $pattern.SetScrollPercent(
            [Windows.Automation.ScrollPattern]::NoScroll, 0)
    }
    catch {
        Write-Log ("scroll top unavailable; already at deterministic top: {0}" -f
            $_.Exception.Message)
    }
    Wait-WithLog "scroll editor canvas to top" 150
}

function Set-ScrollBottom {
    param([object]$Scroller)

    try {
        $pattern = [Windows.Automation.ScrollPattern]$Scroller.GetCurrentPattern(
            [Windows.Automation.ScrollPattern]::Pattern)
        $pattern.SetScrollPercent(
            [Windows.Automation.ScrollPattern]::NoScroll, 100)
    }
    catch {
        Write-Log ("scroll bottom unavailable; using current deterministic layout: {0}" -f
            $_.Exception.Message)
    }
    Wait-WithLog "scroll editor canvas to bottom" 150
}

function Maximize-TestWindow {
    param([IntPtr]$Hwnd)

    [void][CustomTriggerVerifyNative]::ShowWindow(
        $Hwnd, [CustomTriggerVerifyNative]::SW_MAXIMIZE)
    Wait-WithLog "maximize editor for stable live geometry" 250
}

function Restore-AndPositionTestWindow {
    param(
        [IntPtr]$Hwnd,
        [string]$Label,
        [int]$Width = 1050,
        [int]$Height = 760
    )

    [void][CustomTriggerVerifyNative]::ShowWindow(
        $Hwnd, [CustomTriggerVerifyNative]::SW_RESTORE)
    Wait-WithLog "restore editor for drag-out window space" 250

    $current = Get-WindowMetrics $Hwnd $Label
    $work = $current.WorkArea
    $availableWidth = ($work.Right - $work.Left) - 240
    $availableHeight = ($work.Bottom - $work.Top) - 220
    $actualWidth = [Math]::Max(850, [Math]::Min($Width, $availableWidth))
    $actualHeight = [Math]::Max(650, [Math]::Min($Height, $availableHeight))
    $x = $work.Left + 100
    $y = $work.Top + 100
    if (-not [CustomTriggerVerifyNative]::MoveWindow(
        $Hwnd, $x, $y, $actualWidth, $actualHeight, $true)) {
        $errorCode = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
        throw "MoveWindow failed for drag-out geometry; Win32Error=$errorCode."
    }
    Wait-WithLog "position editor to leave a drop-out region" 250
    return Write-WindowDiagnostics $Hwnd $Label
}

function Perform-Drag {
    param(
        [object]$SourceElement,
        [object]$TargetElement,
        [object]$Metrics,
        [string]$Name,
        [scriptblock]$AfterGrab = $null
    )

    $sourcePoint = Get-UiCenter $SourceElement $Metrics
    $scale = $Metrics.Scale
    $moveFlags = [CustomTriggerVerifyNative]::MOUSEEVENTF_MOVE -bor
                 [CustomTriggerVerifyNative]::MOUSEEVENTF_ABSOLUTE -bor
                 [CustomTriggerVerifyNative]::MOUSEEVENTF_VIRTUALDESK

    Write-Log ("DRAG {0}: {1}" -f
        $Name, (Get-ElementDetails $SourceElement "source"))
    if ($null -ne $TargetElement) {
        Write-Log ("DRAG {0}: {1}" -f
            $Name, (Get-ElementDetails $TargetElement "target"))
    }

    Set-ForegroundWindow $Metrics.Hwnd "drag $Name"
    Send-MouseInput $sourcePoint.X $sourcePoint.Y $moveFlags "mouse_hover" $Name $Metrics
    Wait-WithLog "hover settle before grab" 150
    Send-MouseInput $sourcePoint.X $sourcePoint.Y `
        ($moveFlags -bor [CustomTriggerVerifyNative]::MOUSEEVENTF_LEFTDOWN) `
        "mouse_down" $Name $Metrics
    Wait-WithLog "drag press settle" 80

    $activationX = $sourcePoint.X + (6 * $scale)
    $activationY = $sourcePoint.Y + (2 * $scale)
    Send-MouseInput $activationX $activationY $moveFlags "mouse_move" $Name $Metrics
    Wait-WithLog "drag threshold settle" 100

    if ($null -ne $AfterGrab) {
        $TargetElement = & $AfterGrab
    }
    if ($null -eq $TargetElement) {
        throw "Drag $Name did not resolve a target after the grab."
    }
    Write-Log ("DRAG {0}: {1}" -f
        $Name, (Get-ElementDetails $TargetElement "target_after_grab"))
    $targetPoint = Get-UiCenter $TargetElement $Metrics
    $dragOffsetFormat = "DRAG {0}: source_client_dip=({1:N2},{2:N2}); " +
        "target_client_dip=({3:N2},{4:N2}); target_client_delta_dip=({5:N2},{6:N2})"
    Write-Log ($dragOffsetFormat -f
        $Name,
        $sourcePoint.DipX,
        $sourcePoint.DipY,
        $targetPoint.DipX,
        $targetPoint.DipY,
        ($targetPoint.DipX - $sourcePoint.DipX),
        ($targetPoint.DipY - $sourcePoint.DipY))

    foreach ($fraction in @(0.25, 0.50, 0.75)) {
        $moveX = $activationX + (($targetPoint.X - $activationX) * $fraction)
        $moveY = $activationY + (($targetPoint.Y - $activationY) * $fraction)
        Send-MouseInput $moveX $moveY $moveFlags "mouse_move" $Name $Metrics
        Wait-WithLog ("drag path {0:P0} settle" -f $fraction) 85
    }
    Send-MouseInput $targetPoint.X $targetPoint.Y $moveFlags "mouse_move" $Name $Metrics
    Wait-WithLog "drop target settle" 140
    Send-MouseInput $targetPoint.X $targetPoint.Y `
        ($moveFlags -bor [CustomTriggerVerifyNative]::MOUSEEVENTF_LEFTUP) `
        "mouse_up" $Name $Metrics
    Wait-WithLog "drop commit settle" 300
}

function Invoke-ForegroundDrag {
    param(
        [object]$SourceElement,
        [scriptblock]$ResolveTarget,
        [object]$Metrics,
        [string]$Name,
        [scriptblock]$InspectAtTarget = $null,
        [switch]$CancelWithEscape
    )

    $sourcePoint = Get-UiCenter $SourceElement $Metrics
    $scale = $Metrics.Scale
    $moveFlags = [CustomTriggerVerifyNative]::MOUSEEVENTF_MOVE -bor
                 [CustomTriggerVerifyNative]::MOUSEEVENTF_ABSOLUTE -bor
                 [CustomTriggerVerifyNative]::MOUSEEVENTF_VIRTUALDESK

    Write-Log ("DRAG {0}: {1}" -f
        $Name, (Get-ElementDetails $SourceElement "source"))
    Set-ForegroundWindow $Metrics.Hwnd "drag $Name"
    Send-MouseInput $sourcePoint.X $sourcePoint.Y $moveFlags "mouse_hover" $Name $Metrics
    Wait-WithLog "hover settle before grab" 150
    Send-MouseInput $sourcePoint.X $sourcePoint.Y `
        ($moveFlags -bor [CustomTriggerVerifyNative]::MOUSEEVENTF_LEFTDOWN) `
        "mouse_down" $Name $Metrics
    Wait-WithLog "drag press settle" 80

    $activationX = $sourcePoint.X + (6 * $scale)
    $activationY = $sourcePoint.Y + (2 * $scale)
    Send-MouseInput $activationX $activationY $moveFlags "mouse_move" $Name $Metrics
    Wait-WithLog "drag threshold settle" 100

    $resolvedTarget = & $ResolveTarget
    if ($null -eq $resolvedTarget) {
        throw "Drag $Name did not resolve a target after the grab."
    }
    $isScreenPoint = $resolvedTarget.PSObject.Properties.Name -contains "IsScreenPoint" -and
        $resolvedTarget.IsScreenPoint
    if ($isScreenPoint) {
        $targetPoint = [pscustomobject]@{
            X = [double]$resolvedTarget.ScreenX
            Y = [double]$resolvedTarget.ScreenY
            DipX = ($resolvedTarget.ScreenX - $Metrics.ClientOrigin.X) / $Metrics.Scale
            DipY = ($resolvedTarget.ScreenY - $Metrics.ClientOrigin.Y) / $Metrics.Scale
        }
        Write-Log (("DRAG {0}: target_point: {1}; screen=({2:N1},{3:N1}); " +
            "client_dip=({4:N2},{5:N2})") -f
            $Name,
            $resolvedTarget.Description,
            $targetPoint.X,
            $targetPoint.Y,
            $targetPoint.DipX,
            $targetPoint.DipY)
    }
    else {
        Write-Log ("DRAG {0}: {1}" -f
            $Name, (Get-ElementDetails $resolvedTarget "target_after_grab"))
        $targetPoint = Get-UiCenter $resolvedTarget $Metrics
    }

    $dragOffsetFormat = "DRAG {0}: source_client_dip=({1:N2},{2:N2}); " +
        "target_client_dip=({3:N2},{4:N2}); target_client_delta_dip=({5:N2},{6:N2})"
    Write-Log ($dragOffsetFormat -f
        $Name,
        $sourcePoint.DipX,
        $sourcePoint.DipY,
        $targetPoint.DipX,
        $targetPoint.DipY,
        ($targetPoint.DipX - $sourcePoint.DipX),
        ($targetPoint.DipY - $sourcePoint.DipY))

    foreach ($fraction in @(0.25, 0.50, 0.75)) {
        $moveX = $activationX + (($targetPoint.X - $activationX) * $fraction)
        $moveY = $activationY + (($targetPoint.Y - $activationY) * $fraction)
        Send-MouseInput $moveX $moveY $moveFlags "mouse_move" $Name $Metrics
        Wait-WithLog ("drag path {0:P0} settle" -f $fraction) 85
    }
    Send-MouseInput $targetPoint.X $targetPoint.Y $moveFlags "mouse_move" $Name $Metrics
    Wait-WithLog "target feedback settle" 250
    Send-MouseInput $targetPoint.X $targetPoint.Y `
        $moveFlags "mouse_reassert_before_inspect" $Name $Metrics
    Wait-WithLog "target inspect reassert settle" 100

    $inspection = $null
    if ($null -ne $InspectAtTarget) {
        $inspection = & $InspectAtTarget $resolvedTarget $targetPoint
    }
    Send-MouseInput $targetPoint.X $targetPoint.Y `
        $moveFlags "mouse_reassert_before_release" $Name $Metrics
    Wait-WithLog "target release reassert settle" 120

    if ($CancelWithEscape) {
        Send-KeyInput `
            ([CustomTriggerVerifyNative]::VK_ESCAPE) "Escape" $Name
        Send-MouseInput $targetPoint.X $targetPoint.Y `
            ($moveFlags -bor [CustomTriggerVerifyNative]::MOUSEEVENTF_LEFTUP) `
            "mouse_up_after_escape" $Name $Metrics
        Wait-WithLog "escape cancellation settle" 350
    }
    else {
        Send-MouseInput $targetPoint.X $targetPoint.Y `
            ($moveFlags -bor [CustomTriggerVerifyNative]::MOUSEEVENTF_LEFTUP) `
            "mouse_up" $Name $Metrics
        Wait-WithLog "drop completion settle" 400
    }

    return [pscustomobject]@{
        SourcePoint = $sourcePoint
        TargetPoint = $targetPoint
        ResolvedTarget = $resolvedTarget
        Inspection = $inspection
    }
}

function Read-RuleDocument {
    param([string]$Path)

    if (-not [IO.File]::Exists($Path)) {
        return $null
    }
    try {
        $json = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)
        if ([string]::IsNullOrWhiteSpace($json)) {
            return $null
        }
        return $json | ConvertFrom-Json
    }
    catch {
        return $null
    }
}

function Add-RuleSequenceState {
    param(
        [object[]]$Blocks,
        [string]$Path,
        [int]$Depth,
        [object]$TreeLines,
        [object]$Signature
    )

    $items = @($Blocks)
    for ($index = 0; $index -lt $items.Count; $index++) {
        $block = $items[$index]
        $blockPath = "{0}[{1}]" -f $Path, $index
        $id = [string]$block.id
        $type = [string]$block.type
        $childCount = @($block.body).Count + @($block.then).Count +
            @($block.else).Count + @($block.elseIf).Count + @($block.branches).Count
        $paramsJson = if ($null -eq $block.params) {
            "{}"
        }
        else {
            $block.params | ConvertTo-Json -Compress -Depth 20
        }
        [void]$TreeLines.Add(
            ("{0}; depth={1}; id={2}; type={3}; child_slots={4}; params={5}" -f
                $blockPath, $Depth, $id, $type, $childCount, $paramsJson))
        [void]$Signature.Add(("{0};depth={1};id={2};type={3}" -f
            $blockPath, $Depth, $id, $type))

        Add-RuleSequenceState @($block.body) ($blockPath + ".body") ($Depth + 1) `
            $TreeLines $Signature
        Add-RuleSequenceState @($block.then) ($blockPath + ".then") ($Depth + 1) `
            $TreeLines $Signature
        $elseIfs = @($block.elseIf)
        for ($branchIndex = 0; $branchIndex -lt $elseIfs.Count; $branchIndex++) {
            Add-RuleSequenceState @($elseIfs[$branchIndex].body) `
                ("{0}.elseIf[{1}].body" -f $blockPath, $branchIndex) ($Depth + 1) `
                $TreeLines $Signature
        }
        Add-RuleSequenceState @($block.else) ($blockPath + ".else") ($Depth + 1) `
            $TreeLines $Signature
        $branches = @($block.branches)
        for ($branchIndex = 0; $branchIndex -lt $branches.Count; $branchIndex++) {
            Add-RuleSequenceState @($branches[$branchIndex].body) `
                ("{0}.branches[{1}].body" -f $blockPath, $branchIndex) ($Depth + 1) `
                $TreeLines $Signature
        }
    }
}

function Get-RuleState {
    param(
        [object]$Document
    )

    $rule = @($Document.rules)[0]
    $blocks = @($rule.blocks)
    $repeat = $blocks | Where-Object { $_.id -eq "drag_container" } | Select-Object -First 1
    $body = @()
    if ($null -ne $repeat) {
        $body = @($repeat.body)
    }
    $treeLines = New-Object 'System.Collections.Generic.List[string]'
    $signature = New-Object 'System.Collections.Generic.List[string]'
    Add-RuleSequenceState $blocks "root" 0 $treeLines $signature
    return [pscustomobject]@{
        RuleId = [string]$rule.id
        RootIds = @($blocks | ForEach-Object { [string]$_.id })
        RootTypes = @($blocks | ForEach-Object { [string]$_.type })
        RepeatBodyIds = @($body | ForEach-Object { [string]$_.id })
        RepeatBodyTypes = @($body | ForEach-Object { [string]$_.type })
        BlockCount = $treeLines.Count
        TreeLines = @($treeLines)
        Signature = ($signature -join "`n")
    }
}

function Write-RuleState {
    param(
        [string]$Name,
        [object]$State,
        [string]$RulesPath
    )

    $stateJson = [pscustomobject]@{
        rule_id = $State.RuleId
        block_count = $State.BlockCount
        root_ids = $State.RootIds
        repeat_body_ids = $State.RepeatBodyIds
    } | ConvertTo-Json -Compress -Depth 8
    Write-Log ("STATE {0}: {1}" -f $Name, $stateJson)
    Write-Log ("STATE {0}: rules_path={1}; rules[0].id={2}" -f
        $Name, $RulesPath, $State.RuleId)
    foreach ($line in $State.TreeLines) {
        Write-Log ("STATE {0}: {1}" -f $Name, $line)
    }
}

function Wait-ForRuleState {
    param(
        [string]$RulesPath,
        [scriptblock]$Predicate,
        [string]$Reason
    )

    return Wait-Until $Reason {
        $document = Read-RuleDocument $RulesPath
        if ($null -eq $document) {
            return $null
        }
        $state = Get-RuleState $document
        if (& $Predicate $state) {
            return $state
        }
        return $null
    }
}

function Save-EditorAndReadState {
    param(
        [object]$Editor,
        [string]$RulesPath
    )

    $save = Wait-Until "Editor.Save after editor interaction" {
        Find-ById $Editor "Editor.Save"
    }
    Write-Log (Get-ElementDetails $save "save_button")
    Invoke-UiPattern $save ([Windows.Automation.InvokePattern]::Pattern)
    Wait-WithLog "save validation and atomic rules.json write" 500
    $editorHandle = [int64]$Editor.Current.NativeWindowHandle
    $editorStillOpen = $false
    foreach ($window in (Get-AppWindows $script:appProcess.Id)) {
        if ([int64]$window.Current.NativeWindowHandle -eq $editorHandle) {
            $editorStillOpen = $true
            break
        }
    }
    if ($editorStillOpen) {
        $validation = Find-ById $Editor "ValidationSummaryText"
        throw ("Editor remained open after save; validation={0}" -f
            (Get-ElementDetails $validation "validation_summary"))
    }
    $document = $null
    for ($attempt = 0; $attempt -lt 20; $attempt++) {
        $document = Read-RuleDocument $RulesPath
        if ($null -ne $document) {
            break
        }
        Start-Sleep -Milliseconds 100
    }
    if ($null -eq $document) {
        throw "rules.json could not be parsed after save."
    }
    return Get-RuleState $document
}

function Open-RuleEditor {
    param(
        [int]$ProcessId,
        [object]$MainWindow,
        [string]$RuleId,
        [string]$RuleName
    )

    $previousHandles = @{}
    foreach ($window in (Get-AppWindows $ProcessId)) {
        $previousHandles[[int64]$window.Current.NativeWindowHandle] = $true
    }

    $rulesList = Wait-Until "main-window RulesItems control" {
        $list = Find-ById $MainWindow "RulesItems"
        if ($null -eq $list) {
            return $null
        }
        return $list
    }
    $ruleCardAutomationId = Get-RuleCardAutomationId $RuleId
    $ruleCard = Wait-Until "M1.5 rule card '$ruleCardAutomationId' in RulesItems" {
        $card = Find-ById $rulesList $ruleCardAutomationId
        if ($null -eq $card) {
            return $null
        }
        return $card
    }
    Write-Log (Get-ElementDetails $ruleCard "rule_card_target")
    $ruleText = Wait-Until "rule title '$RuleName' in RulesItems" {
        Find-ByName $ruleCard $RuleName $ControlType::Text
    }
    Write-Log (Get-ElementDetails $ruleText "rule_title_target")
    Write-Log (("rule_entry_path: M1.5 RulesItems > {0} > title '{1}'; " +
        "action=foreground SendInput single click (MouseLeftButtonUp)") -f
        $ruleCardAutomationId, $RuleName)
    $mainHwnd = [IntPtr]$MainWindow.Current.NativeWindowHandle
    $mainMetrics = Get-WindowMetrics $mainHwnd "rule_card_click"
    Invoke-SendClick $ruleCard $mainMetrics "M1.5 rule card '$RuleName'"
    Wait-WithLog "editor transition after M1.5 rule-card click" 300

    $editor = Wait-Until "rule editor window" {
        foreach ($window in (Get-AppWindows $ProcessId)) {
            $handle = [int64]$window.Current.NativeWindowHandle
            if ($handle -ne 0 -and -not $previousHandles.ContainsKey($handle)) {
                return $window
            }
        }
        return $null
    }
    [void](Wait-Until "editor CanvasScroller" {
        Find-ById $editor "CanvasScroller"
    })
    return $editor
}

function Start-IsolatedEditorSession {
    param(
        [string]$FixturePath,
        [string]$RuleName,
        [string]$Label,
        [string[]]$ExtraArguments = @()
    )

    Stop-OwnedApp
    $script:editor = $null
    $script:mainWindow = $null

    if ([string]::IsNullOrWhiteSpace($script:configRoot)) {
        throw "The isolated config root has not been initialized."
    }
    if (-not [IO.File]::Exists($FixturePath)) {
        throw "Fixture does not exist: $FixturePath"
    }

    $script:configDirectory = Join-Path $script:configRoot (
        "verify-drag-" + [Guid]::NewGuid().ToString("N"))
    [IO.Directory]::CreateDirectory($script:configDirectory) | Out-Null
    [void]$script:configDirectories.Add($script:configDirectory)

    $rulesPath = Join-Path $script:configDirectory "rules.json"
    $settingsPath = Join-Path $script:configDirectory "settings.json"
    Copy-Item -LiteralPath $FixturePath -Destination $rulesPath
    $settings = [ordered]@{
        schemaVersion = 3
        version = 3
        startWithWindows = $false
        minimizeToTray = $true
        confirmLock = $true
        confirmMute = $false
        logLevel = "normal"
        logTimestamp = $true
        logRetentionDays = 30
        historyLimit = 200
    } | ConvertTo-Json
    [IO.File]::WriteAllText(
        $settingsPath, $settings, (New-Object Text.UTF8Encoding($false)))

    $document = Read-RuleDocument $rulesPath
    if ($null -eq $document) {
        throw "Initial fixture rules.json could not be parsed: $FixturePath"
    }
    $state = Get-RuleState $document
    Write-Log ("SESSION {0}: fixture={1}" -f $Label, $FixturePath)
    Write-Log ("SESSION {0}: fixture_sha256={1}" -f
        $Label, (Get-FileHash -Algorithm SHA256 $FixturePath).Hash)
    Write-Log ("SESSION {0}: isolated_config={1}" -f $Label, $script:configDirectory)
    Write-RuleState ("before_{0}" -f $Label) $state $rulesPath

    Write-Log ("launch {0}: foreground candidate; args=--config '{1}'" -f
        $Label, $script:configDirectory)
    $launchArguments = @("--config", $script:configDirectory) + $ExtraArguments
    $script:appProcess = Start-Process `
        -FilePath $ExePath `
        -ArgumentList $launchArguments `
        -PassThru
    Write-Log ("launch {0}: pid={1}; process='{2}'" -f
        $Label, $script:appProcess.Id, $script:appProcess.ProcessName)

    $window = Wait-Until "main window 'CustomTrigger' for $Label" {
        Find-WindowByTitle $script:appProcess.Id "CustomTrigger"
    }
    $script:mainWindow = $window
    $mainHwnd = [IntPtr]$window.Current.NativeWindowHandle
    [void](Write-WindowDiagnostics $mainHwnd ("main_" + $Label))
    Write-Log ("process {0}: pid={1}; title='{2}'; hwnd=0x{3:X}" -f
        $Label,
        $script:appProcess.Id,
        (Get-WindowText $mainHwnd),
        $mainHwnd.ToInt64())
    $startedWindows = @(Get-AppWindows $script:appProcess.Id)
    Write-Log ("process {0}: isolated app pid={1}; top_level_windows={2}; config='{3}'" -f
        $Label, $script:appProcess.Id, $startedWindows.Count, $script:configDirectory)

    $script:editor = Open-RuleEditor `
        $script:appProcess.Id $script:mainWindow $state.RuleId $RuleName
    $editorHwnd = [IntPtr]$script:editor.Current.NativeWindowHandle
    Maximize-TestWindow $editorHwnd
    $metrics = Write-WindowDiagnostics $editorHwnd ("editor_" + $Label)
    Write-Log ("editor {0}: pid={1}; title='{2}'; hwnd=0x{3:X}" -f
        $Label,
        $script:appProcess.Id,
        (Get-WindowText $editorHwnd),
        $editorHwnd.ToInt64())
    $scroller = Find-ById $script:editor "CanvasScroller"
    if ($null -eq $scroller) {
        throw "Editor CanvasScroller was not found for $Label."
    }
    Write-Log (Get-ElementDetails $scroller "canvas_scroller")

    return [pscustomobject]@{
        Label = $Label
        FixturePath = $FixturePath
        ConfigDirectory = $script:configDirectory
        RulesPath = $rulesPath
        Process = $script:appProcess
        MainWindow = $script:mainWindow
        Editor = $script:editor
        Metrics = $metrics
        Scroller = $scroller
    }
}

function Close-CurrentAppSession {
    Stop-OwnedApp
    $script:appProcess = $null
    $script:editor = $null
    $script:mainWindow = $null
}

function Stop-OwnedApp {
    if ($null -eq $script:appProcess) {
        return
    }
    try {
        $script:appProcess.Refresh()
        if (-not $script:appProcess.HasExited) {
            Write-Log ("cleanup: stopping owned app pid={0}" -f $script:appProcess.Id)
            $script:appProcess.Kill()
            [void]$script:appProcess.WaitForExit(3000)
        }
        else {
            Write-Log ("cleanup: owned app pid={0} already exited" -f $script:appProcess.Id)
        }
        $script:appProcess = $null
    }
    catch {
        Write-Log ("cleanup warning: app stop failed: {0}" -f $_.Exception.Message)
    }
}

function Remove-OwnedConfigDirectories {
    $root = [IO.Path]::GetFullPath($script:configRoot)
    $separator = [IO.Path]::DirectorySeparatorChar
    foreach ($configDirectory in $script:configDirectories) {
        if ([string]::IsNullOrWhiteSpace($configDirectory)) {
            continue
        }
        try {
            $target = [IO.Path]::GetFullPath($configDirectory)
            $leaf = [IO.Path]::GetFileName($target)
            $withinRoot = $target.StartsWith(
                $root.TrimEnd($separator) + $separator,
                [StringComparison]::OrdinalIgnoreCase)
            $safeLeaf = $leaf.StartsWith(
                "verify-drag-", [StringComparison]::OrdinalIgnoreCase)
            if ([IO.Directory]::Exists($target) -and $withinRoot -and $safeLeaf) {
                Remove-Item -LiteralPath $target -Recurse -Force
                Write-Log ("cleanup: removed owned config directory {0}" -f $target)
            }
            else {
                Write-Log ("cleanup warning: refused to remove config directory {0}" -f
                    $target)
            }
        }
        catch {
            Write-Log ("cleanup warning: config cleanup failed: {0}" -f
                $_.Exception.Message)
        }
    }
}

function Write-CheckFailure {
    param(
        [string]$Check,
        [Exception]$Exception,
        [object]$Session,
        [string]$RulesPath
    )

    Write-Log ("{0}: FAIL; {1}" -f $Check, $Exception.ToString())
    Release-LeftMouseButtonSafely
    if ($null -ne $Session -and $null -ne $Session.Editor) {
        try {
            $hwnd = [IntPtr]$Session.Editor.Current.NativeWindowHandle
            [void](Write-WindowDiagnostics $hwnd ("failure_" + $Check))
        }
        catch {
            Write-Log ("{0}: FAIL diagnostics could not read editor rectangle: {1}" -f
                $Check, $_.Exception.Message)
        }
        try {
            [void](Write-CursorDiagnostics ("failure_" + $Check) $Session.Metrics)
        }
        catch {
            Write-Log ("{0}: FAIL diagnostics could not read cursor: {1}" -f
                $Check, $_.Exception.Message)
        }
    }
    if (-not [string]::IsNullOrWhiteSpace($RulesPath)) {
        try {
            $document = Read-RuleDocument $RulesPath
            if ($null -ne $document) {
                Write-RuleState ("failure_" + $Check) (Get-RuleState $document) $RulesPath
            }
            else {
                Write-Log ("{0}: FAIL diagnostics rules.json is unreadable: {1}" -f
                    $Check, $RulesPath)
            }
        }
        catch {
            Write-Log ("{0}: FAIL diagnostics could not read model state: {1}" -f
                $Check, $_.Exception.Message)
        }
    }
}

function Invoke-CheckDm1503 {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $session = $null
    Write-Log "D-M15-03: BEGIN whole-card editor activation"
    try {
        $session = Start-IsolatedEditorSession `
            (Join-Path $PSScriptRoot "fixtures\card-editor-verification.rules.json") `
            "D-M15-03 long rule card" "D_M15_03"
        $ruleId = "r_long"
        $cardId = Get-RuleCardAutomationId $ruleId
        $passes = New-Object System.Collections.Generic.List[bool]

        $centerDetails = Get-ElementDetails $session.Editor "center_editor"
        Write-Log ("D-M15-03 center click: PASS; editor={0}" -f $centerDetails)
        $passes.Add($true)
        Close-EditorWindow $session.Editor "D-M15-03 center"

        foreach ($point in @(
            [pscustomobject]@{ Name = "top-left"; X = 50; Y = 40 },
            [pscustomobject]@{
                Name = "bottom-right";
                X = 12;
                Y = 12;
                FromRight = $true;
                FromBottom = $true
            }
        )) {
            $previousHandles = @{}
            foreach ($window in (Get-AppWindows $script:appProcess.Id)) {
                $previousHandles[[int64]$window.Current.NativeWindowHandle] = $true
            }
            $card = Wait-Until "D-M15-03 $($point.Name) card" {
                Find-ById $session.MainWindow $cardId
            }
            $mainMetrics = Get-WindowMetrics `
                ([IntPtr]$session.MainWindow.Current.NativeWindowHandle) `
                ("D_M15_03_" + $point.Name)
            $click = Invoke-SendClickAtOffset $card $mainMetrics `
                ([double]$point.X) ([double]$point.Y) `
                ("D-M15-03 $($point.Name) card click") `
                -FromRight:([bool]$point.FromRight) `
                -FromBottom:([bool]$point.FromBottom)
            Write-Log (("D-M15-03 {0} click point: screen=({1:N1},{2:N1}); " +
                "offset_dip=({3:N1},{4:N1})") -f
                $point.Name, $click.ScreenX, $click.ScreenY,
                $click.OffsetXDip, $click.OffsetYDip)
            $editor = Wait-Until "D-M15-03 $($point.Name) editor" {
                foreach ($window in (Get-AppWindows $script:appProcess.Id)) {
                    $handle = [int64]$window.Current.NativeWindowHandle
                    if (-not $previousHandles.ContainsKey($handle)) {
                        return $window
                    }
                }
                return $null
            }
            $scroller = Find-ById $editor "CanvasScroller"
            $pointPassed = $null -ne $scroller
            $passes.Add([bool]$pointPassed)
            Write-Log ("D-M15-03 {0} click: {1}; editor={2}" -f
                $point.Name, $(if ($pointPassed) { "PASS" } else { "FAIL" }),
                (Get-ElementDetails $editor "editor"))
            Close-EditorWindow $editor ("D-M15-03 " + $point.Name)
        }

        $previousHandles = @{}
        foreach ($window in (Get-AppWindows $script:appProcess.Id)) {
            $previousHandles[[int64]$window.Current.NativeWindowHandle] = $true
        }
        $keyboardCard = Wait-Until "D-M15-03 keyboard card" {
            Find-ById $session.MainWindow $cardId
        }
        Set-ForegroundWindow `
            ([IntPtr]$session.MainWindow.Current.NativeWindowHandle) `
            "D-M15-03 keyboard activation"
        $keyboardCard.SetFocus()
        Write-Log (Get-ElementDetails $keyboardCard "D-M15-03 keyboard focus target")
        Send-KeyInput ([CustomTriggerVerifyNative]::VK_RETURN) "Enter" `
            "D-M15-03 focused rule card"
        $keyboardEditor = Wait-Until "D-M15-03 SetFocus+Enter editor" {
            foreach ($window in (Get-AppWindows $script:appProcess.Id)) {
                $handle = [int64]$window.Current.NativeWindowHandle
                if (-not $previousHandles.ContainsKey($handle)) {
                    return $window
                }
            }
            return $null
        }
        $keyboardPassed = $null -ne (Find-ById $keyboardEditor "CanvasScroller")
        $passes.Add([bool]$keyboardPassed)
        Write-Log ("D-M15-03 SetFocus+Enter: {0}; editor={1}" -f
            $(if ($keyboardPassed) { "PASS" } else { "FAIL" }),
            (Get-ElementDetails $keyboardEditor "editor"))
        Close-EditorWindow $keyboardEditor "D-M15-03 keyboard"

        $passed = -not ($passes -contains $false)
        Write-Log ("D-M15-03: {0}; positions={1}; elapsed={2:N1} ms" -f
            $(if ($passed) { "PASS" } else { "FAIL" }), $passes.Count,
            $timer.Elapsed.TotalMilliseconds)
        return $passed
    }
    catch {
        Write-CheckFailure "D-M15-03" $_.Exception $session ""
        Write-Log ("D-M15-03: FAIL; elapsed={0:N1} ms" -f
            $timer.Elapsed.TotalMilliseconds)
        return $false
    }
    finally {
        Close-CurrentAppSession
    }
}

function Invoke-CheckV001 {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $session = $null
    $rulesPath = ""
    Write-Log "V-001: BEGIN foreground drag reorder"
    try {
        $session = Start-IsolatedEditorSession `
            (Join-Path $PSScriptRoot "fixtures\drag-verification.rules.json") `
            "Drag verification" "V001"
        $rulesPath = $session.RulesPath
        $before = Get-RuleState (Read-RuleDocument $rulesPath)
        Set-ScrollTop $session.Scroller
        Collapse-FirstTwoBlocks $session.Editor $session.Metrics.Scale

        $grips = Get-VisibleBlockGrips `
            $session.Editor $session.Scroller
        if ($grips.Count -ne 3) {
            throw "V-001 expected three visible root grips; found $($grips.Count)."
        }
        $source = $grips[1]
        $target = Wait-Until "V-001 root front stable marker" {
            Find-ById $session.Editor "Editor.Sequence.Root.0"
        }
        if ($null -eq $target) {
            throw "V-001 did not find the root insertion marker."
        }

        Perform-Drag -SourceElement $source -TargetElement $target `
            -Metrics $session.Metrics -Name "V-001: wait above first block" `
            -AfterGrab {
                Wait-Until "V-001 current root front marker after grab" {
                    Find-ById $session.Editor "Editor.Sequence.Root.0"
                }
            }
        $after = Save-EditorAndReadState $session.Editor $rulesPath
        $expected = @("drag_second", "drag_first", "drag_container")
        $passed = (($after.RootIds -join ",") -eq ($expected -join ",")) -and
            ($after.BlockCount -eq $before.BlockCount)
        Write-Log ("V-001 before: root=[{0}]; block_count={1}" -f
            ($before.RootIds -join ","), $before.BlockCount)
        Write-Log ("V-001 after: root=[{0}]; block_count={1}; expected=[{2}]" -f
            ($after.RootIds -join ","), $after.BlockCount, ($expected -join ","))
        $status = if ($passed) { "PASS" } else { "FAIL" }
        Write-Log ("V-001: {0}; elapsed={1:N1} ms" -f
            $status, $timer.Elapsed.TotalMilliseconds)
        return $passed
    }
    catch {
        Write-CheckFailure "V-001" $_.Exception $session $rulesPath
        Write-Log ("V-001: FAIL; elapsed={0:N1} ms" -f $timer.Elapsed.TotalMilliseconds)
        return $false
    }
    finally {
        Close-CurrentAppSession
    }
}

function Invoke-CheckV002 {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $session = $null
    $rulesPath = ""
    Write-Log "V-002: BEGIN foreground drag into Repeat.Body"
    try {
        $session = Start-IsolatedEditorSession `
            (Join-Path $PSScriptRoot "fixtures\drag-verification-v002.rules.json") `
            "Drag verification V002" "V002"
        $rulesPath = $session.RulesPath
        $before = Get-RuleState (Read-RuleDocument $rulesPath)
        Set-ScrollTop $session.Scroller
        [void](Expand-BlockById $session.Editor "Block.drag_container" $session.Metrics)
        $session.Editor = Get-LiveEditorRoot $session.Editor

        $target = Wait-ForHittableById $session.Editor `
            "Editor.Sequence.Block.drag_container.Body.0" `
            "V-002 Repeat.Body hittable stable marker"
        $grips = Get-VisibleBlockGrips `
            $session.Editor $session.Scroller
        if ($grips.Count -ne 3) {
            throw "V-002 expected three visible root grips; found $($grips.Count)."
        }
        $source = Wait-Until "V-002 notification source" {
            Find-ById $session.Editor "Block.drag_first.Grip"
        }

        Perform-Drag -SourceElement $source -TargetElement $target `
            -Metrics $session.Metrics -Name "V-002: notification into Repeat.Body" `
            -AfterGrab {
                Wait-ForHittableById $session.Editor `
                    "Editor.Sequence.Block.drag_container.Body.0" `
                    "V-002 current Repeat.Body hittable marker after grab"
            }
        $after = Save-EditorAndReadState $session.Editor $rulesPath
        $expectedRoot = @("drag_second", "drag_container")
        $expectedBody = @("drag_first")
        $passed = (($after.RootIds -join ",") -eq ($expectedRoot -join ",")) -and
            (($after.RepeatBodyIds -join ",") -eq ($expectedBody -join ",")) -and
            ($after.BlockCount -eq $before.BlockCount)
        Write-Log ("V-002 before: root=[{0}]; repeat_body=[{1}]" -f
            ($before.RootIds -join ","), ($before.RepeatBodyIds -join ","))
        Write-Log (("V-002 after: root=[{0}]; repeat_body=[{1}]; expected_root=[{2}]; " +
            "expected_repeat_body=[{3}]") -f
            ($after.RootIds -join ","), ($after.RepeatBodyIds -join ","),
            ($expectedRoot -join ","), ($expectedBody -join ","))
        $status = if ($passed) { "PASS" } else { "FAIL" }
        Write-Log ("V-002: {0}; elapsed={1:N1} ms" -f
            $status, $timer.Elapsed.TotalMilliseconds)
        return $passed
    }
    catch {
        Write-CheckFailure "V-002" $_.Exception $session $rulesPath
        Write-Log ("V-002: FAIL; elapsed={0:N1} ms" -f $timer.Elapsed.TotalMilliseconds)
        return $false
    }
    finally {
        Close-CurrentAppSession
    }
}

function Invoke-CheckV003 {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $session = $null
    $rulesPath = ""
    Write-Log "V-003: BEGIN nested-depth-six rejection"
    try {
        $session = Start-IsolatedEditorSession `
            (Join-Path $PSScriptRoot "fixtures\drag-verification-v003.rules.json") `
            "Drag verification V003" "V003" `
            @("--expand-blocks", "depth_0,depth_1,depth_2,depth_3,depth_4,depth_5")
        $rulesPath = $session.RulesPath
        $before = Get-RuleState (Read-RuleDocument $rulesPath)
        $session.Editor = Get-LiveEditorRoot $session.Editor
        $session.Scroller = Find-ById $session.Editor "CanvasScroller"
        if ($null -eq $session.Scroller) {
            throw "V-003 editor scroller is missing after stable-ID initial expansion."
        }
        Write-Log ("V-003 stable-ID initial expansion: {0}" -f
            ((@("depth_0", "depth_1", "depth_2", "depth_3", "depth_4", "depth_5")) -join " > "))
        Set-ScrollBottom $session.Scroller
        Wait-WithLog "V-003 deep canvas layout settle" 250

        $grips = Get-VisibleBlockGrips `
            $session.Editor $session.Scroller
        if ($grips.Count -lt 1) {
            throw "V-003 expected the visible depth-six candidate grip; found none."
        }
        $source = Wait-Until "V-003 depth-six candidate source" {
            Find-ById $session.Editor "Block.depth_6_candidate.Grip"
        }
        $bodyLabel = -join @(
            [char]0x5B50, [char]0x5E8F, [char]0x5217, [char]0xFF08,
            [char]0x62D6, [char]0x5165, [char]0x9019, [char]0x88E1,
            [char]0xFF09)
        $limitPrefix = -join @([char]0x6700, [char]0x591A)
        $targetDescription = "depth_5.body[0] (would place depth_6_candidate at depth 6)"
        Write-Log ("V-003 attempted_target: {0}" -f $targetDescription)

        $dragResult = Invoke-ForegroundDrag `
            -SourceElement $source `
            -Metrics $session.Metrics `
            -Name "V-003: candidate to depth_5.body" `
            -ResolveTarget {
                Wait-ForHittableById $session.Editor `
                    "Editor.Sequence.Block.depth_5.Body.0" `
                    "V-003 deepest hittable child marker after grab"
            } `
            -InspectAtTarget {
                param($resolvedTarget, $targetPoint)
                Write-Log (Get-ElementDetails $resolvedTarget "V-003 actual illegal target")
                [void](Write-CursorDiagnostics "V-003 illegal target" $session.Metrics)
                $reason = Wait-Until "V-003 visible nesting-limit reason" {
                    Get-VisibleReasonText $session.Editor $limitPrefix
                }
                Write-Log (Get-ElementDetails $reason "V-003 nesting_limit_reason")
                $cursor = Write-CursorDiagnostics "V-003 illegal target" $session.Metrics
                return [pscustomobject]@{
                    ReasonText = $reason.Current.Name
                    ReasonRect = $reason.Current.BoundingRectangle
                    Cursor = $cursor
                }
            }
        $after = Save-EditorAndReadState $session.Editor $rulesPath
        $reasonOk = $dragResult.Inspection.ReasonText.Contains($limitPrefix) -and
            $dragResult.Inspection.ReasonText.Contains("5")
        $unchanged = $after.Signature -eq $before.Signature
        $passed = $reasonOk -and $unchanged
        Write-Log ("V-003 before: structure_signature={0}" -f
            ($before.Signature -replace "`n", " | "))
        Write-Log ("V-003 attempted target: {0}" -f $targetDescription)
        Write-Log ("V-003 rejection/hint: visible='{0}'; reason_rect={1}" -f
            $dragResult.Inspection.ReasonText,
            (Format-Rect $dragResult.Inspection.ReasonRect))
        Write-Log ("V-003 after: structure_signature={0}" -f
            ($after.Signature -replace "`n", " | "))
        Write-Log ("V-003 unchanged={0}; visible_reason={1}; block_count={2}->{3}" -f
            $unchanged, $reasonOk, $before.BlockCount, $after.BlockCount)
        $status = if ($passed) { "PASS" } else { "FAIL" }
        Write-Log ("V-003: {0}; elapsed={1:N1} ms" -f
            $status, $timer.Elapsed.TotalMilliseconds)
        return $passed
    }
    catch {
        Write-CheckFailure "V-003" $_.Exception $session $rulesPath
        Write-Log ("V-003: FAIL; elapsed={0:N1} ms" -f $timer.Elapsed.TotalMilliseconds)
        return $false
    }
    finally {
        Close-CurrentAppSession
    }
}

function Invoke-CheckV004Delete {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $session = $null
    $rulesPath = ""
    Write-Log "V-004 DELETE: BEGIN foreground drag-out"
    try {
        $session = Start-IsolatedEditorSession `
            (Join-Path $PSScriptRoot "fixtures/drag-verification-v004.rules.json") `
            "Drag verification V004" "V004_DELETE"
        $rulesPath = $session.RulesPath
        $before = Get-RuleState (Read-RuleDocument $rulesPath)
        $session.Metrics = Restore-AndPositionTestWindow `
            ([IntPtr]$session.Editor.Current.NativeWindowHandle) "V004_delete_editor"
        Set-ScrollTop $session.Scroller

        $grips = Get-VisibleBlockGrips `
            $session.Editor $session.Scroller
        if ($grips.Count -lt 1) {
            throw "V-004 delete expected a visible source grip; found none."
        }
        $source = Wait-Until "V-004 delete source" {
            Find-ById $session.Editor "Block.delete_me.Grip"
        }
        $sourcePoint = Get-UiCenter $source $session.Metrics
        $outPoint = [pscustomobject]@{
            IsScreenPoint = $true
            ScreenX = $session.Metrics.WindowRect.Right + 120
            ScreenY = $sourcePoint.Y
            Description = "outside editor window to the right"
        }
        if ($outPoint.ScreenX -ge $session.Metrics.MonitorRect.Right - 8) {
            throw "V-004 delete drop-out point has no monitor space."
        }

        $dragResult = Invoke-ForegroundDrag `
            -SourceElement $source `
            -Metrics $session.Metrics `
            -Name "V-004: block at least 80px outside canvas" `
            -ResolveTarget { $outPoint } `
            -InspectAtTarget {
                param($resolvedTarget, $targetPoint)
                $scrollerRect = $session.Scroller.Current.BoundingRectangle
                $outsidePx = Get-DistanceOutsideUiRect `
                    $targetPoint.X $targetPoint.Y $scrollerRect
                $outsideDip = $outsidePx / $session.Metrics.Scale
                $deleteText = -join @(
                    [char]0x653E, [char]0x958B, [char]0x4EE5,
                    [char]0x522A, [char]0x9664)
                $deleteState = Get-VisibleReasonText $session.Editor $deleteText
                Write-Log (Get-ElementDetails $deleteState "V-004 delete_state")
                Write-Log (("V-004 delete_state: distance_outside_canvas_px={0:N2}; " +
                    "distance_outside_canvas_dip={1:N2}") -f $outsidePx, $outsideDip)
                $cursor = Write-CursorDiagnostics "V-004 delete target" $session.Metrics
                return [pscustomobject]@{
                    DeleteText = if ($null -eq $deleteState) {
                        "<not exposed by UI Automation>"
                    }
                    else {
                        $deleteState.Current.Name
                    }
                    DistanceDip = $outsideDip
                    Cursor = $cursor
                }
            }
        $after = Save-EditorAndReadState $session.Editor $rulesPath
        $expected = @("keep_wait", "keep_container")
        $deletedIds = @($before.RootIds | Where-Object { $_ -notin $after.RootIds })
        $exactDelete = ($deletedIds.Count -eq 1) -and ($deletedIds[0] -eq "delete_me")
        $validRemainder = (($after.RootIds -join ",") -eq ($expected -join ",")) -and
            ($after.BlockCount -eq 2)
        $passed = $exactDelete -and $validRemainder -and
            ($dragResult.Inspection.DistanceDip -ge 80)
        Write-Log ("V-004 DELETE before: root=[{0}]; block_count={1}" -f
            ($before.RootIds -join ","), $before.BlockCount)
        Write-Log (("V-004 DELETE target: outside_canvas_dip={0:N2}; cursor_forbidden={1}; " +
            "ui_state='{2}'") -f
            $dragResult.Inspection.DistanceDip,
            $dragResult.Inspection.Cursor.IsForbidden,
            $dragResult.Inspection.DeleteText)
        Write-Log (("V-004 DELETE after: root=[{0}]; block_count={1}; " +
            "deleted=[{2}]; remaining_structure_valid={3}") -f
            ($after.RootIds -join ","), $after.BlockCount,
            ($deletedIds -join ","), $validRemainder)
        $status = if ($passed) { "PASS" } else { "FAIL" }
        Write-Log ("V-004 DELETE: {0}; elapsed={1:N1} ms" -f
            $status, $timer.Elapsed.TotalMilliseconds)
        return $passed
    }
    catch {
        Write-CheckFailure "V-004_DELETE" $_.Exception $session $rulesPath
        Write-Log ("V-004 DELETE: FAIL; elapsed={0:N1} ms" -f
            $timer.Elapsed.TotalMilliseconds)
        return $false
    }
    finally {
        Close-CurrentAppSession
    }
}

function Invoke-CheckV004Escape {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $session = $null
    $rulesPath = ""
    Write-Log "V-004 ESC: BEGIN foreground drag cancellation"
    try {
        $session = Start-IsolatedEditorSession `
            (Join-Path $PSScriptRoot "fixtures/drag-verification-v004.rules.json") `
            "Drag verification V004" "V004_ESCAPE"
        $rulesPath = $session.RulesPath
        $before = Get-RuleState (Read-RuleDocument $rulesPath)
        $beforeHash = (Get-FileHash -Algorithm SHA256 $rulesPath).Hash
        Set-ScrollTop $session.Scroller
        Collapse-FirstTwoBlocks $session.Editor $session.Metrics.Scale

        $grips = Get-BlockGrips $session.Editor
        if ($grips.Count -lt 1) {
            throw "V-004 Esc expected a source grip; found none."
        }
        $source = $grips[0]
        $sourceRect = $source.Current.BoundingRectangle
        $sourceCenterX = $sourceRect.X + ($sourceRect.Width / 2.0)
        $sourceCenterY = $sourceRect.Y + ($sourceRect.Height / 2.0)

        $dragResult = Invoke-ForegroundDrag `
            -SourceElement $source `
            -Metrics $session.Metrics `
            -Name "V-004: Escape before drop" `
            -ResolveTarget {
                Wait-Until "V-004 Esc root marker after grab" {
                    Find-ById $session.Editor "Editor.Sequence.Root.0"
                }
            } `
            -InspectAtTarget {
                param($resolvedTarget, $targetPoint)
                Write-Log (Get-ElementDetails $resolvedTarget "V-004 Esc target before Escape")
                return $true
            } `
            -CancelWithEscape

        $afterHash = (Get-FileHash -Algorithm SHA256 $rulesPath).Hash
        $afterGrips = Get-BlockGrips $session.Editor
        $sourceRestored = $false
        if ($afterGrips.Count -eq 3) {
            $restoredRect = $afterGrips[0].Current.BoundingRectangle
            $restoredCenterX = $restoredRect.X + ($restoredRect.Width / 2.0)
            $restoredCenterY = $restoredRect.Y + ($restoredRect.Height / 2.0)
            $restoredDistance = [Math]::Sqrt(
                [Math]::Pow($restoredCenterX - $sourceCenterX, 2) +
                [Math]::Pow($restoredCenterY - $sourceCenterY, 2))
            $sourceRestored = $restoredDistance -le 1.5
            Write-Log (("V-004 ESC source position: before=({0:N2},{1:N2}); " +
                "after=({2:N2},{3:N2}); distance_px={4:N2}") -f
                $sourceCenterX, $sourceCenterY, $restoredCenterX, $restoredCenterY,
                $restoredDistance)
        }
        $diskUnchanged = $beforeHash -eq $afterHash
        $persisted = Save-EditorAndReadState $session.Editor $rulesPath
        $modelUnchanged = $before.Signature -eq $persisted.Signature
        $passed = $sourceRestored -and $diskUnchanged -and $modelUnchanged -and
            ($persisted.BlockCount -eq $before.BlockCount)
        Write-Log ("V-004 ESC before: root=[{0}]; block_count={1}; sha256={2}" -f
            ($before.RootIds -join ","), $before.BlockCount, $beforeHash)
        Write-Log (("V-004 ESC after: root=[{0}]; block_count={1}; sha256_before_drop={2}; " +
            "source_restored={3}; data_mutated={4}") -f
            ($persisted.RootIds -join ","), $persisted.BlockCount, $afterHash,
            $sourceRestored, (-not $diskUnchanged -or -not $modelUnchanged))
        $status = if ($passed) { "PASS" } else { "FAIL" }
        Write-Log ("V-004 ESC: {0}; elapsed={1:N1} ms" -f
            $status, $timer.Elapsed.TotalMilliseconds)
        return $passed
    }
    catch {
        Write-CheckFailure "V-004_ESCAPE" $_.Exception $session $rulesPath
        Write-Log ("V-004 ESC: FAIL; elapsed={0:N1} ms" -f
            $timer.Elapsed.TotalMilliseconds)
        return $false
    }
    finally {
        Close-CurrentAppSession
    }
}

function Invoke-CheckV010 {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $session = $null
    $rulesPath = ""
    Write-Log "V-010: BEGIN invalid-drop cursor and reason feedback"
    try {
        $session = Start-IsolatedEditorSession `
            (Join-Path $PSScriptRoot "fixtures/drag-verification-v010.rules.json") `
            "Drag verification V010" "V010"
        $rulesPath = $session.RulesPath
        $before = Get-RuleState (Read-RuleDocument $rulesPath)
        Set-ScrollTop $session.Scroller

        $grips = Get-VisibleBlockGrips `
            $session.Editor $session.Scroller
        if ($grips.Count -ne 2) {
            throw "V-010 expected two visible root grips; found $($grips.Count)."
        }
        $source = Wait-Until "V-010 invalid source" {
            Find-ById $session.Editor "Block.invalid_source.Grip"
        }
        $invalidFragment = -join @(
            [char]0x4E0D, [char]0x80FD, [char]0x62D6,
            [char]0x9032, [char]0x5BB9, [char]0x5668)
        [void](Expand-BlockById $session.Editor "Block.invalid_container" $session.Metrics)
        $session.Editor = Get-LiveEditorRoot $session.Editor
        $target = Wait-ForHittableById $session.Editor `
            "Editor.Sequence.Block.invalid_container.Body.0" `
            "V-010 Repeat.Body hittable stable target"

        $dragResult = Invoke-ForegroundDrag `
            -SourceElement $source `
            -Metrics $session.Metrics `
            -Name "V-010: terminal action into Repeat.Body" `
            -ResolveTarget {
                Wait-ForHittableById $session.Editor `
                    "Editor.Sequence.Block.invalid_container.Body.0" `
                    "V-010 current illegal hittable target after grab"
            } `
            -InspectAtTarget {
                param($resolvedTarget, $targetPoint)
                Write-Log (Get-ElementDetails $resolvedTarget "V-010 illegal target")
                [void](Write-CursorDiagnostics "V-010 illegal target settle" $session.Metrics)
                $reason = Wait-Until "V-010 visible invalid-drop reason" {
                    Get-VisibleReasonText $session.Editor $invalidFragment
                }
                Write-Log (Get-ElementDetails $reason "V-010 invalid_reason")
                $cursor = Wait-Until "V-010 Windows forbidden cursor" {
                    $current = Get-NativeCursorState
                    if ($current.IsForbidden) {
                        return $current
                    }
                    return $null
                }
                [void](Write-CursorDiagnostics "V-010 illegal target" $session.Metrics)
                return [pscustomobject]@{
                    ReasonText = $reason.Current.Name
                    ReasonRect = $reason.Current.BoundingRectangle
                    Cursor = $cursor
                }
            }
        $after = Save-EditorAndReadState $session.Editor $rulesPath
        $unchanged = $before.Signature -eq $after.Signature
        $reasonOk = $dragResult.Inspection.ReasonText.Contains($invalidFragment)
        $cursorOk = $dragResult.Inspection.Cursor.IsForbidden
        $passed = $cursorOk -and $reasonOk -and $unchanged
        Write-Log ("V-010 before: root=[{0}]; structure_signature={1}" -f
            ($before.RootIds -join ","),
            ($before.Signature -replace "`n", " | "))
        Write-Log ("V-010 cursor: forbidden={0}; handle=0x{1:X}; expected_handle=0x{2:X}" -f
            $dragResult.Inspection.Cursor.IsForbidden,
            $dragResult.Inspection.Cursor.Handle.ToInt64(),
            $dragResult.Inspection.Cursor.ForbiddenHandle.ToInt64())
        Write-Log ("V-010 visible_reason='{0}'; rect={1}" -f
            $dragResult.Inspection.ReasonText,
            (Format-Rect $dragResult.Inspection.ReasonRect))
        Write-Log ("V-010 after: root=[{0}]; structure_signature={1}; unchanged={2}" -f
            ($after.RootIds -join ","),
            ($after.Signature -replace "`n", " | "), $unchanged)
        $status = if ($passed) { "PASS" } else { "FAIL" }
        Write-Log ("V-010: {0}; elapsed={1:N1} ms" -f
            $status, $timer.Elapsed.TotalMilliseconds)
        return $passed
    }
    catch {
        Write-CheckFailure "V-010" $_.Exception $session $rulesPath
        Write-Log ("V-010: FAIL; elapsed={0:N1} ms" -f $timer.Elapsed.TotalMilliseconds)
        return $false
    }
    finally {
        Close-CurrentAppSession
    }
}

$exitCode = 1
try {
    Write-Log ("RUN_TIMESTAMP: {0:o}" -f [DateTimeOffset]::Now)
    if (-not [IO.File]::Exists($ExePath)) {
        throw "Candidate EXE does not exist: $ExePath"
    }
    $fixturePaths = [ordered]@{
        "D-M15-03" = Join-Path $PSScriptRoot "fixtures\card-editor-verification.rules.json"
        V001 = Join-Path $PSScriptRoot "fixtures\drag-verification.rules.json"
        V002 = Join-Path $PSScriptRoot "fixtures\drag-verification-v002.rules.json"
        V003 = Join-Path $PSScriptRoot "fixtures\drag-verification-v003.rules.json"
        V004 = Join-Path $PSScriptRoot "fixtures\drag-verification-v004.rules.json"
        V010 = Join-Path $PSScriptRoot "fixtures\drag-verification-v010.rules.json"
    }
    foreach ($entry in $fixturePaths.GetEnumerator()) {
        if (-not [IO.File]::Exists($entry.Value)) {
            throw "Schema-v3 fixture for $($entry.Key) does not exist: $($entry.Value)"
        }
        try {
            $null = Get-Content -Raw -LiteralPath $entry.Value | ConvertFrom-Json
        }
        catch {
            throw "Fixture for $($entry.Key) is not valid JSON: $($entry.Value); $($_.Exception.Message)"
        }
        Write-Log ("fixture {0}: {1}; sha256={2}" -f
            $entry.Key, $entry.Value, (Get-FileHash -Algorithm SHA256 $entry.Value).Hash)
    }

    Write-Log ("EXE: {0}" -f $ExePath)
    Write-Log ("exe_sha256: {0}" -f (Get-FileHash -Algorithm SHA256 $ExePath).Hash)
    $conflicts = @(Get-Process -Name "CustomTrigger" -ErrorAction SilentlyContinue)
    if ($conflicts.Count -gt 0) {
        foreach ($conflict in $conflicts) {
            $path = ""
            try {
                $path = $conflict.Path
            }
            catch {
            }
            Write-Log ("conflict: pid={0}; path='{1}'; title='{2}'" -f
                $conflict.Id, $path, $conflict.MainWindowTitle)
        }
        throw "A conflicting CustomTrigger process is already running; it was not stopped."
    }
    Write-Log "conflicting_processes: none; PASS"

    if ([string]::IsNullOrWhiteSpace($ConfigPath)) {
        $script:configRoot = [IO.Path]::GetTempPath().TrimEnd(
            [IO.Path]::DirectorySeparatorChar)
    }
    else {
        if (-not [IO.Path]::IsPathRooted($ConfigPath)) {
            $ConfigPath = [IO.Path]::GetFullPath(
                (Join-Path (Get-Location).Path $ConfigPath))
        }
        $script:configRoot = [IO.Path]::GetFullPath($ConfigPath)
        [IO.Directory]::CreateDirectory($script:configRoot) | Out-Null
    }

    if (-not [string]::IsNullOrWhiteSpace($OnlyCheck) -and $OnlyChecks.Count -gt 0) {
        throw "Use either -OnlyCheck or -OnlyChecks, not both."
    }
    $checkOrder = if ($OnlyChecks.Count -gt 0) {
        $OnlyChecks -join ","
    }
    elseif ([string]::IsNullOrWhiteSpace($OnlyCheck)) {
        "D-M15-03,V-001,V-002,V-003,V-004-delete,V-004-escape,V-010"
    }
    else {
        $OnlyCheck
    }
    Write-Log ("CHECK ORDER: {0}" -f $checkOrder)
    $results = [ordered]@{}
    if ($OnlyChecks.Count -gt 0) {
        foreach ($checkName in $OnlyChecks) {
            $singleResult = switch ($checkName) {
                "D-M15-03" { Invoke-CheckDm1503; break }
                "V-001" { Invoke-CheckV001; break }
                "V-002" { Invoke-CheckV002; break }
                "V-003" { Invoke-CheckV003; break }
                "V-004-delete" { Invoke-CheckV004Delete; break }
                "V-004-escape" { Invoke-CheckV004Escape; break }
                "V-010" { Invoke-CheckV010; break }
            }
            $results[$checkName] = [bool]$singleResult
        }
    }
    elseif ([string]::IsNullOrWhiteSpace($OnlyCheck)) {
        $results["D-M15-03"] = [bool](Invoke-CheckDm1503)
        $results["V-001"] = [bool](Invoke-CheckV001)
        $results["V-002"] = [bool](Invoke-CheckV002)
        $results["V-003"] = [bool](Invoke-CheckV003)
        $results["V-004-delete"] = [bool](Invoke-CheckV004Delete)
        $results["V-004-escape"] = [bool](Invoke-CheckV004Escape)
        $results["V-010"] = [bool](Invoke-CheckV010)
    }
    else {
        $singleResult = $false
        switch ($OnlyCheck) {
            "D-M15-03" { $singleResult = Invoke-CheckDm1503; break }
            "V-001" { $singleResult = Invoke-CheckV001; break }
            "V-002" { $singleResult = Invoke-CheckV002; break }
            "V-003" { $singleResult = Invoke-CheckV003; break }
            "V-004-delete" { $singleResult = Invoke-CheckV004Delete; break }
            "V-004-escape" { $singleResult = Invoke-CheckV004Escape; break }
            "V-010" { $singleResult = Invoke-CheckV010; break }
        }
        $results[$OnlyCheck] = [bool]$singleResult
    }

    $failures = @($results.GetEnumerator() | Where-Object { -not $_.Value })
    $script:failed = $failures.Count -gt 0
    $resultParts = @($results.GetEnumerator() | ForEach-Object {
        "{0}={1}" -f $_.Key, $(if ($_.Value) { "PASS" } else { "FAIL" })
    })
    $overall = if (-not $script:failed) { "PASS" } else { "FAIL" }
    $resultFormat = "RESULT: {0}; {1}; elapsed={2:N1} ms; exit_code={3}; " +
        "standalone=UI-Automation+SendInput"
    Write-Log ($resultFormat -f
        $overall,
        ($resultParts -join "; "),
        $script:clock.Elapsed.TotalMilliseconds,
        $(if ($script:failed) { 1 } else { 0 }))
    $exitCode = if ($script:failed) { 1 } else { 0 }
}
catch {
    $script:failed = $true
    Write-Log ("FATAL: {0}" -f $_.Exception.ToString())
    Write-Log ("RESULT: FAIL; elapsed={0:N1} ms; exit_code=1" -f
        $script:clock.Elapsed.TotalMilliseconds)
    $exitCode = 1
}
finally {
    Close-CurrentAppSession
    Remove-OwnedConfigDirectories
    Write-TranscriptFile
}

exit $exitCode
