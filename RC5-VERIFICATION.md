# CustomTrigger M1.5 rc5 verification

Candidate code commit: `9dd361ddf528d05e5edf25db60386d75643c1df5`

Authoritative design input: `7ed9f91` (`mockups/RC3-AUDIT.md`, rc4 recheck
rows only). Reviewer follow-ups D-M15-03, stable AutomationIds, and the A32
fixture clarification are also covered below. No audited visual value was
reinterpreted or extended beyond the frozen design.

This is the post-build evidence commit. It adds verification records after
`dist/CustomTrigger-m15-rc5` was frozen; it does not rebuild or alter the
candidate package.

## Verdict

Deterministic build, headless/unit/DLL, no-window StaticCheck, offscreen
captures, and package integrity all **PASS**. Real foreground verification is
honestly **FAIL / incomplete**: the one approved confirmation run was stopped
at its first failure and was not retried. D-M15-03 is partial and V-001 is a
recorded real foreground failure.

## Findings and fixes

| Finding | Status | Exact files / lines | Change and deterministic evidence | Remaining limitation |
|---|---|---|---|---|
| Expanded parameter text is vertically clipped; mute `30` and path `C:\Work` show only part of the value | **PASS (headless + offscreen)** | `Themes/SemanticTokens.xaml:484,498`; `RuleEditorWindow.xaml.cs:338-352` | Moved `10,4` padding from the TextBox content host onto shared chrome, leaving the host height available to text. Single-line fields use `VerticalAlignment.Center`; multiline fields use `VerticalAlignment.Top`. `RC5AuditTests.cs:64-102` measures realized host heights. Captures `04-editor-expanded.png` and `08-toast.png` show the complete `30` and `C:\Work`. | Caret/IME rendering in a live focused field remains foreground-only. |
| Editor title has a persistent input border | **PASS (headless + offscreen)** | `Themes/SemanticTokens.xaml:533-565`; `RuleEditorWindow.xaml:43`; `RC5AuditTests.cs:146-152` | Added `EditorTitleTextBox`: transparent 1px border at rest, `BorderStrongBrush` on hover, `PrimaryBrush` on keyboard focus. Captures `03`, `04`, `05`, and `08` show no persistent border. | Actual hover/focus transition remains foreground-only. |
| Plus-panel Waiting uses green instead of control-flow purple `#6D4AD8` | **PASS (headless + offscreen)** | `RuleEditorWindow.xaml.cs:3266-3278`; `RC5AuditTests.cs:150-160` | Control-category items now use exact RGB `(109,74,216)` and control tint rather than action green. The realized Waiting-only panel contains a purple icon. Capture `05-plus-panel.png`. | Exact color under a live monitor profile is foreground-only. |
| Notification sound chip with an empty value shows only `聲音：` | **PASS (headless + offscreen)** | `RuleEditorWindow.xaml.cs:3196-3200,3280-3289`; `RC5AuditTests.cs:161-171` | Added central sound labels; empty string maps to `未設定`, `default` to `預設`. Capture `08-toast.png` visibly reads `聲音：未設定`. | None for this deterministic rendering. |
| Audit 3.6 trigger parameters are not the specified two-column 248/126 grid | **PASS (headless)** | `Editing/M15DesignSystem.cs:17-18`; `RuleEditorWindow.xaml.cs:255-332`; `RC4AuditTests.cs:239-244`; `RC5AuditTests.cs:137-145` | Replaced the uniform grid with fixed 248px and 126px `Grid` columns and row placement. Tests assert exact `GridLength.Value` plus device-rounded rendered geometry within 0.5px. | Exact live DPI conversion remains foreground-only. |
| A32 needs a legitimate three-chip Notification fixture | **PASS (headless + offscreen)** | Design source `VISUAL-DESIGN.md:606,793`; `Editing/BlockEditorModel.cs:1154-1159`; `RuleEditorWindow.xaml.cs:1861-1862,3196-3200`; `UI/AdaptiveChipPanel.cs:30-58`; `RC5AuditTests.cs:172-207` | The frozen design explicitly includes Notification `聲音`. Added persisted `sound="default"`, label/UIA name `聲音`, visible value `預設`, and three summary chips. Notification is the A32 fixture and wraps to 64px at 900x600. | No invention: no new parameter was added beyond the frozen design. Live hover tooltip remains foreground-only. |
| Reviewer D-M15-03: only the card center opens the editor | **PARTIAL / foreground FAIL** | Root cause and fix: `MainWindow.xaml.cs:178-197,326-339,353-408`; `MainWindow.xaml:197`; regression: `RC5AuditTests.cs:116-128`; UIA cases: `tools/verify-drag.ps1:2421-2520` | Root cause: the old bubble `MouseLeftButtonUp` listener produced activation only when the physical point hit a child. Padding/blank card areas had no hit-test surface. Added a full-surface transparent rectangle, transparent content grid, preview mouse activation, pointer focus, card keyboard routing, and an editor reentrancy guard. Headless/static contracts pass. | The approved run proved center and top-left open. Bottom-right failed before input because the verifier treated `-12` as an absolute offset; keyboard was not run. The post-run verifier edge repair is **unverified**. Double-click was not separately exercised. |
| Reviewer editor-open routing conditions | **PARTIAL, no observed overlay cause** | `MainWindow.xaml.cs:379-409,485-505`; confirmation transcript | The center/top-left run found the expected app process and opened an owned editor window with `CanvasScroller`; no overlay, modal scrim rejection, alternate dialog, or startup/data failure was observed. `OpenEditor` was reached and `ShowDialog` owns the editor. A guard prevents duplicate editor construction during a pending dialog. | Full lifetime, double-click, alternate data states, and every focus owner remain for independent foreground review. |
| Stable selector text is patched by the verifier | **PASS (headless + no-window static)** | `UI/DropTargetMarker.cs:6-20`; `RuleEditorWindow.xaml.cs:1327-1337,1823-1832,3248-3263`; `M15-VERIFICATION.md:99-115`; `tools/verify-drag.ps1:165-240` | Added `Editor.Sequence.Root[.index]`, `Editor.Sequence.Block.<id>.<kind>[.index]`, and reusable body/marker helpers. Preserved `Block.<blockId>.Grip`. The custom marker peer exposes Group controls to UIA. The verifier now locates stable IDs. | Independent foreground drag acceptance remains required. |
| Selector failures are not diagnosable | **PASS (no-window static design)** | `tools/verify-drag.ps1:789-850`; `evidence/rc5-drag-staticcheck.txt` | On selector timeout, the verifier logs up to 30 raw UIA descendants with ControlType, Name, AutomationId, class, offscreen state, and bounding rectangle. StaticCheck proves the path with no candidate process, input, or window. | It has not been forced against a fresh failing foreground tree in this round. |
| Confirm custom drag markers are absent from UIA Control view | **PASS static; foreground incomplete** | `UI/DropTargetMarker.cs:8-19`; `RuleEditorWindow.xaml.cs:1327-1337,1823-1832` | A real marker peer now returns `IsControlElementCore() = true`, `IsContentElementCore() = true`, and ControlType Group. The failed pre-fix transcript is retained. | The fixed peer was observed on V-001 in the confirmation run, but the required full V-002/V-003/V-010 set was not reached after the stop. |
| Confirmation run: V-001 reorder | **FAIL (real foreground)** | Failure evidence: `evidence/rc5-foreground-confirmation.txt`; model semantics: `Editing/BlockEditorModel.cs:236-249`; marker mapping: `RuleEditorWindow.xaml.cs:1319-1324`; corrected test: `tools/verify-drag.ps1:2552-2565` | `Editor.Save` was found and save completed, but persisted root remained `[drag_first,drag_second,drag_container]` instead of `[drag_second,drag_first,drag_container]`. Investigation shows the old scenario used `Editor.Sequence.Root.1`, the boundary immediately before the source at index 1; same-sequence insertion at its own index is a no-op. The corrected scenario targets front marker `.0`. | The verifier target correction is **unverified** because the foreground limit was already spent. The recorded foreground result remains FAIL. |
| Required full drag suite after editor/selector fixes | **NOT RUN after stop** | `evidence/rc5-foreground-confirmation.txt`; prior `evidence/rc5-foreground-drag-debug.txt` | The first run stopped immediately after D-M15-03 and V-001 failures. No second foreground attempt was made. V-002 through V-010 were not completed. | Must be run independently by Reviewer. |

