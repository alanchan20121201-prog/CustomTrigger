# CustomTrigger v1.1.0 M2 verification evidence

Build-pack authority: `M2-BUILD-PACK.md` at `d8e7c33`.

Baseline: `62429c1`. Candidate package:
`dist/CustomTrigger-v1.1.0-rc-m2`.

## Schema and persistence

- `rules.json.schemaVersion` remains **3**.
- New trigger types: `processStart`, `processStop`, `boot`, `idle`,
  `sessionLock`, `audioDevice`, `powerSource`, `folderChange`.
- Time trigger modes: `daily`, `weekly`, `once`.
- Only new rule-level field: nullable `expiredAt`.
- Runtime state is separate at `data/state/triggers.json`.
- Run checkpoints are separate at `data/runs/<runId>.json`.
- Both state stores use temporary-file plus rename writes. Corrupt checkpoints
  are quarantined and do not prevent startup.
- `ruleHash` excludes `lastRunAt`, `lastResult`, and `expiredAt`.

## Commands and results

These commands were run from the `v1.1-dev` worktree:

```powershell
dotnet restore CustomTrigger.slnx
dotnet build CustomTrigger.slnx -c Release
dotnet run --project tests/CustomTrigger.Tests/CustomTrigger.Tests.csproj -c Release -- --headless
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts\verify-rc-m2-static.ps1
```

Release build result: **pass, 0 warnings, 0 errors**. Headless suite result:
**100 passed, 0 failed, 1 deferred foreground**. The deferred test is the
existing M1 empty-state WPF smoke, skipped deliberately by `--headless` because
this task prohibits opening a visible application window.

The Release assembly is tested to contain no Debug-only event-injection poller.
The local hooks are under `#if DEBUG`; Release ignores `--test-hooks`,
`--test-clock-file`, and `--test-config`.

Frozen-source check: `TEST_PLAN.md` and `MAPPING.md` have no diff.

## V-034 to V-055

| ID | Result | Evidence |
|---|---|---|
| V-034 | PASS | Checkpointed wait persists `dueAtUtc`; resumed continuation executes the following block and records completion time. Covered by `M2 checkpoint recovery matrix`. |
| V-035 | PASS | Trigger execution does not depend on main-window visibility; main-window close still hides to tray. Existing WPF structure plus headless checkpoint execution. |
| V-036 | PASS | Waiting checkpoint with future/past due time reloads from disk; future waits continue, due waits resume once. `M2 checkpoint recovery matrix`. |
| V-037 | PASS | Persisted waiting checkpoints survive process/boot restart; past due sets `late` and resumes once. `M2 checkpoint recovery matrix`. |
| V-038 | PASS | `inAction` checkpoint rereads as `interrupted`; the side-effect block is not replayed. Same matrix test. |
| V-039 | PASS | `prompting` checkpoint rereads as `interrupted`; dialog/menu is not reopened. Same matrix test. |
| V-040 | PASS | Active run cancellation stops the action token and records `cancelled`; card and tray expose cancellation. `M2 run/block limits, cancellation, and expiry`. |
| V-041 | PASS | Wall-clock run-limit comparison stops with `run_limit`. Same test using a synthetic clock. |
| V-042 | PASS | Executed-block counter stops with `block_limit`; editor also retains the 100-block structural cap and loop/item caps. Same test. |
| V-043 | PASS | Three different rules start concurrently and independently log completion. `M2 three-run concurrency and FIFO mutex`. |
| V-044 | PASS | Lock/power/mute/dialog/menu use one global FIFO lock. Two simultaneous lock rules observed maximum concurrency 1. |
| V-045 | PASS | Per-rule single-flight returns `skipped(busy)` without creating a second run; existing single-flight test plus the concurrency test. |
| V-046 | PASS | Weekly mode requires exactly one day and uses a persistent `time:<local minute>` key. Live fake-time/state-machine test observed one run. |
| V-047 | PASS | One-time execution path sets `enabled=false` and `expiredAt=now`; card renders `已過期`; `expiredAt` round-trips. |
| V-048 | PASS | `processStart` matcher and watcher use case-insensitive executable names with pid/start-time identity and a startup baseline. Synthetic transition reached the same router path. |
| V-049 | PASS | `processStop` uses present-to-absent matching and the same identity baseline; synthetic transition reached the same router path. |
| V-050 | PASS | Boot ID from `UtcNow-GetTickCount64` is persisted; duplicate boot event was suppressed in the trigger-state test. |
| V-051 | PASS | Idle start/end state is persisted and initialized without catch-up; transitions trigger once per idle segment. Trigger-state machine test. |
| V-052 | PASS | Only `SessionLock`/`SessionUnlock` map to locked/unlocked; disconnect reasons are ignored and transitions deduplicate. Shown in trigger-state test plus source interop. |
| V-053 | PASS (simulated) | `IMMNotificationClient` tracks default endpoint changes and keeps the COM client rooted; unsupported drivers produce visible `skipped(device_unsupported)`. Physical Bluetooth playback switch was not exercised on this worker. |
| V-054 | PASS (simulated) | Power status is initialized, polled every 5 seconds, and only state transitions trigger. Desktop/no-battery is a no-trigger condition. Physical cable removal was not exercised. |
| V-055 | PASS | Real `FileSystemWatcher` test created and changed multiple files in one window and observed exactly one run inside the 5-second debounce. |

