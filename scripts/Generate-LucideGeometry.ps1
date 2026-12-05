param(
    [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = "Stop"
$iconDirectory = Join-Path $RepositoryRoot "mockups\icons"
$outputPath = Join-Path $RepositoryRoot "src\CustomTrigger\Themes\Icons.xaml"
if (-not (Test-Path -LiteralPath $iconDirectory)) {
    throw "Lucide source directory not found: $iconDirectory"
}

function Get-Attribute {
    param(
        [System.Xml.XmlElement]$Element,
        [string]$Name
    )
    return $Element.GetAttribute($Name)
}

function Convert-PathData {
    param([string]$Data)
    return $Data.Replace('&', '&amp;').Replace('"', '&quot;')
}

$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add('<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"')
$lines.Add('                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">')
$lines.Add('    <!-- Generated from mockups/icons: Lucide v0.468.0, ISC. Do not edit by hand. -->')

foreach ($file in Get-ChildItem -LiteralPath $iconDirectory -Filter "*.svg" | Sort-Object Name) {
    [xml]$svg = Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8
    $name = [System.IO.Path]::GetFileNameWithoutExtension($file.Name)
    $lines.Add("    <GeometryGroup x:Key=`"Lucide.$name`">")
    foreach ($node in $svg.svg.ChildNodes) {
        if ($node -isnot [System.Xml.XmlElement]) {
            continue
        }
        switch ($node.LocalName) {
            "path" {
                $data = Convert-PathData (Get-Attribute $node "d")
                $lines.Add("        <PathGeometry Figures=`"$data`" />")
            }
            "circle" {
                $cx = Get-Attribute $node "cx"
                $cy = Get-Attribute $node "cy"
                $r = Get-Attribute $node "r"
                $lines.Add("        <EllipseGeometry Center=`"$cx,$cy`" RadiusX=`"$r`" RadiusY=`"$r`" />")
            }
            "line" {
                $x1 = Get-Attribute $node "x1"
                $y1 = Get-Attribute $node "y1"
                $x2 = Get-Attribute $node "x2"
                $y2 = Get-Attribute $node "y2"
                $lines.Add("        <LineGeometry StartPoint=`"$x1,$y1`" EndPoint=`"$x2,$y2`" />")
            }
            "rect" {
                $x = Get-Attribute $node "x"
                $y = Get-Attribute $node "y"
                if ($x.Length -eq 0) { $x = "0" }
                if ($y.Length -eq 0) { $y = "0" }
                $width = Get-Attribute $node "width"
                $height = Get-Attribute $node "height"
                $radius = Get-Attribute $node "rx"
                if ($radius.Length -eq 0) { $radius = "0" }
                $lines.Add("        <RectangleGeometry Rect=`"$x,$y,$width,$height`" RadiusX=`"$radius`" RadiusY=`"$radius`" />")
            }
            "polyline" {
                $tokens = (Get-Attribute $node "points") -split '[\s,]+' |
                    Where-Object { $_.Length -gt 0 }
                $pairs = for ($index = 0; $index + 1 -lt $tokens.Count; $index += 2) {
                    "$($tokens[$index]),$($tokens[$index + 1])"
                }
                $lines.Add("        <PathGeometry Figures=`"M $($pairs -join ' L ')`" />")
            }
            "polygon" {
                $tokens = (Get-Attribute $node "points") -split '[\s,]+' |
                    Where-Object { $_.Length -gt 0 }
                $pairs = for ($index = 0; $index + 1 -lt $tokens.Count; $index += 2) {
                    "$($tokens[$index]),$($tokens[$index + 1])"
                }
                $lines.Add("        <PathGeometry Figures=`"M $($pairs -join ' L ') Z`" />")
            }
            default {
                throw "Unsupported SVG element <$($node.LocalName)> in $($file.Name)"
            }
        }
    }
    $lines.Add("    </GeometryGroup>")
}
$lines.Add("</ResourceDictionary>")

$utf8 = [System.Text.UTF8Encoding]::new($false)
[System.IO.File]::WriteAllText($outputPath, ($lines -join [Environment]::NewLine) + [Environment]::NewLine, $utf8)
Write-Output "Generated $outputPath from $((Get-ChildItem -LiteralPath $iconDirectory -Filter '*.svg').Count) Lucide v0.468.0 icons."
