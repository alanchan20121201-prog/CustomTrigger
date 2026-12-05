# Build and self-contained deployment — v1.1.0 M1

Run these commands from the checked-out `v1.1-dev` worktree. The M1 output is a self-contained onedir package; do not distribute a lone EXE.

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

From the `v1.1-dev` worktree:

```powershell
dotnet restore CustomTrigger.slnx
dotnet build CustomTrigger.slnx -c Release
dotnet run --project tests/CustomTrigger.Tests/CustomTrigger.Tests.csproj -c Release
```

The test project is a dependency-free console harness. It returns exit code `0` only when every automated test passes.

## M1 WPF smoke test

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

## Self-contained M1 onedir publish

This targets self-contained Windows x64, one directory, no single-file packaging, and no trimming.

```powershell
dotnet publish src/CustomTrigger/CustomTrigger.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=false `
  -p:PublishTrimmed=false `
  -p:DebugType=None `
  -p:DebugSymbols=false `
  -o dist/CustomTrigger-m1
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
CustomTrigger.exe --old-rule-smoke-test --config <temporary-data-directory-with-v2-rules>
```

`--smoke-test` is a verification switch. It exits automatically after the main WPF window is visible.
The smoke switches and `--expand-blocks` are Debug/Test-only. Release ignores
them along with every `--test-*` option.
