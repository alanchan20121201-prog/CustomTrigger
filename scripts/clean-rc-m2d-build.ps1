param(
    [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = "Stop"
$repo = [IO.Path]::GetFullPath($RepositoryRoot).TrimEnd("\")
$targets = @(
    (Join-Path $repo "src\CustomTrigger\bin"),
    (Join-Path $repo "src\CustomTrigger\obj"),
    (Join-Path $repo "tests\CustomTrigger.Tests\bin"),
    (Join-Path $repo "tests\CustomTrigger.Tests\obj")
)
foreach ($target in $targets) {
    $resolved = [IO.Path]::GetFullPath($target)
    if (-not $resolved.StartsWith($repo + "\", [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clean outside the repository: $resolved"
    }
    if ([IO.Directory]::Exists($resolved)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
"Cleaned rc-m2d source and test bin/obj directories under $repo"
