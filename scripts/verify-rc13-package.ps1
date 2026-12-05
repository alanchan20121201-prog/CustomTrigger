param(
    [string]$PackageRoot = "",
    [string]$BuildCommit = ""
)

$ErrorActionPreference = "Stop"
$repo = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
if ([string]::IsNullOrWhiteSpace($PackageRoot)) {
    $PackageRoot = Join-Path $repo "dist\CustomTrigger-m15-rc13"
}
$PackageRoot = [IO.Path]::GetFullPath($PackageRoot)
if ((Split-Path -Leaf $PackageRoot) -ne "CustomTrigger-m15-rc13") {
    throw "Refusing to verify a non-rc13 directory: $PackageRoot"
}
if (-not (Test-Path -LiteralPath $PackageRoot)) {
    throw "rc13 package directory does not exist: $PackageRoot"
}

$requiredCaptures = @(
    "01-main", "02-empty", "03-editor-collapsed", "04-editor-expanded",
    "05-plus-panel", "06-history", "07-dialog", "08-toast",
    "09-selected-frame"
)
foreach ($capture in $requiredCaptures) {
    foreach ($extension in @(".png", ".txt")) {
        $path = Join-Path $PackageRoot ("captures\" + $capture + $extension)
        if (-not (Test-Path -LiteralPath $path)) {
            throw "Missing rc13 capture: $path"
        }
    }
}
$captureOk = Join-Path $PackageRoot "captures\capture-ok.txt"
if (-not (Test-Path -LiteralPath $captureOk)) {
    throw "Missing captures/capture-ok.txt."
}
$captureMetadata = [IO.File]::ReadAllText($captureOk)
if ($captureMetadata.IndexOf("mode=offscreen-render-target-bitmap",
        [StringComparison]::Ordinal) -lt 0) {
    throw "rc13 capture mode is not offscreen."
}
if (-not [string]::IsNullOrWhiteSpace($BuildCommit) -and
    $captureMetadata.IndexOf("buildCommit=$BuildCommit",
        [StringComparison]::Ordinal) -lt 0) {
    throw "rc13 captures do not embed candidate commit $BuildCommit."
}

$forbiddenExtensions = @(".pdb", ".ttf", ".otf", ".ttc", ".woff", ".woff2")
$forbidden = Get-ChildItem -LiteralPath $PackageRoot -Recurse -File |
    Where-Object {
        $forbiddenExtensions -contains $_.Extension.ToLowerInvariant() -or
        $_.FullName -match '[\\/]data[\\/]'
    }
if ($forbidden) {
    throw "Forbidden package content: $(($forbidden.FullName) -join ', ')"
}

function Write-SortedHashes {
    param(
        [string]$Destination,
        [string[]]$ExcludedNames
    )
    $prefix = $PackageRoot.TrimEnd("\") + "\"
    $rows = Get-ChildItem -LiteralPath $PackageRoot -Recurse -File |
        Where-Object { $ExcludedNames -notcontains $_.Name } |
        ForEach-Object {
            $relative = $_.FullName.Substring($prefix.Length).Replace("\", "/")
            $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $_.FullName).Hash
            [pscustomobject]@{ Relative = $relative; Hash = $hash }
        } |
        Sort-Object Relative -CaseSensitive
    $lines = $rows | ForEach-Object {
        "$($_.Hash.ToLowerInvariant())  $($_.Relative)"
    }
    [IO.File]::WriteAllLines($Destination, $lines, [Text.UTF8Encoding]::new($false))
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

$manifestPath = Join-Path $PackageRoot "PACKAGE-MANIFEST.sha256"
$sumsPath = Join-Path $PackageRoot "SHA256SUMS.txt"
Write-SortedHashes $manifestPath @("PACKAGE-MANIFEST.sha256", "SHA256SUMS.txt")
Write-SortedHashes $sumsPath @("SHA256SUMS.txt")

foreach ($checksumFile in @($manifestPath, $sumsPath)) {
    foreach ($line in [IO.File]::ReadAllLines($checksumFile)) {
        if ($line -notmatch '^([0-9a-f]{64})  (.+)$') {
            throw "Malformed checksum line in $checksumFile"
        }
        $expected = $Matches[1]
        $relative = $Matches[2]
        $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath (
            Join-Path $PackageRoot $relative)).Hash.ToLowerInvariant()
        if ($actual -ne $expected) {
            throw "Checksum mismatch: $relative"
        }
    }
}

$dll = Join-Path $PackageRoot "CustomTrigger.dll"
$dllText = [Text.Encoding]::GetEncoding(28591).GetString(
    [IO.File]::ReadAllBytes($dll))
if ($dllText.IndexOf("v1.1-dev", [StringComparison]::Ordinal) -ge 0) {
    throw "CustomTrigger.dll embeds the checkout branch text."
}

$protected = [ordered]@{
    "CustomTrigger-m1" = "ff545346b4465506b1d8fcdc298616fc35e865617641359e210fc7b652d8ae09"
    "CustomTrigger-m1-fix" = "3124dabb8536b50c3bd23eb834d1dbc8d34c788a73681e61e43e22e65345306a"
    "CustomTrigger-m1-rc" = "706790e5818f39e66dc466248d5fc909d38a533a82a0611eabac40cba5179f65"
    "CustomTrigger-m1-rc2" = "ecc594bae24024da2d903b926b32e1b445777a8e535c464b6018f1f385bf13eb"
    "CustomTrigger-m15-rc" = "ace9fb56bd10d4b6b32be21d80cf59c2b3fc829b029183572ba25e5384378859"
    "CustomTrigger-m15-rc2" = "ee087b26da98272ecf54b39d4ca3802c30b3bd7a09fe3a9688d711b6d468980e"
    "CustomTrigger-m15-rc3" = "3f5adcbc8308abd84a4c5fe68d3c8c35214cd6f470188551458d6a9095f0b5b2"
    "CustomTrigger-m15-rc4" = "a102eefdea10ba787c8d846db00f2e0ec09a5fd8eedab4bd2344b003a865e113"
    "CustomTrigger-m15-rc5" = "483bf05ffef34313d3547af5a5a55786f8d0485de4206e4674005843935f2eda"
    "CustomTrigger-m15-rc6" = "b62626dcf7dc8784d4b7fbd189c7325e30504c403606cb7e62ad9da94a8d0f24"
    "CustomTrigger-m15-rc7" = "b006abe85728a1ba16aa1701f32593766ffd8f6cb5077d418d639af50bbb8439"
    "CustomTrigger-m15-rc8" = "5daa2a244037e7e63ca0fc78cd68fbb0fc32d328318b4add126173642859cf9e"
    "CustomTrigger-m15-rc9" = "32fb5e9b5ed2f02a0fba731fb7411d7f00cdf8fbc5c86f10e49f15c95556e74f"
    "CustomTrigger-m15-rc10" = "aed1853bd1970131d9504fbe7354a6143721b540e83bba9db06ef9af5b26986a"
    "CustomTrigger-m15-rc11" = "336944cae48ec5c18ca8905dc583b8ad9052aca19dd908fd174c3e5c2dd8caa9"
    "CustomTrigger-m15-rc12" = "3e5e2182756dc014b63eb65975d8cbdef7e1585f9c5cddd80093cb2d921bac22"
    "release-v1.1.0-M1" = "a9fc947457090db41d6f2ce9ec0107fe3ba3953dca6d49baa32f07a0286a5ad4"
}
foreach ($entry in $protected.GetEnumerator()) {
    $directory = Join-Path $repo ("dist\" + $entry.Key)
    if (-not (Test-Path -LiteralPath $directory)) {
        throw "Protected package is missing: $($entry.Key)"
    }
    $actual = Get-PackageAggregate $directory
    if ($actual -ne $entry.Value) {
        throw "Protected package changed: $($entry.Key); expected=$($entry.Value), actual=$actual"
    }
}

foreach ($name in @(
    "CustomTrigger.exe", "CustomTrigger.dll", "PACKAGE-MANIFEST.sha256",
    "SHA256SUMS.txt"
)) {
    $path = Join-Path $PackageRoot $name
    "$name $((Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash.ToLowerInvariant())"
}
$fileCount = @(Get-ChildItem -LiteralPath $PackageRoot -Recurse -File).Count
$aggregate = Get-PackageAggregate $PackageRoot
"file_count=$fileCount"
"package_aggregate=$aggregate"
Write-Output "PASS: rc13 files, nine PNG/TXT captures, protected packages, branch metadata, and checksums"
