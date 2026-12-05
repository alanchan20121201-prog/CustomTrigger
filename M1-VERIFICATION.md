# CustomTrigger v1.1.0 M1 Verification

## Source and build

- Working branch: `v1.1-dev`
- Fetched `origin/master` base: `f341fec05c7bec0ebaa073882bccb92cffc23f3d`
- Required design history present on the branch: `de4a63edf7ee12c6a4b8aba5f2f44103945f61ce`, `34615fef95caabd2340a0dbe8ad9c6213404f173`, `09b4652`
- Build: `dotnet build CustomTrigger.slnx -c Release`
- Required result: 0 warnings, 0 errors
- Full suite: `dotnet run --project tests/CustomTrigger.Tests/CustomTrigger.Tests.csproj -c Release`
- Required result: 57 passed, 0 failed
- M1 package: `dist/CustomTrigger-m1/CustomTrigger.exe` (256 files, 154.5 MB)
- EXE SHA-256: `e6eeccfb00ed682333352310a714b4c5b9db60082282f4a6d4a6c5fb0983bf1b`
- WPF smoke marker: `artifacts/final-ui-smoke/smoke-ok.txt`
- Old v2 open/edit/run marker: `artifacts/final-old-rule/data/m1-old-rule-smoke.json`

## Per-item evidence

| Item | Result | Evidence |
|---|---|---|
| V-001 | PASS | Test `V-001 drag insertion`: drops wait at root index 1, asserts 3px target, A→wait→B order, and persisted JSON order. |
| V-002 | PASS | Test `V-002 drag into container`: drops notify into `repeat`, then execution observes 3 calls and one run record. |
| V-003 | PASS | Test `V-003 nesting limit`: sixth nested container position is rejected with “最多 5 層”. |
| V-004 | PASS | Test `V-004 drag-out delete and cancel`: 79px does not delete, 80px shows delete state, cancel preserves order, drop deletes. |
| V-005 | PASS | Test `V-005 duplicate block`: Ctrl+D model path creates a new id with equal parameters; both execute. |
| V-006 | PASS | Test `V-006 keyboard editor model`: move, indent, outdent, delete, undo and JSON round-trip; source assertions cover F6/Tab/arrows/Alt/Ctrl/Enter/Ctrl+D/C/V/X/Delete/Ctrl+Z/Y/Ctrl+F/Esc. |
| V-007 | PASS | Test `V-007 inline parameter summary`: compiled inline editor uses in-place `TextChanged` and immediately rebuilds the summary chip; real WPF editor opens in smoke marker. |
| V-008 | PASS | Test `V-008 validation location`: missing path is blocked with a block id; UI red frame, top error links, and jump handler are source-asserted. |
| V-009 | PASS | Test `V-009 undo and redo`: three insertions, three undos, then three redos. |
| V-010 | PASS | Test `V-010 invalid trigger drop`: trigger types are not block types, cannot enter containers, and palette trigger item is disabled with reason. |
| V-011 | PASS | Test `V-011 block limit`: block 100 is accepted; block 101 is rejected with the 100-block explanation. |
| V-012 | PASS | Test `V-012 palette search and disabled script`: Chinese “等待” and English `wait` both match; Script is disabled with M4 reason; all categories exist. |
| V-013 | PASS | Test `V-013 five runnable templates`: five templates validate immediately and contain no M3/M4 blocks. |
| V-014 | PASS | Test `V-014 open folder and file`: fake launcher proves Explorer folder launch, default-program file launch, and `.exe` rejection. |
| V-015 | PASS | Test `V-015 program arguments`: Chinese/space executable path and both newline and JSON argument forms preserve argument boundaries. |
| V-016 | PASS | Test `V-016 notification`: recording notifier receives exact title and body. |
| V-017 | PASS | Test `V-017 lock confirmation timeout`: denied/timed confirmation makes no action call and records `confirm_timeout`; UI confirmation uses 10-second timer. |
| V-018 | PASS | Test `V-018 mute restore and unmute`: mute schedules restore of prior state; unmute restores immediately. Tray unmute path remains covered by compiled app smoke. |
| V-019 | PASS | Test `V-019 file copy modes`: same-name skip preserves old content; overwrite copies and outputs destination path. |
| V-020 | PASS | Test `V-020 UTF-8 append`: two appends produce UTF-8 without BOM. |
| V-021 | PASS | Test `V-021 clipboard privacy`: write/read round-trip works and secret clipboard content is absent from JSONL. |
| V-022 | PASS | Test `V-022 dialog result`: OK outputs `true`, Cancel outputs `false`, timeout records `cancelled(dialog_timeout)`. |
| V-023 | PASS | Test `V-023 five-second wait`: measured wall-clock duration is at least 5000 ms before subsequent action. |
| V-024 | PASS | Test `V-024 repeat`: repeat 3 produces three notification calls in one run record. |
| V-025 | PASS | Test `V-025 for each context`: three items produce current item 甲/乙/丙 and 1-based index 1/2/3. |
| V-026 | PASS | Test `V-026 conditional branches`: then, else-if and else each route once; no match without else records skipped and continues. |
| V-027 | PASS | Test `V-027 menu branches and timeout`: second option routes to second branch; no response records `cancelled(menu_timeout)`. |
| V-028 | PASS | Test `V-028 stopped is not failure`: Stop Shortcut prevents following work and records result `stopped`. |
| V-029 | PASS | Test `V-029 skip-current-iteration final semantics`: body A/Skip/B runs 3 times; A=3, B=0, all three loop summaries appear, following root work runs once, no failure, final result `ok`. |
| V-030 | PASS | Test `V-030 terminal action placement`: lock inside container is rejected; non-final lock blocks validation; move-to-last fixes it. |
| V-031 | PASS | Test `V-031 v2 to v3 migration`: two-step v2 rule preserves ids, order, params, onError and confirm; byte-identical v2 backup exists. |
| V-032 | PASS | Test `V-032 migration rollback`: backup restored, reloaded, migrated again, and generated v3 JSON matches. |
| V-033 | PASS | Test `V-033 unknown block safety`: schema-v3 file is byte-unchanged after load; unknown type blocks validation/execution and is named in the error. |
| V-056 | PASS | Test `V-056 power confirmation`: denial makes zero power calls; accepted sign-out action records `("logoff", 0)`. No shutdown command runs. |
| V-057 | PASS | Test `V-057 power placement`: power inside container is rejected; non-final power blocks validation; move-to-last succeeds and validates. |

## Migration and rollback evidence

The v2 fixture uses `schemaVersion: 2` and two `steps`. After load, tests assert schema 3, two `blocks`, original ids, order, params, `onError`, and `confirm`. The backup under `data/backups/rules.v2.bak-*` is byte-for-byte equal to the original v2 file. Restore copies that backup over `rules.json`; a second load migrates to identical v3 JSON.

The old-rule EXE smoke starts the real application with a v2 fixture, opens the real block editor, applies a duplicate/move edit, saves, and executes manually. Its marker records `migrated: true`, `blocks: 3`, `runResult: "ok"`, `schemaVersion: 3`, and the v2 backup path.

## Remaining limitations

- M1 implements only §21.2 actions 1–12; `setVar` and script are intentionally absent.
- M1 condition operands are literals only; data/variables and conditional skip remain M3 work.
- Physical USB/Wi-Fi/sleep/lock/audio hardware and the full 30-minute mute wall-clock duration require owner or reviewer hardware verification. Automated mute restore uses a deterministic timer hook.

