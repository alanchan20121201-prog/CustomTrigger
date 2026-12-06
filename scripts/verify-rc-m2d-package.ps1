param(
    [string]$PackageRoot = "",
    [string]$BuildCommit = ""
)

$ErrorActionPreference = "Stop"
$repo = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
if ([string]::IsNullOrWhiteSpace($PackageRoot)) {
    $PackageRoot = Join-Path $repo "dist\CustomTrigger-v1.1.0-rc-m2d"
}
$PackageRoot = [IO.Path]::GetFullPath($PackageRoot)
if ((Split-Path -Leaf $PackageRoot) -ne "CustomTrigger-v1.1.0-rc-m2d") {
    throw "Refusing to verify a non-rc-m2d directory: $PackageRoot"
}
if (-not (Test-Path -LiteralPath $PackageRoot)) {
    throw "rc-m2d package directory does not exist: $PackageRoot"
}

$captures = @("01-main", "02-empty", "03-editor-collapsed", "04-editor-expanded",
    "05-plus-panel", "06-history", "07-dialog", "08-toast")
$captureRows = [System.Collections.Generic.List[object]]::new()
foreach ($capture in $captures) {
    $png = Join-Path $PackageRoot ("captures\" + $capture + ".png")
    $metadata = Join-Path $PackageRoot ("captures\" + $capture + ".txt")
    foreach ($path in @($png, $metadata)) {
        if (-not (Test-Path -LiteralPath $path)) {
            throw "Missing rc-m2d capture artifact: $path"
        }
    }
    $metadataText = [IO.File]::ReadAllText($metadata)
    if ($metadataText.IndexOf("mode=offscreen-render-target-bitmap",
            [StringComparison]::Ordinal) -lt 0) {
        throw "Capture is not offscreen: $metadata"
    }
    if (-not [string]::IsNullOrWhiteSpace($BuildCommit) -and
        $metadataText.IndexOf("buildCommit=$BuildCommit",
            [StringComparison]::Ordinal) -lt 0) {
        throw "Capture metadata does not embed build commit $BuildCommit."
    }
    $captureRows.Add([ordered]@{
        name = $capture
        png = "captures/$capture.png"
        pngBytes = (Get-Item -LiteralPath $png).Length
        pngSha256 = (Get-FileHash -LiteralPath $png -Algorithm SHA256).
            Hash.ToLowerInvariant()
        metadata = "captures/$capture.txt"
        mode = "offscreen-render-target-bitmap"
        size = ((Select-String -LiteralPath $metadata -Pattern '^renderSize=').
            Line -replace '^renderSize=', '')
    })
}
$capturePngs = @(Get-ChildItem -LiteralPath (Join-Path $PackageRoot "captures") `
    -Filter "*.png" -File)
if ($capturePngs.Count -ne 8) {
    throw "Expected exactly eight rc-m2d captures, found $($capturePngs.Count)."
}
$captureOk = Join-Path $PackageRoot "captures\capture-ok.txt"
$captureText = [IO.File]::ReadAllText($captureOk)
if ($captureText.IndexOf("mode=offscreen-render-target-bitmap",
        [StringComparison]::Ordinal) -lt 0) {
    throw "rc-m2d overall capture mode is not offscreen."
}

$metadataDocument = [ordered]@{
    package = "CustomTrigger-v1.1.0-rc-m2d"
    version = "1.1.0"
    schemaVersion = 3
    buildCommit = $BuildCommit
    captureCount = $captures.Count
    captureMode = "offscreen-render-target-bitmap"
    generatedAtUtc = (Get-Item -LiteralPath $captureOk).LastWriteTimeUtc.ToString("O")
    captures = $captureRows
}
[IO.File]::WriteAllText((Join-Path $PackageRoot "capture-metadata.json"),
    ($metadataDocument | ConvertTo-Json -Depth 5) + [Environment]::NewLine,
    [Text.UTF8Encoding]::new($false))

$forbiddenExtensions = @(".pdb", ".ttf", ".otf", ".ttc", ".woff", ".woff2")
$forbidden = Get-ChildItem -LiteralPath $PackageRoot -Recurse -File | Where-Object {
    $forbiddenExtensions -contains $_.Extension.ToLowerInvariant() -or
    $_.FullName -match '[\\/]data[\\/]'
}
if ($forbidden) {
    throw "Forbidden package content: $(($forbidden.FullName) -join ', ')"
}
foreach ($required in @("CustomTrigger.exe", "CustomTrigger.dll", "README.md",
        "CHANGELOG.md", "KNOWN_LIMITATIONS.md", "LICENSE", "capture-metadata.json")) {
    if (-not (Test-Path -LiteralPath (Join-Path $PackageRoot $required))) {
        throw "Missing package file: $required"
    }
}

function Get-Aggregate {
    param([string]$Directory)
    $prefix = ([IO.Path]::GetFullPath($Directory)).TrimEnd("\") + "\"
    $lines = Get-ChildItem -LiteralPath $Directory -Recurse -File |
        ForEach-Object {
            $relative = $_.FullName.Substring($prefix.Length).Replace("\", "/")
            $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).
                Hash.ToLowerInvariant()
            [pscustomobject]@{ Relative = $relative; Line = "$hash  $relative" }
        } | Sort-Object Relative -CaseSensitive | ForEach-Object Line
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

function Write-Hashes {
    param([string]$Destination, [string[]]$Excluded)
    $prefix = $PackageRoot.TrimEnd("\") + "\"
    $rows = Get-ChildItem -LiteralPath $PackageRoot -Recurse -File |
        Where-Object { $Excluded -notcontains $_.Name } |
        ForEach-Object {
            $relative = $_.FullName.Substring($prefix.Length).Replace("\", "/")
            $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).
                Hash.ToLowerInvariant()
            [pscustomobject]@{ Relative = $relative; Hash = $hash }
        } | Sort-Object Relative -CaseSensitive
    [IO.File]::WriteAllLines($Destination,
        ($rows | ForEach-Object { "$($_.Hash)  $($_.Relative)" }),
        [Text.UTF8Encoding]::new($false))
}

Write-Hashes (Join-Path $PackageRoot "PACKAGE-MANIFEST.sha256") @(
    "PACKAGE-MANIFEST.sha256", "SHA256SUMS.txt")
Write-Hashes (Join-Path $PackageRoot "SHA256SUMS.txt") @("SHA256SUMS.txt")

$files = @(Get-ChildItem -LiteralPath $PackageRoot -Recurse -File).Count
$aggregate = Get-Aggregate $PackageRoot
$exe = (Get-FileHash -LiteralPath (Join-Path $PackageRoot "CustomTrigger.exe") `
    -Algorithm SHA256).Hash.ToLowerInvariant()
$dll = (Get-FileHash -LiteralPath (Join-Path $PackageRoot "CustomTrigger.dll") `
    -Algorithm SHA256).Hash.ToLowerInvariant()
$versionProcess = Start-Process -FilePath (Join-Path $PackageRoot "CustomTrigger.exe") `
    -ArgumentList "--version" -Wait -PassThru -WindowStyle Hidden
if ($versionProcess.ExitCode -ne 0) {
    throw "Packaged CustomTrigger.exe --version failed with exit $($versionProcess.ExitCode)."
}

"package=$PackageRoot"
"file_count=$files"
"package_aggregate=$aggregate"
"exe_sha256=$exe"
"dll_sha256=$dll"
"capture_count=8"
"capture_metadata=$(Join-Path $PackageRoot 'capture-metadata.json')"
"PASS: rc-m2d onedir, eight offscreen captures, metadata, version, no-data/no-font/no-symbol, and checksums"
