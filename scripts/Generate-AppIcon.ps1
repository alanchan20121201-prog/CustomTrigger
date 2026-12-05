param(
    [string]$OutputPath = (Join-Path $PSScriptRoot '..\src\CustomTrigger\Assets\app.ico')
)

Add-Type -AssemblyName System.Drawing
$resolvedOutput = [System.IO.Path]::GetFullPath($OutputPath)
$directory = [System.IO.Path]::GetDirectoryName($resolvedOutput)
[System.IO.Directory]::CreateDirectory($directory) | Out-Null

$bitmap = [System.Drawing.Bitmap]::new(256, 256)
$graphics = [System.Drawing.Graphics]::FromImage($bitmap)
$graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$graphics.Clear([System.Drawing.Color]::Transparent)
$background = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(52, 104, 245))
$graphics.FillEllipse($background, 12, 12, 232, 232)
$bolt = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::White)
$points = [System.Drawing.Point[]]@(
    [System.Drawing.Point]::new(145, 42),
    [System.Drawing.Point]::new(72, 145),
    [System.Drawing.Point]::new(122, 145),
    [System.Drawing.Point]::new(104, 214),
    [System.Drawing.Point]::new(188, 108),
    [System.Drawing.Point]::new(137, 108)
)
$graphics.FillPolygon($bolt, $points)
$handle = $bitmap.GetHicon()
$icon = [System.Drawing.Icon]::FromHandle($handle)
$stream = [System.IO.File]::Create($resolvedOutput)
$icon.Save($stream)
$stream.Dispose()
$icon.Dispose()
$bolt.Dispose()
$background.Dispose()
$graphics.Dispose()
$bitmap.Dispose()
Write-Output $resolvedOutput