## Foreground confirmation record

The single approved confirmation transcript is
`evidence/rc5-foreground-confirmation.txt` (4,758 bytes, SHA-256
`2c105f05082c296cbe77233a5b67b01d325cdd7a07ed049302e31b5b1db9baf6`).
The earlier failed debug batch remains at
`evidence/rc5-foreground-drag-debug.txt`.

| Check | Result | Evidence |
|---|---|---|
| D-M15-03 center click | **PASS** | Editor window and `CanvasScroller` appeared. |
| D-M15-03 top-left `(50,40)` | **PASS** | Click point `(490,479)`; editor window appeared. |
| D-M15-03 bottom-right | **FAIL before input** | Verifier passed `(-12,-12)` as an absolute offset against a `440,439,335x146` card. Cleanup completed; verifier was repaired afterward to calculate inward from the right/bottom edges. |
| D-M15-03 `SetFocus` + Enter | **NOT RUN** | Stop instruction applied after the first failure. |
| V-001 reorder | **FAIL** | Save used `Editor.Save`; persisted order did not change. Root cause analysis and the unverified `.0` scenario correction are above. |
| V-002 through V-010 affected cases | **NOT RUN** | Confirmation stopped; no retry authorized. |
| Residual windows/processes | **PASS** | No `CustomTrigger` process remained after the stop. |