Physical environment checks that cannot be executed in this dispatched,
no-visible-window environment remain Reviewer hardware checks: actual reboot,
lock screen, Bluetooth endpoint change, and cable removal. The code paths,
state transitions, and deterministic simulations pass.

## Screenshots and package

The package keeps the frozen v1.6 visual tokens and writes the eight standard
offscreen captures with `--capture`: `01-main`, `02-empty`,
`03-editor-collapsed`, `04-editor-expanded`, `05-plus-panel`, `06-history`,
`07-dialog`, and `08-toast`.

Package hash/count and independent reproducibility results are appended after
the final rc-m2 publish.

## rc-m2 package result

- Candidate source/build commit: `1281f59d2dfed2e1397824722d45d1204a6ca155`
- Package: `dist/CustomTrigger-v1.1.0-rc-m2`
- Package files: **500**
- Package aggregate:
  `84a29c5a73187202990fb80319fd1dd8eb436d88bd7f0900b4e01d43d7496f4d`
- `CustomTrigger.exe` SHA-256:
  `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346`
- `CustomTrigger.dll` SHA-256:
  `235712906df9a5f0c69285d30edfe9f900f7eb59c7ca58fe8376fddd3c77413a`
- `PACKAGE-MANIFEST.sha256` SHA-256:
  `8b5b6c95a663f99e34ea8b392c53c8e8822699421b01abd189d42393d95a4595`
- `SHA256SUMS.txt` SHA-256:
  `0695d09454de6b6d4816593d4c0f104cd032c0e3dfe91e6fe4e6cc7a82e6cb88`

`scripts/verify-rc-m2-package.ps1 -BuildCommit 1281f59...` passed:
onedir contents, the eight required PNG/TXT captures, offscreen capture mode,
version metadata, no `data/`, no fonts, no PDB/debug symbols, and both checksum
files. `CustomTrigger.exe --version` exited 0.

Independent clean publishes into temporary sibling directories were
byte-identical: 479 files each, aggregate
`a28f0fdb2a914c33544dbe33bf69aa98ff6a40ba0a7bec272c1c7adfd7580883`.
The exact run log is retained in
`evidence/rc-m2-reproducibility.txt`.

Required capture paths:

```text
captures/01-main.png
captures/02-empty.png
captures/03-editor-collapsed.png
captures/04-editor-expanded.png
captures/05-plus-panel.png
captures/06-history.png
captures/07-dialog.png
captures/08-toast.png
```

The existing capture harness also retains its frozen
`09-selected-frame.png` regression capture; it is not one of the eight M2
delivery captures.
