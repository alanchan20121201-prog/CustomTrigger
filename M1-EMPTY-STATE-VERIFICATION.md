# M1 Functional Empty State Verification

## Source and scope

- Branch: `v1.1-dev`
- P0 starting commit: `6887c262569da6d034cb2de31228faa7fe10c024`
- Functional source/test commit: `48edfc5`
- Designer documents: `DESIGN.md` v1.6 and `VISUAL-DESIGN.md` v1.2, matching the current local `master` Designer revision.
- Designer commits ported to this branch: `3eff3f4`, `d590506`, `475cdc5`, `3aaa3e0`, `ca2ab04`, `2f4f41e`, `e4857e4`.
- Scope implemented: M15-A01, M15-A21, M15-A25, and save/run/add gating. A1/A2 visual batches and the M1.5 single-page refactor were not implemented.

## Release build

Command:

```powershell
dotnet build CustomTrigger.slnx -c Release
```

Result: `0` warnings, `0` errors.

## Complete suite

Command:

```powershell
.\tests\CustomTrigger.Tests\bin\Release\net10.0-windows\win-x64\CustomTrigger.Tests.exe
```

Standalone result:

| Started | Ended | Exit | Result |
|---|---|---|---|
| 2026-12-05T23:49:15.1190816+08:00 | 2026-12-05T23:49:26.5981480+08:00 | 0 | 64 passed, 0 failed, 0 skipped |

Ten consecutive complete runs:

| Run | Started | Ended | Exit | Result |
|---|---|---|---|---|
| 1 | 2026-12-05T23:49:30.3571946+08:00 | 2026-12-05T23:49:40.9850091+08:00 | 0 | 64 passed, 0 failed, 0 skipped |
| 2 | 2026-12-05T23:49:41.0162052+08:00 | 2026-12-05T23:49:51.6903096+08:00 | 0 | 64 passed, 0 failed, 0 skipped |
| 3 | 2026-12-05T23:49:51.6993120+08:00 | 2026-12-05T23:50:02.3587272+08:00 | 0 | 64 passed, 0 failed, 0 skipped |
| 4 | 2026-12-05T23:50:02.3637765+08:00 | 2026-12-05T23:50:13.1247020+08:00 | 0 | 64 passed, 0 failed, 0 skipped |
| 5 | 2026-12-05T23:50:13.1267012+08:00 | 2026-12-05T23:50:23.7214413+08:00 | 0 | 64 passed, 0 failed, 0 skipped |
| 6 | 2026-12-05T23:50:23.7264263+08:00 | 2026-12-05T23:50:34.4720093+08:00 | 0 | 64 passed, 0 failed, 0 skipped |
| 7 | 2026-12-05T23:50:34.4789256+08:00 | 2026-12-05T23:50:45.1514006+08:00 | 0 | 64 passed, 0 failed, 0 skipped |
| 8 | 2026-12-05T23:50:45.1564091+08:00 | 2026-12-05T23:50:55.8298105+08:00 | 0 | 64 passed, 0 failed, 0 skipped |
| 9 | 2026-12-05T23:50:55.8346079+08:00 | 2026-12-05T23:51:06.5078423+08:00 | 0 | 64 passed, 0 failed, 0 skipped |
| 10 | 2026-12-05T23:51:06.5189432+08:00 | 2026-12-05T23:51:17.2060725+08:00 | 0 | 64 passed, 0 failed, 0 skipped |

## Acceptance evidence

| Item | Result | Evidence |
|---|---|---|
| M15-A01 | PASS | A fresh repository load creates `rules.json` with zero rules and no migration or recovery notice. The real WPF smoke starts with exactly one window, zero rules, no automatically opened editor, and the functional title/explanation/primary action visible. |
| M15-A25 | PASS | `TemplateFactory.NewBlankRule` produces no trigger and no blocks. The real editor shows the one-line hint, and save, test, add-row, and palette insertion are gated until trigger selection. The add row has no modal/tour path. |
| M15-A21 | PASS | Controller deletion writes zero rules, the real main window immediately returns to the functional empty state, and a fresh repository load remains empty. |
| Save/run gating regression | PASS | The WPF smoke records `false/false/false` for save/test/add before trigger selection and `true/true/true` after selecting USB. |
| Template entry preservation | PASS | `BuildTemplateCards` was not changed. The smoke observes the existing six controls (five templates plus the blank-start card) in the same template panel. |

## Candidate package

- Candidate directory: `dist/CustomTrigger-m1-rc`
- Candidate EXE: `dist/CustomTrigger-m1-rc/CustomTrigger.exe`
- EXE size: 203,776 bytes
- EXE SHA-256: `E6EECCFB00ED682333352310A714B4C5B9DB60082282F4A6D4A6C5FB0983BF1B`
- Managed DLL SHA-256: `899E155FB537522F09BACB447CC9F1ADCBEC157048F42FCA7CA08AB6A3F1B8EE`
- Package files: 477
- Package bytes: 179,870,988
- Package manifest SHA-256: `4BCBDB68471ECE2A87A4AA728379AF001CA9E818B8CC715ABD8803487921E1AD`
- File/product version: `1.1.0`
- Publish started: `2026-12-05T23:51:21.4241492+08:00`
- Publish exit: `0`

## Isolated candidate smoke

The smoke launched only the process created from the candidate EXE, with a fresh temporary `--config` directory. It did not target or launch either protected package.

- Process ID: `25616`
- Started: `2026-12-05T23:51:28.3384868+08:00`
- Ended: `2026-12-05T23:51:31.4482807+08:00`
- Exit code: `0`
- Marker: `tests/reports/m1-empty-state/candidate-smoke-20261205-235128334/m15-empty-state-smoke.json`
- Marker time: `2026-12-05T23:51:30.7391412+08:00`
- Marker observations: `freshRuleCount=0`, `startupWindowCount=1`, `autoEditorOpened=false`, `functionalEmptyState=true`, `existingTemplateEntryCount=6`, `blankTriggerSelected=true`, `blankBlockCount=0`, `blankHintVisible=true`, save/test/add `false` before and `true` after trigger selection, `deletingLastRuleRestoredEmpty=true`, `emptyAfterReload=true`.
- The smoke process was no longer running after normal exit.

## Protected state

No command targeted `dist/CustomTrigger-m1` or `dist/CustomTrigger-m1-fix`. Their newest write times remain before this task's implementation and packaging work:

| Directory | Files | Bytes | Newest write UTC | Current manifest SHA-256 |
|---|---:|---:|---|---|
| `dist/CustomTrigger-m1` | 479 | 179,851,697 | 2026-12-05T15:20:51.0052558Z | `052FF6CCD6B6C1EE4295EB550D2B26AB1F2C84762F427F07D1FB20D6551649A7` |
| `dist/CustomTrigger-m1-fix` | 480 | 179,980,201 | 2026-12-05T15:21:36.1751386Z | `B66D856F5D9330CF14687631CBBA05E7E8D353062358DB7C366B1ECE6A4D1164` |

Visual resources/tokens in `App.xaml`, the existing `BuildTemplateCards` function, block drag model/behavior, `master`, and tag `v1.0.0` were not modified.
