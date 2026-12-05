[CmdletBinding()]
param(
    [string]$ExePath = "",
    [ValidateRange(5, 300)]
    [int]$TimeoutSeconds = 30,
    [string]$ConfigPath = "",
    [string]$OutputPath = "",
    [switch]$SelfTestOnly
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

$script:transcript = New-Object 'System.Collections.Generic.List[string]'
$script:clock = [System.Diagnostics.Stopwatch]::StartNew()
$script:appProcess = $null
$script:configDirectory = $null
$script:configRoot = $null
$script:outputFullPath = $null
$script:failed = $false
$script:editor = $null
$script:mainWindow = $null

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
if ([string]::IsNullOrWhiteSpace($ExePath)) {
    $ExePath = Join-Path $repoRoot "dist\CustomTrigger-m1-rc\CustomTrigger.exe"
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

if (-not ("CustomTriggerVerifyNative" -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class CustomTriggerVerifyNative
{
    public const uint INPUT_MOUSE = 0;
    public const uint MOUSEEVENTF_MOVE = 0x0001;
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
    public const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    public const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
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
    public struct INPUT
    {
        public uint type;
        public MOUSEINPUT mi;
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

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT point);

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

    return $Root.FindFirst(
        $TreeScope::Descendants,
        (New-Object Windows.Automation.PropertyCondition(
            $AutomationElement::AutomationIdProperty, $Id)))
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
    $cursor = New-Object CustomTriggerVerifyNative+POINT
    [void][CustomTriggerVerifyNative]::GetCursorPos([ref]$cursor)

    $inputFormat = "{0}: target={1}; screen=({2:N1},{3:N1}); " +
        "client_offset_px=({4:N1},{5:N1}); client_offset_dip=({6:N2},{7:N2}); " +
        "absolute=({8},{9}); flags=0x{10:X4}; cursor=({11},{12})"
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
        $cursor.Y)
    if ([Math]::Abs($cursor.X - $ScreenX) -gt 1.5 -or
        [Math]::Abs($cursor.Y - $ScreenY) -gt 1.5) {
        $cursorErrorFormat = "Cursor position mismatch after {0}: " +
            "expected=({1:N1},{2:N1}), actual=({3},{4})."
        throw ($cursorErrorFormat -f $Event, $ScreenX, $ScreenY, $cursor.X, $cursor.Y)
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

function Get-BlockGrips {
    param(
        [object]$Editor,
        [string]$HandleGlyph
    )

    $result = New-Object System.Collections.Generic.List[object]
    foreach ($button in (Find-ByControlType $Editor $ControlType::Button)) {
        try {
            $glyphCondition = New-Object Windows.Automation.PropertyCondition(
                $AutomationElement::NameProperty, $HandleGlyph)
            $glyph = $button.FindFirst($TreeScope::Descendants, $glyphCondition)
            if ($null -ne $glyph) {
                $result.Add($button)
            }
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
            $glyphCondition = New-Object Windows.Automation.PropertyCondition(
                $AutomationElement::NameProperty, [string][char]0x2261)
            if ($null -ne $button.FindFirst($TreeScope::Descendants, $glyphCondition)) {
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
        $grips = Get-BlockGrips $Editor ([string][char]0x2261)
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

    $pattern = [Windows.Automation.ScrollPattern]$Scroller.GetCurrentPattern(
        [Windows.Automation.ScrollPattern]::Pattern)
    $pattern.SetScrollPercent(
        [Windows.Automation.ScrollPattern]::NoScroll, 0)
    Wait-WithLog "scroll editor canvas to top" 150
}

function Set-ScrollBottom {
    param([object]$Scroller)

    $pattern = [Windows.Automation.ScrollPattern]$Scroller.GetCurrentPattern(
        [Windows.Automation.ScrollPattern]::Pattern)
    $pattern.SetScrollPercent(
        [Windows.Automation.ScrollPattern]::NoScroll, 100)
    Wait-WithLog "scroll editor canvas to bottom" 150
}

function Maximize-TestWindow {
    param([IntPtr]$Hwnd)

    [void][CustomTriggerVerifyNative]::ShowWindow(
        $Hwnd, [CustomTriggerVerifyNative]::SW_MAXIMIZE)
    Wait-WithLog "maximize editor for stable live geometry" 250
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
    return [pscustomobject]@{
        RuleId = [string]$rule.id
        RootIds = @($blocks | ForEach-Object { [string]$_.id })
        RootTypes = @($blocks | ForEach-Object { [string]$_.type })
        RepeatBodyIds = @($body | ForEach-Object { [string]$_.id })
        RepeatBodyTypes = @($body | ForEach-Object { [string]$_.type })
    }
}

function Write-RuleState {
    param(
        [string]$Name,
        [object]$State,
        [string]$RulesPath
    )

    $stateJson = $State | ConvertTo-Json -Compress -Depth 8
    Write-Log ("STATE {0}: {1}" -f $Name, $stateJson)
    Write-Log ("STATE {0}: rules_path={1}; rules[0].id={2}" -f
        $Name, $RulesPath, $State.RuleId)
    for ($index = 0; $index -lt $State.RootIds.Count; $index++) {
        Write-Log ("STATE {0}: rules[0].blocks[{1}].id={2}; type={3}" -f
            $Name, $index, $State.RootIds[$index], $State.RootTypes[$index])
    }
    for ($index = 0; $index -lt $State.RepeatBodyIds.Count; $index++) {
        Write-Log ("STATE {0}: rules[0].blocks[drag_container].body[{1}].id={2}; type={3}" -f
            $Name, $index, $State.RepeatBodyIds[$index], $State.RepeatBodyTypes[$index])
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

    $save = Find-ById $Editor "SaveButton"
    if ($null -eq $save) {
        throw "SaveButton was not found."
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
    $ruleText = Wait-Until "rule title '$RuleName' in RulesItems" {
        Find-ByName $rulesList $RuleName $ControlType::Text
    }
    Write-Log (Get-ElementDetails $ruleText "rule_title_target")
    $moreButton = Find-ByName $MainWindow ([string][char]0x22EF) $ControlType::Button
    if ($null -eq $moreButton) {
        throw "The rule overflow button was not found."
    }
    Write-Log (Get-ElementDetails $moreButton "rule_overflow_button")
    Invoke-UiPattern $moreButton ([Windows.Automation.InvokePattern]::Pattern)
    Wait-WithLog "rule context menu open" 250

    $editMenu = Wait-Until "candidate-owned rule context menu" {
        $items = Find-ProcessMenuItems $ProcessId
        if ($items.Count -eq 0) {
            return $null
        }
        return $items[0]
    }
    Write-Log (Get-ElementDetails $editMenu "rule_edit_menu")
    Invoke-UiPattern $editMenu ([Windows.Automation.InvokePattern]::Pattern)
    Wait-WithLog "editor transition after rule edit menu" 300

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
    }
    catch {
        Write-Log ("cleanup warning: app stop failed: {0}" -f $_.Exception.Message)
    }
}

function Remove-OwnedConfigDirectory {
    if ([string]::IsNullOrWhiteSpace($script:configDirectory)) {
        return
    }
    try {
        $target = [IO.Path]::GetFullPath($script:configDirectory)
        $root = [IO.Path]::GetFullPath($script:configRoot)
        $leaf = [IO.Path]::GetFileName($target)
        $separator = [IO.Path]::DirectorySeparatorChar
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
            Write-Log ("cleanup warning: refused to remove config directory {0}" -f $target)
        }
    }
    catch {
        Write-Log ("cleanup warning: config cleanup failed: {0}" -f $_.Exception.Message)
    }
}

$exitCode = 1
try {
    if (-not [IO.File]::Exists($ExePath)) {
        throw "Candidate EXE does not exist: $ExePath"
    }
    $fixturePath = Join-Path $PSScriptRoot "fixtures\drag-verification.rules.json"
    if (-not [IO.File]::Exists($fixturePath)) {
        throw "Schema-v3 drag fixture does not exist: $fixturePath"
    }

    Write-Log ("EXE: {0}" -f $ExePath)
    Write-Log ("fixture: {0}" -f $fixturePath)
    Write-Log ("exe_sha256: {0}" -f (Get-FileHash -Algorithm SHA256 $ExePath).Hash)
    Write-Log ("fixture_sha256: {0}" -f (Get-FileHash -Algorithm SHA256 $fixturePath).Hash)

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
            $ConfigPath = [IO.Path]::GetFullPath((Join-Path (Get-Location).Path $ConfigPath))
        }
        $script:configRoot = [IO.Path]::GetFullPath($ConfigPath)
        [IO.Directory]::CreateDirectory($script:configRoot) | Out-Null
    }
    $script:configDirectory = Join-Path $script:configRoot (
        "verify-drag-" + [Guid]::NewGuid().ToString("N"))
    [IO.Directory]::CreateDirectory($script:configDirectory) | Out-Null

    $rulesPath = Join-Path $script:configDirectory "rules.json"
    $settingsPath = Join-Path $script:configDirectory "settings.json"
    Copy-Item -LiteralPath $fixturePath -Destination $rulesPath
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
    [IO.File]::WriteAllText($settingsPath, $settings, (New-Object Text.UTF8Encoding($false)))
    Write-Log ("isolated_config: {0}" -f $script:configDirectory)
    Write-Log ("rules_path: {0}" -f $rulesPath)

    $initialDocument = Read-RuleDocument $rulesPath
    if ($null -eq $initialDocument) {
        throw "Initial fixture rules.json could not be parsed."
    }
    $initialState = Get-RuleState $initialDocument
    Write-RuleState "before_action_A" $initialState $rulesPath
    $expectedInitial = @("drag_first", "drag_second", "drag_container")
    Test-True (($initialState.RootIds -join ",") -eq ($expectedInitial -join ",")) `
        "Initial fixture root order is not $($expectedInitial -join ',')."

    Write-Log ("launch: foreground candidate pid pending; args=--config '{0}'" -f
        $script:configDirectory)
    $script:appProcess = Start-Process `
        -FilePath $ExePath `
        -ArgumentList @("--config", $script:configDirectory) `
        -PassThru
    Write-Log ("launch: pid={0}; process='{1}'" -f
        $script:appProcess.Id, $script:appProcess.ProcessName)

    $window = Wait-Until "main window 'CustomTrigger' for candidate pid" {
        Find-WindowByTitle $script:appProcess.Id "CustomTrigger"
    }
    $script:mainWindow = $window
    $mainHwnd = [IntPtr]$window.Current.NativeWindowHandle
    [void](Write-WindowDiagnostics $mainHwnd "main")
    Write-Log ("process: pid={0}; title='{1}'; hwnd=0x{2:X}" -f
        $script:appProcess.Id,
        (Get-WindowText $mainHwnd),
        $mainHwnd.ToInt64())

    $script:editor = Open-RuleEditor `
        $script:appProcess.Id $script:mainWindow "Drag verification"
    $editorHwnd = [IntPtr]$script:editor.Current.NativeWindowHandle
    Maximize-TestWindow $editorHwnd
    $editorMetrics = Write-WindowDiagnostics $editorHwnd "editor"
    Write-Log ("editor process: pid={0}; title='{1}'; hwnd=0x{2:X}" -f
        $script:appProcess.Id,
        (Get-WindowText $editorHwnd),
        $editorHwnd.ToInt64())

    $scroller = Find-ById $script:editor "CanvasScroller"
    if ($null -eq $scroller) {
        throw "Editor CanvasScroller was not found."
    }
    Write-Log (Get-ElementDetails $scroller "canvas_scroller")
    Set-ScrollTop $scroller
    Collapse-FirstTwoBlocks $script:editor $editorMetrics.Scale

    $grips = Get-BlockGrips $script:editor ([string][char]0x2261)
    if ($grips.Count -ne 3) {
        throw "Expected three drag grips after collapsing first two blocks; found $($grips.Count)."
    }
    for ($index = 0; $index -lt $grips.Count; $index++) {
        Write-Log (Get-ElementDetails $grips[$index] "grip[$index]")
    }
    $sourceA = $grips[1]
    $targetA = Get-VisibleInsertionMarker `
        $script:editor $scroller ([string][char]0xFF0B)
    if ($null -eq $targetA) {
        throw "No visible root insertion marker was found for action A."
    }

    Perform-Drag -SourceElement $sourceA -TargetElement $targetA `
        -Metrics $editorMetrics -Name "A: block 2 upward to slot 1" `
        -AfterGrab {
            Wait-Until "current root insertion marker after grab" {
                Get-VisibleInsertionMarker `
                    $script:editor $scroller ([string][char]0xFF0B)
            }
        }
    $afterA = Save-EditorAndReadState $script:editor $rulesPath
    Write-RuleState "after_action_A" $afterA $rulesPath
    $expectedA = @("drag_second", "drag_first", "drag_container")
    $actionAPassed = (($afterA.RootIds -join ",") -eq ($expectedA -join ",")) -and
                     ($afterA.RepeatBodyIds.Count -eq 0)
    $statusA = if ($actionAPassed) { "PASS" } else { "FAIL" }
    Write-Log ("ACTION A: {0}; expected_root={1}; actual_root={2}; repeat_body=[{3}]" -f
        $statusA,
        ($expectedA -join ","),
        ($afterA.RootIds -join ","),
        ($afterA.RepeatBodyIds -join ","))
    $script:failed = $script:failed -or (-not $actionAPassed)

    $window = Wait-Until "main window after action A save" {
        Find-WindowByTitle $script:appProcess.Id "CustomTrigger"
    }
    $script:mainWindow = $window
    $script:editor = Open-RuleEditor `
        $script:appProcess.Id $script:mainWindow "Drag verification"
    $editorHwnd = [IntPtr]$script:editor.Current.NativeWindowHandle
    Maximize-TestWindow $editorHwnd
    $editorMetrics = Write-WindowDiagnostics $editorHwnd "editor_action_B"
    $scroller = Find-ById $script:editor "CanvasScroller"
    if ($null -eq $scroller) {
        throw "Editor CanvasScroller was not found for action B."
    }
    Set-ScrollTop $scroller
    Collapse-FirstTwoBlocks $script:editor $editorMetrics.Scale

    Write-RuleState "before_action_B" $afterA $rulesPath
    $grips = Get-BlockGrips $script:editor ([string][char]0x2261)
    if ($grips.Count -ne 3) {
        throw "Expected three drag grips for action B; found $($grips.Count)."
    }
    $sourceB = $grips[1]
    $bodyLabel = -join @(
        [char]0x5B50, [char]0x5E8F, [char]0x5217, [char]0xFF08,
        [char]0x62D6, [char]0x5165, [char]0x9019, [char]0x88E1,
        [char]0xFF09)
    $targetB = Find-ByName $script:editor $bodyLabel $ControlType::Text
    if ($null -eq $targetB) {
        throw "Repeat body target label was not found."
    }
    Write-Log (Get-ElementDetails $targetB "repeat_body_label_target")
    $targetB = Get-RepeatBodyMarker `
        $script:editor $targetB ([string][char]0xFF0B) $editorMetrics.Scale
    if ($null -eq $targetB) {
        throw "Repeat body insertion marker was not found."
    }
    Write-Log (Get-ElementDetails $targetB "repeat_body_insertion_target")

    Perform-Drag -SourceElement $sourceB -TargetElement $targetB `
        -Metrics $editorMetrics -Name "B: notification into Repeat.Body" `
        -AfterGrab {
            Wait-Until "current Repeat.Body target after grab" {
                $currentLabel = Find-ByName `
                    $script:editor $bodyLabel $ControlType::Text
                if ($null -eq $currentLabel) {
                    return $null
                }
                Get-RepeatBodyMarker $script:editor $currentLabel `
                    ([string][char]0xFF0B) $editorMetrics.Scale
            }
        }
    $afterB = Save-EditorAndReadState $script:editor $rulesPath
    Write-RuleState "after_action_B" $afterB $rulesPath
    $expectedRootB = @("drag_second", "drag_container")
    $expectedBodyB = @("drag_first")
    $actionBPassed = (($afterB.RootIds -join ",") -eq ($expectedRootB -join ",")) -and
                     (($afterB.RepeatBodyIds -join ",") -eq ($expectedBodyB -join ","))
    $statusB = if ($actionBPassed) { "PASS" } else { "FAIL" }
    $actionBFormat = "ACTION B: {0}; expected_root={1}; actual_root={2}; " +
        "expected_repeat_body={3}; actual_repeat_body={4}"
    Write-Log ($actionBFormat -f
        $statusB,
        ($expectedRootB -join ","),
        ($afterB.RootIds -join ","),
        ($expectedBodyB -join ","),
        ($afterB.RepeatBodyIds -join ","))
    $script:failed = $script:failed -or (-not $actionBPassed)

    $overall = if (-not $script:failed) { "PASS" } else { "FAIL" }
    $resultFormat = "RESULT: {0}; action_A={1}; action_B={2}; elapsed={3:N1} ms; " +
        "exit_code={4}; standalone=UI-Automation+SendInput"
    Write-Log ($resultFormat -f
        $overall, $statusA, $statusB, $script:clock.Elapsed.TotalMilliseconds,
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
    Stop-OwnedApp
    Remove-OwnedConfigDirectory
    Write-TranscriptFile
}

exit $exitCode
