# Build and self-contained deployment draft

This file is an engineering handoff, not a release approval. The final `dotnet publish`, EXE, ZIP, Defender scan, and clean-machine execution are intentionally not performed in this task.

## Dependencies

- Windows 10 21H2+ or Windows 11, x64.
- .NET SDK `10.0.401` (or a compatible .NET 10.0.4xx SDK).
- Windows Desktop targeting pack, included with the .NET SDK installation used here.
- No NuGet package dependency and no network service dependency.

Confirm the SDK:

```powershell
dotnet --info
dotnet --list-sdks
```

## Build and automated tests

From `C:\Users\alanc\Desktop\CustomTrigger`:

```powershell
dotnet restore CustomTrigger.slnx
dotnet build CustomTrigger.slnx -c Release
dotnet run --project tests/CustomTrigger.Tests/CustomTrigger.Tests.csproj -c Release
```

The test project is a dependency-free console harness. It returns exit code `0` only when every automated test passes.

## WPF safe smoke test

This launches the real WPF application, waits for the main window, writes a marker, and exits. Use a temporary/configured data directory and empty rules; do not use it with rules that perform side effects.

```powershell
$smokeRoot = Join-Path (Resolve-Path '.').Path 'artifacts\smoke'
New-Item -ItemType Directory -Force -Path $smokeRoot | Out-Null
$exe = (Resolve-Path 'src/CustomTrigger/bin/Release/net10.0-windows/win-x64/CustomTrigger.exe').Path
$p = Start-Process -FilePath $exe -ArgumentList @('--smoke-test','--config',$smokeRoot) -PassThru
if (-not $p.WaitForExit(15000)) { Stop-Process -Id $p.Id -Force; throw 'Smoke timeout' }
Get-Content (Join-Path $smokeRoot 'smoke-ok.txt')
```

Do not write lock-screen, mute, notification, or program-launch test rules into the smoke data directory.

## Self-contained onedir publish draft

The following command is ready for Releaser but was **not executed** for this delivery. It targets self-contained Windows x64, one directory, no single-file packaging, and no trimming.

```powershell
dotnet publish src/CustomTrigger/CustomTrigger.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=false `
  -p:PublishTrimmed=false `
  -p:DebugType=None `
  -p:DebugSymbols=false `
  -o dist/CustomTrigger
```

Expected output is an onedir folder containing `CustomTrigger.exe`, runtime/dependency files, `README.md`, `CHANGELOG.md`, and `KNOWN_LIMITATIONS.md`. The app creates `data/` beside the executable on first launch.

Package rules:

- Move/copy the whole onedir folder; one EXE alone is not a portable build.
- Do not enable trimming for WPF.
- Do not enable single-file extraction in v1.
- Exclude real user `data/` content from the release artifact.
- Releaser must run the clean-machine and Defender checks before any release claim.

## Data overrides used by tests

```text
CustomTrigger.exe --config <data-directory>
CustomTrigger.exe --config <rules-file.json> --log <log-file.jsonl>
CustomTrigger.exe --version
CustomTrigger.exe --smoke-test --config <temporary-data-directory>
```

`--smoke-test` is a verification switch. It exits automatically after the main WPF window is visible.
