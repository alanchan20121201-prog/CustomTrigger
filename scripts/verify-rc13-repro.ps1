param(
    [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = "Stop"
$repo = [IO.Path]::GetFullPath($RepositoryRoot)
$commit = (git -C $repo rev-parse HEAD).Trim()
$sdk = (dotnet --version).Trim()
$tempRoot = [IO.Path]::GetFullPath($env:TEMP).TrimEnd("\") + "\"
$runA = Join-Path $env:TEMP ("ct-rc13-repro-a-" + [Guid]::NewGuid().ToString("N"))
$runB = Join-Path $env:TEMP ("ct-rc13-repro-b-" + [Guid]::NewGuid().ToString("N"))
$log = [System.Collections.Generic.List[string]]::new()

function Add-Log {
    param([string]$Message)
    $log.Add($Message)
    [Console]::Out.WriteLine($Message)
}

function Get-PackageAggregate {
    param([string]$Directory)
    $prefix = ([IO.Path]::GetFullPath($Directory)).TrimEnd("\") + "\"
    $lines = Get-ChildItem -LiteralPath $Directory -Recurse -File |
        ForEach-Object {
            $relative = $_.FullName.Substring($prefix.Length).Replace("\", "/")
            $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).
                Hash.ToLowerInvariant()
            [pscustomobject]@{ Relative = $relative; Line = "$hash  $relative" }
        } |
        Sort-Object Relative -CaseSensitive |
        ForEach-Object Line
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

function Publish-Clean {
    param(
        [string]$Label,
        [string]$Output
    )
    if (Test-Path -LiteralPath $Output) {
        throw "Refusing to overwrite $Output"
    }
    powershell.exe -NoProfile -ExecutionPolicy Bypass `
        -File (Join-Path $repo "scripts\clean-rc13-build.ps1") `
        -RepositoryRoot $repo | ForEach-Object { Add-Log $_ }
    $publishOutput = & dotnet publish `
        (Join-Path $repo "src\CustomTrigger\CustomTrigger.csproj") `
        -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=false -p:PublishTrimmed=false `
        -p:DebugType=None -p:DebugSymbols=false `
        -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
        -p:DeterministicSourcePaths=true -p:EnableSourceLink=false `
        -p:PublishRepositoryUrl=false `
        -p:IncludeSourceRevisionInInformationalVersion=false `
        -p:InformationalVersion=1.1.0 `
        "-p:PathMap=$repo=/source" `
        -o $Output 2>&1
    $publishOutput | ForEach-Object { Add-Log ([string]$_) }
    if ($LASTEXITCODE -ne 0) {
        throw "Independent publish $Label failed with exit code $LASTEXITCODE."
    }
    [pscustomobject]@{
        Label = $Label
        Directory = $Output
        Files = @(Get-ChildItem -LiteralPath $Output -Recurse -File).Count
        Aggregate = Get-PackageAggregate $Output
        Exe = (Get-FileHash -LiteralPath (Join-Path $Output "CustomTrigger.exe") `
            -Algorithm SHA256).Hash.ToLowerInvariant()
        Dll = (Get-FileHash -LiteralPath (Join-Path $Output "CustomTrigger.dll") `
            -Algorithm SHA256).Hash.ToLowerInvariant()
    }
}

try {
    Add-Log "CustomTrigger M1.5 rc13 reproducibility"
    Add-Log "candidate=$commit"
    Add-Log "sdk=$sdk"
    Add-Log "clean=scripts/clean-rc13-build.ps1"
    $results = @(
        Publish-Clean "a" $runA
        Publish-Clean "b" $runB
    )
    foreach ($result in $results) {
        Add-Log ("run_{0}_dir={1}" -f $result.Label, $result.Directory)
        Add-Log ("run_{0}_files={1}" -f $result.Label, $result.Files)
        Add-Log ("run_{0}_aggregate={1}" -f $result.Label, $result.Aggregate)
        Add-Log ("run_{0}_exe_sha256={1}" -f $result.Label, $result.Exe)
        Add-Log ("run_{0}_dll_sha256={1}" -f $result.Label, $result.Dll)
    }
    $identical = $results[0].Files -eq $results[1].Files -and
        $results[0].Aggregate -eq $results[1].Aggregate -and
        $results[0].Exe -eq $results[1].Exe -and
        $results[0].Dll -eq $results[1].Dll
    Add-Log "byte_identical=$($identical.ToString().ToLowerInvariant())"
    if (-not $identical) {
        throw "Independent rc13 publishes are not byte-identical."
    }
    [IO.File]::WriteAllLines(
        (Join-Path $repo "evidence\rc13-reproducibility.txt"),
        $log, [Text.UTF8Encoding]::new($false))
}
finally {
    foreach ($target in @($runA, $runB)) {
        $resolved = [IO.Path]::GetFullPath($target)
        $leaf = [IO.Path]::GetFileName($resolved)
        $safe = $resolved.StartsWith($tempRoot,
            [StringComparison]::OrdinalIgnoreCase) -and
            $leaf.StartsWith("ct-rc13-repro-",
                [StringComparison]::OrdinalIgnoreCase)
        if ($safe -and [IO.Directory]::Exists($resolved)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
