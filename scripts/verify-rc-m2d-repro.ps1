param(
    [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = "Stop"
$repo = [IO.Path]::GetFullPath($RepositoryRoot)
$tempRoot = [IO.Path]::GetFullPath($env:TEMP).TrimEnd("\") + "\"
$runA = Join-Path $env:TEMP ("ct-rc-m2d-repro-a-" + [Guid]::NewGuid().ToString("N"))
$runB = Join-Path $env:TEMP ("ct-rc-m2d-repro-b-" + [Guid]::NewGuid().ToString("N"))

function Get-Aggregate {
    param([string]$Directory)
    $prefix = ([IO.Path]::GetFullPath($Directory)).TrimEnd("\") + "\"
    $lines = Get-ChildItem -LiteralPath $Directory -Recurse -File |
        ForEach-Object {
            $relative = $_.FullName.Substring($prefix.Length).Replace("\", "/")
            $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).
                Hash.ToLowerInvariant()
            "$hash  $relative"
        } | Sort-Object -CaseSensitive
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes(($lines -join "`n") + "`n")
        ([BitConverter]::ToString($sha.ComputeHash($bytes))).
            Replace("-", "").ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
    }
}

function Publish-Run {
    param([string]$Output)
    if (Test-Path -LiteralPath $Output) {
        throw "Refusing to overwrite $Output"
    }
    & powershell.exe -NoProfile -ExecutionPolicy Bypass `
        -File (Join-Path $repo "scripts\clean-rc-m2d-build.ps1") `
        -RepositoryRoot $repo | Out-Host
    & dotnet publish (Join-Path $repo "src\CustomTrigger\CustomTrigger.csproj") `
        -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=false -p:PublishTrimmed=false `
        -p:DebugType=None -p:DebugSymbols=false `
        -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
        -p:DeterministicSourcePaths=true -p:EnableSourceLink=false `
        -p:PublishRepositoryUrl=false `
        -p:IncludeSourceRevisionInInformationalVersion=false `
        -p:InformationalVersion=1.1.0 "-p:PathMap=$repo=/source" -o $Output | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "Publish failed with exit code $LASTEXITCODE"
    }
    [pscustomobject]@{
        Files = @(Get-ChildItem -LiteralPath $Output -Recurse -File).Count
        Aggregate = Get-Aggregate $Output
        Exe = (Get-FileHash -LiteralPath (Join-Path $Output "CustomTrigger.exe") `
            -Algorithm SHA256).Hash.ToLowerInvariant()
        Dll = (Get-FileHash -LiteralPath (Join-Path $Output "CustomTrigger.dll") `
            -Algorithm SHA256).Hash.ToLowerInvariant()
    }
}

try {
    $a = Publish-Run $runA
    $b = Publish-Run $runB
    $identical = $a.Files -eq $b.Files -and $a.Aggregate -eq $b.Aggregate -and
        $a.Exe -eq $b.Exe -and $a.Dll -eq $b.Dll
    $lines = @(
        "run_a_files=$($a.Files)",
        "run_b_files=$($b.Files)",
        "run_a_aggregate=$($a.Aggregate)",
        "run_b_aggregate=$($b.Aggregate)",
        "run_a_exe_sha256=$($a.Exe)",
        "run_b_exe_sha256=$($b.Exe)",
        "run_a_dll_sha256=$($a.Dll)",
        "run_b_dll_sha256=$($b.Dll)",
        "byte_identical=$($identical.ToString().ToLowerInvariant())"
    )
    $lines | ForEach-Object { Write-Output $_ }
    if (-not $identical) {
        throw "Independent rc-m2d publishes are not byte-identical."
    }
    [IO.File]::WriteAllLines((Join-Path $repo "evidence\rc-m2d-reproducibility.txt"),
        $lines, [Text.UTF8Encoding]::new($false))
}
finally {
    foreach ($target in @($runA, $runB)) {
        $resolved = [IO.Path]::GetFullPath($target)
        $leaf = [IO.Path]::GetFileName($resolved)
        if ($resolved.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -and
            $leaf.StartsWith("ct-rc-m2d-repro-", [StringComparison]::OrdinalIgnoreCase) -and
            [IO.Directory]::Exists($resolved)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
