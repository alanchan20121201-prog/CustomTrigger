[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ExePath,
    [string]$OutputPath = "",
    [ValidateRange(5, 120)]
    [int]$TimeoutSeconds = 30
)

$ErrorActionPreference = "Stop"
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
$ExePath = [IO.Path]::GetFullPath(
    $(if ([IO.Path]::IsPathRooted($ExePath)) { $ExePath }
      else { Join-Path $repo $ExePath }))
$configSource = Join-Path $repo "artifacts\g4-m15-review\run\rc8b\cfg-100\rules.json"
$transcript = [System.Collections.Generic.List[string]]::new()
$appProcess = $null
$configDirectory = $null

function Write-ProbeLog {
    param([string]$Message)
    $line = "[{0:o}] {1}" -f [DateTimeOffset]::Now, $Message
    $transcript.Add($line)
    [Console]::Out.WriteLine($line)
}

function Wait-ProbeUntil {
    param(
        [string]$Description,
        [scriptblock]$Operation
    )
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        $result = & $Operation
        if ($null -ne $result -and $result -ne $false) {
            Write-ProbeLog ("PASS wait: {0}; elapsed={1:N0} ms" -f
                $Description, $watch.Elapsed.TotalMilliseconds)
            return $result
        }
        Start-Sleep -Milliseconds 100
    }
    throw "Timed out waiting for $Description."
}

function Find-UiaById {
    param(
        [Windows.Automation.AutomationElement]$Root,
        [string]$AutomationId
    )
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty,
        $AutomationId)
    return $Root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}

function Get-AppWindows {
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ProcessIdProperty,
        $appProcess.Id)
    return @([Windows.Automation.AutomationElement]::RootElement.FindAll(
        [Windows.Automation.TreeScope]::Children, $condition))
}

function Get-FocusedDescription {
    $focused = [Windows.Automation.AutomationElement]::FocusedElement
    return [pscustomobject]@{
        AutomationId = $focused.Current.AutomationId
        ControlType = $focused.Current.ControlType.ProgrammaticName
        Name = $focused.Current.Name
    }
}

function Format-Rect {
    param([Windows.Rect]$Rect)
    return ("x={0:N1},y={1:N1},w={2:N1},h={3:N1}" -f
        $Rect.X, $Rect.Y, $Rect.Width, $Rect.Height)
}

function Test-FiniteDouble {
    param([double]$Value)
    return -not [double]::IsNaN($Value) -and -not [double]::IsInfinity($Value)
}

function Describe-Card {
    param(
        [Windows.Automation.AutomationElement]$Element,
        [string]$Label
    )
    $invoke = "unsupported"
    $scrollItem = "unsupported"
    try {
        [void]$Element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern)
        $invoke = "supported"
    }
    catch {
    }
    try {
        [void]$Element.GetCurrentPattern([Windows.Automation.ScrollItemPattern]::Pattern)
        $scrollItem = "supported"
    }
    catch {
    }
    $current = $Element.Current
    $line = ("{0}: type={1}; invoke={2}; scrollItem={3}; id='{4}'; " +
        "name='{5}'; class='{6}'; focusable={7}; focused={8}; " +
        "offscreen={9}; rect={10}") -f
        $Label,
        $current.ControlType.ProgrammaticName,
        $invoke,
        $scrollItem,
        $current.AutomationId,
        $current.Name,
        $current.ClassName,
        $current.IsKeyboardFocusable,
        $current.HasKeyboardFocus,
        $current.IsOffscreen,
        (Format-Rect $current.BoundingRectangle)
    Write-ProbeLog $line
    return [pscustomobject]@{
        InvokeSupported = $invoke -eq "supported"
        ScrollItemSupported = $scrollItem -eq "supported"
        Type = $current.ControlType.ProgrammaticName
        Id = $current.AutomationId
        Name = $current.Name
        Focusable = $current.IsKeyboardFocusable
        Focused = $current.HasKeyboardFocus
        Offscreen = $current.IsOffscreen
        Rect = $current.BoundingRectangle
    }
}

function Assert-Probe {
    param(
        [bool]$Condition,
        [string]$Message
    )
    if (-not $Condition) {
        throw "ASSERTION FAILED: $Message"
    }
    Write-ProbeLog "ASSERT PASS: $Message"
}

function Set-ForegroundWindowChecked {
    param([IntPtr]$Hwnd)
    [void][Rc11Native]::SetForegroundWindow($Hwnd)
    Start-Sleep -Milliseconds 250
}