Post-run changes to `tools/verify-drag.ps1` for bottom-right edge coordinates
and V-001 front-marker selection are test-harness corrections only. They were
checked by no-window StaticCheck but have **no foreground confirmation**.

## Automated and static verification

| Gate | Result | Evidence |
|---|---|---|
| Release build | **PASS, 0 warnings / 0 errors** | `evidence/rc5-build-headless-verification.txt` |
| Full allowed headless/unit/DLL suite | **PASS, 79 passed / 0 failed / 1 deferred foreground** | `evidence/rc5-build-headless-verification.txt` |
| rc5 visual/routing/UIA/determinism/StaticCheck | **PASS, 0 failed checks** | `evidence/rc5-static-verification.txt` |
| Frozen-design and protected-ref suite | **PASS, 0 failed checks** | `evidence/m15-static-verification.txt`; master `7ed9f91`, protected baseline `cf2922a` |
| Drag StaticCheck | **PASS; candidate_started=False, input_sent=False, windows_opened=False** | `evidence/rc5-drag-staticcheck.txt` |
| Package verification | **PASS** | `evidence/rc5-package-verification.txt`; rc4 and all protected packages retain their aggregate hashes |

The headless regressions are in `tests/CustomTrigger.Tests/RC5AuditTests.cs:23`
and the updated audit coverage in `RC4AuditTests.cs:239`. They cover text host
clipping, title chrome, purple control flow, empty sound, exact grid
definitions, A32 three-chip wrapping, full-surface hit layer, editor factory
contract, Enter routing, stable drop-target IDs, and marker UIA exposure.

## Reproducible build and package

SDK is pinned to **10.0.401** by `global.json`. Two independent clean publishes
of commit `9dd361d` used the exact `BUILD-RELEASE.md` rc5 command and were
compared as raw bytes:

| Artifact | Independent clean A / B | Final rc5 | SHA-256 |
|---|---|---|---|
| `CustomTrigger.exe` | byte-identical | match | `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346` |
| `CustomTrigger.dll` | byte-identical | match | `cc555ec4038e6fe0ad06eb6be317dc7ecc4f55c07c287353f5a4325069ef224d` |
| Sorted 479-file publish manifest | byte-identical | n/a before captures | `05d4c9f962d41bce4be185d94868ef1f36735a12532a968101eb4635b1408ed1` |

The final package contains 498 files / 180,554,983 bytes. Aggregate SHA-256
over sorted `sha256  relative/path` rows is
`483bf05ffef34313d3547af5a5a55786f8d0485de4206e4674005843935f2eda`.

| Final artifact | SHA-256 |
|---|---|
| `PACKAGE-MANIFEST.sha256` | `8eb6b738d60be843829b5700b3c49a32a80ab3241752e6a7f8b9ed401dfe106a` |
| `SHA256SUMS.txt` | `a619d4d332ebd73d70cb92af0601860c89e97e289f28df5637efb44d60e33751` |

Package path: `dist/CustomTrigger-m15-rc5`. The DLL does not contain the
checkout branch marker. PDB, font, and mutable data files are absent.

## Offscreen captures

All eight PNG/TXT pairs plus `capture-ok.txt` were generated by the installed
rc5 EXE in `mode=offscreen-render-target-bitmap`; no window was shown and no
input was sent. Path: `dist/CustomTrigger-m15-rc5/captures`.

- Fixture: `rc5-v1`, SHA-256
  `5774b163b330565731fdc60b8b27a6cd1100ba774da3f179d6a99ff318dea734`.
- Capture-set aggregate SHA-256:
  `e9495684e2a6b0b7bdd4ca3d35a69250d9568394cc653737161009c7e1173bff`.
- `04-editor-expanded.png` was visually inspected: `30` is fully visible.
- `08-toast.png` was visually inspected: `C:\Work` is fully visible and the
  empty sound chip reads `聲音：未設定`.

## Remaining foreground-only review

D-M15-03 bottom-right and keyboard activation; double-click behavior; V-001
with the corrected front marker; V-002, V-003, V-004 delete/Escape, and V-010
after the marker-peer/Save changes; title hover/focus chrome; live focus/IME
caret behavior; dynamic reduced motion and shadows; native DPI at 150%/200%;
and the independent Reviewer foreground acceptance run.
