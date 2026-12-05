# Drag verification status: blocked by owner stop

On 2026-12-06, the owner directed an immediate stop to all foreground UI
automation after the second attempted evidence run. No further CustomTrigger
window launch, focus change, or mouse/keyboard injection was performed.

## Process and cleanup audit

- `CustomTrigger.exe` processes found after the stop: 0
- Owned `verify-drag-*` temp config directories found: 0
- Test processes closed during this stop audit: 0

## Candidate

- Path: `dist/CustomTrigger-m1-rc2`
- `CustomTrigger.exe` SHA-256:
  `E6EECCFB00ED682333352310A714B4C5B9DB60082282F4A6D4A6C5FB0983BF1B`
- `CustomTrigger.dll` SHA-256:
  `2DB97744345C7383A36F8414D4021736737C35A0E3B85956FFACEB50A116A4B8`

## Non-UI verification

- `dotnet build CustomTrigger.slnx -c Release`: 0 warnings, 0 errors
- Full test program: 64 passed, 0 failed, 0 skipped
- PowerShell parser: PASS

## Foreground runs before the stop

- Preliminary pass:
  `drag-verification-v1.1-rc2-preliminary-pass.txt`
  - Timestamp: `2026-12-06T00:34:02.4224078+08:00`
  - Result: all V-001, V-002, V-003, V-004-delete, V-004-escape, and V-010 checks passed.
- Subsequent interference run:
  `drag-verification-v1.1-rc2-interference-failure.txt`
  - Timestamp: `2026-12-06T00:34:53.7358404+08:00`
  - Result: V-001, V-002, V-003, and V-004-escape passed; V-004-delete and V-010 failed after the OS cursor was displaced away from the asserted target during the run.

The verifier was hardened afterward to reassert the exact target before
inspection and release. That revised script has passed static parsing but has
not been run with foreground input since the owner stop.

## Remaining requirement

Run this command three consecutive times after explicit owner or Tech Lead
authorization, and replace this blocked record with the final three complete
stdout transcripts plus the requested run summary:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\verify-drag.ps1
```
