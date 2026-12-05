# G2 Engineering Verification Record

Date: 2026-12-05 (Asia/Shanghai)  
Scope: Engineering self-check only. Reviewer owns formal acceptance.

## Environment

- Windows build: `10.0.26300` x64
- .NET SDK: `10.0.401`
- Target: `net10.0-windows`, `win-x64`
- UI: WPF with WinForms `NotifyIcon`

## Commands and actual results

### Release build

```powershell
dotnet restore CustomTrigger.slnx
dotnet build CustomTrigger.slnx -c Release --no-restore
```

Result: **PASS**. Build completed with 0 warnings and 0 errors.

### Automated tests

```powershell
dotnet run --project tests/CustomTrigger.Tests/CustomTrigger.Tests.csproj -c Release --no-build
```

Covered:

- v1.0 `actions` to v1.2 `steps` migration and pre-migration backup
- corrupt rules rename, last-good restoration, and rebuilt file
- settings migration and safe defaults
- UTF-8 without BOM, `.tmp` consumption, and v2 schema writes
- SSID/path/argument masking
- safe `ProcessStartInfo` argument-array boundary and shell-host rejection
- 1–5 step validation, lock-last ordering, Wi-Fi SSID requirement, hotkey format, and command/shell rejection
- stop, continue, first-step failed, partial counts, and no rollback
- timeout path using a shortened injected limit plus assertion that the production contract is 15 seconds
- per-rule single-flight `skipped(busy)`
- global action serialization
- time missed/no-catch-up and once-per-day persistence detection
- timestamp-disabled log field omission
- 5 MB JSONL rotation to `trigger.1.log` with continued current-file JSON validity
- router debounce/cooldown and busy behavior
- three templates and required parameters
- static source scan for network client paths

Result: **PASS, 20/20 automated checks** after the final test run recorded below.

### WPF startup smoke

```powershell
$exe = (Resolve-Path 'src/CustomTrigger/bin/Release/net10.0-windows/win-x64/CustomTrigger.exe').Path
$process = Start-Process -FilePath $exe -ArgumentList @('--smoke-test','--config',$smokeRoot) -PassThru
$process.WaitForExit(15000)
```

Result: **PASS**. The real WPF process opened the main window plus editor, settings, history, and About windows, wrote `smoke-ok.txt`, and exited with code `0`. No rule actions were configured, so no lock, mute, notification, or program launch occurred.

### Version metadata

Using `FileVersionInfo` against the Release build:

```text
FileVersion     : 1.0.0
ProductVersion  : 1.0.0
FileDescription : CustomTrigger
ProductName     : CustomTrigger
```

The in-app About window uses the same assembly version and displays `1.0.0`.

### G4 F3 supplement: second launch signals the resident instance

After adding the local named event and window-restore path:

- `dotnet build CustomTrigger.slnx -c Release --no-restore`: **PASS**, 0 warnings / 0 errors.
- CustomTrigger automated test executable: **PASS**, 20/20.
- Dual-instance signalling smoke against the resident test copy:
  - second process exited within 5 seconds: **PASS**
  - `Local\CustomTrigger.ShowMainWindow.1.0.0` received the signal: **PASS**
  - second instance created no new `data` directory: **PASS**
  - resident CustomTrigger process count remained 1: **PASS**

The final visual foreground assertion remains for Reviewer because the existing UserVoice test copy
was already running under the production mutex during engineering validation. Reviewer must retest
F3 with the newly packaged EXE after the existing test copy is closed.

## Not run

- Final `dotnet publish` (forbidden for this task)
- Final EXE or ZIP creation (forbidden for this task)
- Physical USB insertion and MTP device
- Wi-Fi location-permission on/off on a physical adapter
- Actual lock-screen operation (deliberately excluded)
- Actual mute/restore against hardware
- Sleep/wake and system-clock change
- Elevated/UAC-denied program launch
- Defender scan and unsigned-binary SmartScreen behavior
- Clean machine without .NET
- Formal Reviewer acceptance and non-developer UserVoice walkthrough

These are **NOT RUN**, not PASS. See `KNOWN_LIMITATIONS.md`.
