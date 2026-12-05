param(
    [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = "Stop"
$root = [IO.Path]::GetFullPath($RepositoryRoot)
if (-not (Test-Path -LiteralPath (Join-Path $root "CustomTrigger.slnx"))) {
    throw "Repository root does not contain CustomTrigger.slnx: $root"
}

$targets = @(
    (Join-Path $root "src\CustomTrigger\bin"),
    (Join-Path $root "src\CustomTrigger\obj"),
    (Join-Path $root "tests\CustomTrigger.Tests\bin"),
    (Join-Path $root "tests\CustomTrigger.Tests\obj")
)
foreach ($target in $targets) {
    $resolved = [IO.Path]::GetFullPath($target)
    if (-not $resolved.StartsWith($root + "\", [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to remove a path outside the repository: $resolved"
    }
    if (Test-Path -LiteralPath $resolved) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
Write-Output "Removed rc-m2b src/test bin and obj directories from $root"
