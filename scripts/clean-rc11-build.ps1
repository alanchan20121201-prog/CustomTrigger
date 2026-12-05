param(
    [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = "Stop"
$root = [IO.Path]::GetFullPath($RepositoryRoot).TrimEnd("\")
$relativeTargets = @(
    "src\CustomTrigger\bin",
    "src\CustomTrigger\obj",
    "tests\CustomTrigger.Tests\bin",
    "tests\CustomTrigger.Tests\obj"
)

foreach ($relative in $relativeTargets) {
    $target = [IO.Path]::GetFullPath((Join-Path $root $relative))
    if (-not $target.StartsWith($root + "\",
            [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clean outside the repository: $target"
    }
    if (Test-Path -LiteralPath $target) {
        Remove-Item -LiteralPath $target -Recurse -Force
    }
}

Write-Output "Removed rc11 src/test bin and obj directories from $root"
