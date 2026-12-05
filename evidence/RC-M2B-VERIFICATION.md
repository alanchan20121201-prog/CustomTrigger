# CustomTrigger v1.1.0 rc-m2b verification

Baseline: `d6cca388318fa8506bb39feee90bca8ecacc34ad` on `v1.1-dev`.

Source/build candidate commit:
`fcd8b156839b990b1457e15a0c5a82ccac93be96`.

Reviewer report read in full from
`C:\Users\alanc\.orca\bots\codex\M2-RC1-REPORT.md`, 12,348 bytes,
SHA-256 `9FD0DD2484ACC6DF922799661497505A00CD4C77D81FC8EB4F76911927664CC3`.
The report was not found at its originally stated workspace path; the
coordinator supplied the same report outside the repository. The report and
Reviewer artifacts were not edited.

## Resolution table

| Finding | Verdict | Correction | Regression proof |
|---|---|---|---|
| D-M2-01 | PASS | `ExecutionContext` now shares an `ExecutionContextCounters` object across root, nested, repeated, for-each, and resumed contexts. `RunCheckpoint.ExecutedBlocks` preserves the count across continuation. The limit check stops before executing block 51 when the limit is 50. | `M2 run/block limits, cancellation, and expiry` PASS. A `repeat 100` rule stops at `ExecutedBlocks=50` with `block_limit` and 49 leaf-action records. A continuation initialized at 50 immediately stops without executing the queued block. The full limit test remains green. |
| D-M2-02 | PASS | Lock, power, and idle-by-threshold states now live in canonical persisted transition state. Every observation advances the trigger class independently of rule-mode matching, then matching rules are selected. Startup reads the actual session-lock state and idle/power state instead of assuming unlocked/active/AC. | `M2 paired trigger transitions` PASS. With startup state locked, unlock fires the unlock rule without a startup catch-up; lock fires the lock rule; duplicate lock is suppressed. Idle emits start/end/start and power emits battery/AC. Both halves persist the same canonical phase. No exception or expected-vs-actual waiver is used. |
| D-M2-03 | PASS | Every run publishes `RuleStarted` before queue/gate wait. The controller refreshes cards, history, and tray target state. Cards expose cancel-this-run with the exact active `RunId`; history renders cancellable active rows; tray has separate selected/current-run and cancel-all commands. | `M2 run-start cancellation routing` PASS using constructed WPF controls without a visible window. It invokes the card route, the history button route, the tray current-run route, and the tray cancel-all route against blocked headless actions; each result is `cancelled`. `M2 editor, UIA, and Debug-hook contracts` and the frozen M1/M1.5/RC4-RC13 tests remain green. |
| D-M2-04 | PASS | All test clocks, test configuration, expand-block setup, event hooks, smoke modes, and test-only argument parsing are inside `#if DEBUG`; Release receives null test paths and disabled test modes. The event poller remains absent from Release. | `M2 Release test-control isolation` PASS in the Release test assembly. It supplies a 2031 clock, a block-limit-1 config, event hooks, an unknown `--test-*` argument, expand-blocks, and every smoke mode. Release ignores all of them, leaves `BlockLimit=5000`, obtains the real system clock, and does not run a weekly 2031 fixture. `M2 paired trigger transitions` separately initializes canonical state from the actual lock/power probe. |

## Commands and results

All commands ran from the `v1.1-dev` worktree.

```powershell
dotnet restore CustomTrigger.slnx
dotnet build CustomTrigger.slnx -c Debug
dotnet build CustomTrigger.slnx -c Release
dotnet run --project tests/CustomTrigger.Tests/CustomTrigger.Tests.csproj -c Release --no-build -- --headless
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts\verify-rc-m2b-static.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts\verify-rc-m2b-package.ps1 -BuildCommit fcd8b156839b990b1457e15a0c5a82ccac93be96
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts\verify-rc-m2b-repro.ps1
```

- Debug build: PASS, 0 warnings, 0 errors.
- Release build: PASS, 0 warnings, 0 errors.
- Full Release headless suite: **103 passed, 0 failed, 1 deferred foreground**.
- Deferred foreground test: the existing M1 empty-state WPF smoke, intentionally skipped because this task prohibits opening a visible application window.
- Static verification: PASS for schema 3, paired transitions, shared loop counters, cancellation routes, complete Release test isolation, unchanged freeze-owned documents, and no-network/no-admin contracts.
- Package verification: PASS twice with the same aggregate hash.
- Independent clean publishes: **479 files each, byte-identical**, aggregate
  `21f5217b1829ddf947f86b004f200b34ca574df653e4e0d508f3a5dd71a71ee4`.
- `schemaVersion`: remains **3**.
- `TEST_PLAN.md`, `MAPPING.md`, `DESIGN.md`, and `VISUAL-DESIGN.md`: unchanged.

Detailed command output is retained in:

- `evidence/rc-m2b-debug-build.txt`
- `evidence/rc-m2b-release-build.txt`
- `evidence/rc-m2b-headless-suite.txt`
- `evidence/rc-m2b-static-verification.txt`
- `evidence/rc-m2b-package-verification.txt`
- `evidence/rc-m2b-package-verification-rerun.txt`
- `evidence/rc-m2b-reproducibility.txt`
- `evidence/rc-m2b-reproducibility-run.txt`

## Package and captures

Package: `dist/CustomTrigger-v1.1.0-rc-m2b`

- Files: **501**
- `PACKAGE-MANIFEST.sha256`: 499 rows
- `SHA256SUMS.txt`: 500 rows
- Package aggregate:
  `9a47f92da22efa465fd3e80023bf1954a045f785ace7059c08c244b795fd5007`
- `CustomTrigger.exe`:
  `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346`
- `CustomTrigger.dll`:
  `aad85ba1060299a9da4e56ac188d2eecbaabf6a63656efd6d914e8436dcd937f`
- `PACKAGE-MANIFEST.sha256`:
  `fcd88e9ff0a52088c7a865ae3739f4f501989874870fe888ff2e95b67e17f250`
- `SHA256SUMS.txt`:
  `927eed7cc9c43978d36ae75932eac9017179732a1631b964fea2b5bacbd78c4d`
- `capture-metadata.json`:
  `b9b2158add384aa373e3140e5dcd9c2f044090982af245463d6c69670725be50`

Captures are in
`dist/CustomTrigger-v1.1.0-rc-m2b/captures/`. Each pair is an
offscreen `RenderTargetBitmap` PNG plus metadata:

| Capture | Size | PNG bytes |
|---|---:|---:|
| `01-main` | 1180x760 | 81,308 |
| `02-empty` | 1180x760 | 43,846 |
| `03-editor-collapsed` | 1180x760 | 47,326 |
| `04-editor-expanded` | 1180x760 | 44,602 |
| `05-plus-panel` | 1180x760 | 82,562 |
| `06-history` | 1024x720 | 60,936 |
| `07-dialog` | 640x400 | 15,992 |
| `08-toast` | 1180x760 | 56,723 |

The harness also retains its pre-existing `09-selected-frame` regression
capture; it is not one of the eight delivery captures.

## Deferred and remaining checks

- No visible window was opened or driven. Foreground-only UIA and visual smoke
  remain deferred as required.
- Physical lock/unlock, actual AC cable removal, Bluetooth endpoint switching,
  reboot, and boot-logon checks were not performed. Their deterministic state
  transitions and no-exception V-051/V-052 sequences pass; the production lock
  probe uses `WTSQuerySessionInformation` with an input-desktop fallback.
- No release tag, GitHub release, or publish action was performed.