function Send-Key {
    param(
        [int]$VirtualKey,
        [string]$Name
    )
    [Rc11Native]::keybd_event([byte]$VirtualKey, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 70
    [Rc11Native]::keybd_event([byte]$VirtualKey, 0, 2, [UIntPtr]::Zero)
    Write-ProbeLog "keyboard: $Name"
    Start-Sleep -Milliseconds 180
}

function Set-CardFocus {
    param(
        [Windows.Automation.AutomationElement]$Main,
        [Windows.Automation.AutomationElement]$List,
        [string]$AutomationId
    )
    Set-ForegroundWindowChecked ([IntPtr]$Main.Current.NativeWindowHandle)
    $card = Find-UiaById $List $AutomationId
    if ($null -eq $card) {
        throw "Cannot focus missing card $AutomationId."
    }
    $card.SetFocus()
    [void](Wait-ProbeUntil "focus start $AutomationId" {
        $focused = Get-FocusedDescription
        if ($focused.AutomationId -eq $AutomationId) { return $focused }
        return $null
    })
}

if (-not [IO.File]::Exists($ExePath)) {
    throw "Candidate EXE does not exist: $ExePath"
}
if (-not [IO.File]::Exists($configSource)) {
    throw "100-rule fixture does not exist: $configSource"
}
$conflicts = @(Get-Process -Name "CustomTrigger" -ErrorAction SilentlyContinue)
if ($conflicts.Count -gt 0) {
    throw "A conflicting CustomTrigger process is running; no process was stopped."
}

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class Rc11Native {
    [DllImport("user32.dll")]
    public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")]
    public static extern void keybd_event(
        byte virtualKey, byte scanCode, uint flags, UIntPtr extraInfo);
}
'@
[void][Rc11Native]::SetThreadDpiAwarenessContext([IntPtr](-4))

$exitCode = 1
try {
    Write-ProbeLog "RC11 native UIA and input probe"
    Write-ProbeLog ("exe={0}; sha256={1}" -f $ExePath,
        (Get-FileHash -Algorithm SHA256 -LiteralPath $ExePath).Hash)
    $configDirectory = Join-Path ([IO.Path]::GetTempPath()) (
        "ct-rc11-uia-" + [Guid]::NewGuid().ToString("N"))
    [IO.Directory]::CreateDirectory($configDirectory) | Out-Null
    Copy-Item -LiteralPath $configSource -Destination (
        Join-Path $configDirectory "rules.json")
    $appProcess = Start-Process -FilePath $ExePath `
        -ArgumentList @("--config", $configDirectory) -PassThru
    Write-ProbeLog "launch: pid=$($appProcess.Id); config=$configDirectory"

    $main = Wait-ProbeUntil "main window" {
        foreach ($window in Get-AppWindows) {
            if ($window.Current.ClassName -eq "Window" -and
                $window.Current.Name -ne "") {
                return $window
            }
        }
        return $null
    }
    Write-ProbeLog ("main: hwnd=0x{0:X}; name='{1}'; rect={2}" -f
        [int64]$main.Current.NativeWindowHandle, $main.Current.Name,
        (Format-Rect $main.Current.BoundingRectangle))
    $list = Wait-ProbeUntil "RulesItems production peer" {
        Find-UiaById $main "RulesItems"
    }
    Assert-Probe ($list.Current.ControlType -eq [Windows.Automation.ControlType]::List) `
        "RulesItems is a UIA List"
    $first = Find-UiaById $list "RuleCard.r_001"
    $last = Wait-ProbeUntil "last rule card peer RuleCard.r_100" {
        Find-UiaById $list "RuleCard.r_100"
    }
    Assert-Probe ($null -ne $first) "first rule card is present"
    $firstInfo = Describe-Card $first "r_001 initial"
    $lastInfo = Describe-Card $last "r_100 initial"
    Assert-Probe ($lastInfo.Type -eq "ControlType.ListItem") `
        "r_100 is ControlType.ListItem"
    Assert-Probe ($lastInfo.Id -eq "RuleCard.r_100") `
        "r_100 retains RuleCard.r_100 AutomationId"
    Assert-Probe ([bool]$lastInfo.InvokeSupported) `
        "r_100 supports InvokePattern"
    Assert-Probe ([bool]$lastInfo.ScrollItemSupported) `
        "r_100 supports ScrollItemPattern"
    Assert-Probe ($lastInfo.Focusable) "r_100 is keyboard focusable"
    Assert-Probe (-not $lastInfo.Rect.IsEmpty -and
        (Test-FiniteDouble $lastInfo.Rect.X) -and
        (Test-FiniteDouble $lastInfo.Rect.Y) -and
        (Test-FiniteDouble $lastInfo.Rect.Width) -and
        (Test-FiniteDouble $lastInfo.Rect.Height) -and
        $lastInfo.Rect.Width -gt 0 -and $lastInfo.Rect.Height -gt 0) `
        "r_100 BoundingRectangle is finite and nonzero"

    $scrollItem = [Windows.Automation.ScrollItemPattern]$last.GetCurrentPattern(
        [Windows.Automation.ScrollItemPattern]::Pattern)
    $scrollItem.ScrollIntoView()
    Start-Sleep -Milliseconds 700
    $last = Find-UiaById $list "RuleCard.r_100"
    $lastScrolled = Describe-Card $last "r_100 after ScrollIntoView"
    Assert-Probe (-not $lastScrolled.Offscreen -and
        $lastScrolled.Rect.Width -gt 0 -and $lastScrolled.Rect.Height -gt 0) `
        "ScrollIntoView exposes finite on-screen r_100 geometry"

    Set-CardFocus $main $list "RuleCard.r_001"
    $focusStart = Get-FocusedDescription
    Write-ProbeLog ("focus after SetFocus: id='{0}'; type={1}" -f
        $focusStart.AutomationId, $focusStart.ControlType)
    Send-Key 0x23 "End"
    $focusEnd = Wait-ProbeUntil "End focus on r_100" {
        $focused = Get-FocusedDescription
        if ($focused.AutomationId -eq "RuleCard.r_100") { return $focused }
        return $null
    }
    Write-ProbeLog ("focus after End: id='{0}'; type={1}" -f
        $focusEnd.AutomationId, $focusEnd.ControlType)
    $expectedKeys = @(
        @{ Vk = 0x25; Name = "Left"; Id = "RuleCard.r_099" },
        @{ Vk = 0x27; Name = "Right"; Id = "RuleCard.r_100" },
        @{ Vk = 0x26; Name = "Up"; Id = "RuleCard.r_097" },
        @{ Vk = 0x28; Name = "Down"; Id = "RuleCard.r_100" }
    )
    foreach ($expected in $expectedKeys) {
        Send-Key $expected.Vk $expected.Name
        $actual = Get-FocusedDescription
        Write-ProbeLog ("direction: {0} -> '{1}' ({2})" -f
            $expected.Name, $actual.AutomationId, $actual.ControlType)
        Assert-Probe ($actual.AutomationId -eq $expected.Id) `
            "$($expected.Name) moves focus to $($expected.Id)"
    }

    Write-ProbeLog "PASS: rc11 native UIA peer, focus, End, and arrow-key probe"
    $exitCode = 0
}
catch {
    Write-ProbeLog ("FAIL: {0}" -f $_.Exception.ToString())
}
finally {
    if ($null -ne $appProcess) {
        try {
            $appProcess.Refresh()
            if (-not $appProcess.HasExited) {
                Write-ProbeLog "cleanup: stopping owned pid=$($appProcess.Id)"
                $appProcess.Kill()
                [void]$appProcess.WaitForExit(5000)
            }
        }
        catch {
            Write-ProbeLog ("cleanup warning: {0}" -f $_.Exception.Message)
        }
    }
    if ($null -ne $configDirectory -and
        [IO.Directory]::Exists($configDirectory) -and
        ([IO.Path]::GetFileName($configDirectory)).StartsWith(
            "ct-rc11-uia-", [StringComparison]::Ordinal)) {
        Remove-Item -LiteralPath $configDirectory -Recurse -Force
    }
    if (-not [string]::IsNullOrWhiteSpace($OutputPath)) {
        $OutputPath = [IO.Path]::GetFullPath(
            $(if ([IO.Path]::IsPathRooted($OutputPath)) { $OutputPath }
              else { Join-Path $repo $OutputPath }))
        $parent = [IO.Path]::GetDirectoryName($OutputPath)
        if (-not [string]::IsNullOrWhiteSpace($parent)) {
            [IO.Directory]::CreateDirectory($parent) | Out-Null
        }
        [IO.File]::WriteAllLines($OutputPath, $transcript,
            [Text.UTF8Encoding]::new($false))
    }
}

exit $exitCode
