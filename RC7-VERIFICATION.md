# CustomTrigger M1.5 rc7 verification

Candidate code: `e22fd35b51c76a686837180da411951cba42911a`

Evidence parent: `32fa5ffd37b6dba6f6f1c983ff069a42d169036a`

rc6 candidate: `3c7069ff43dfbd1224841df31f12bbf16986397a`

## Stray Primary-line root cause

The bad stripe was the end-of-root insertion marker, not focus chrome. Each
drag marker contains a three-DIP `AccentBrush` line (`#2563EB`). The marker was
created visible whenever `_model.InsertionTarget == target`, and the editor
remembered the end-of-root slot as its insertion target. A later selection or
capture-state rebuild therefore recreated that line with no drag in progress.
`SetInsertionTarget` also raised the document-changed event, causing an
unnecessary canvas rebuild and marking the editor dirty for transient pointer
feedback.

The shared fix separates insertion intent from drag feedback:

- `SetInsertionTarget` remains available for palette and keyboard insertion but
  no longer raises `Changed`.
- Marker visibility is now a pure function of `_dragActive` and the current
  `_dragTarget`. A marker is visible only when a pointer drag is active and its
  target exactly matches that drag target.
- `UpdateDropFeedback` uses the same predicate, preserving the designed marker
  during an actual drag, including invalid/deleted feedback paths that must hide
  it.

The other suspected sources were checked and ruled out:

- `KeyboardFocusVisual` is a rounded Control focus ring, and offscreen capture
  state has no keyboard focus.
- The selected card's two-DIP rounded Primary border is intentional and remains.
- The add row uses a neutral one-DIP border, not Primary.
- The marker is outside the card clip; container clipping was not involved.
- The bad band was exactly two rendered rows, 918 pixels wide, detached from
  the row below it, matching the three-DIP insertion-line resource.

## Drag verifier failures

The rc6 Reviewer transcript was available at
`artifacts/g4-m15-review/run/drag-rc6-all.txt`.

| Check | rc6 evidence | Classification | rc7 correction |
|---|---|---|---|
| V-002 | Transcript line 290 could not find `Editor.Sequence.Block.drag_container.Body.0`; the Repeat was default-collapsed. | Verifier lookup bug. The product correctly does not realize a collapsed child sequence. | Expand `Block.drag_container` by AutomationId, then resolve the body marker and `Block.drag_first.Grip`. |
| V-003 | Transcript line 409 could not find `Editor.Sequence.Block.depth_5.Body.0`; all repeat ancestors were default-collapsed. | Verifier lookup bug; the deepest peer does not exist until its ancestors are realized. | Expand `depth_0` through `depth_4` by stable IDs, then use the full deepest marker ID and exact candidate grip ID. |
| V-004 delete | Transcript lines 526 and 570 show the verifier dragged `Block.keep_wait.Grip`; the product then deleted `keep_wait` as requested. | Verifier positional-selection bug. Delete semantics were faithful to the selected source. | Select `Block.delete_me.Grip` explicitly and stop toggling the first two rows before source selection. All original structure assertions remain. |
| V-010 | Transcript line 744 used `drag_container`, but the fixture root is `invalid_container` (lines 690/692). | Verifier fixture-ID mismatch. The product peer naming model is correct. | Expand and address `Block.invalid_container` plus `Editor.Sequence.Block.invalid_container.Body.0`. |

Selector failures now enumerate up to 30 descendants carrying AutomationIds
and print ControlType, Name, offscreen state, and rectangle geometry. The static
check parses the verifier with the PowerShell AST and requires stable-ID
lookups for these checks. No foreground UI was opened and no input was sent in
rc7.

## Exact source changes

| File | Lines | Change |
|---|---:|---|
| `src/CustomTrigger/Editing/BlockEditorModel.cs` | 141-147 | Treat insertion target as transient UI state; no document-changed/dirty notification. |
| `src/CustomTrigger/RuleEditorWindow.xaml.cs` | 121-125 | Expose deterministic drag, visible-marker, and keyboard-focus state for tests. |
| `src/CustomTrigger/RuleEditorWindow.xaml.cs` | 1357-1361 | Create marker lines collapsed unless the current pointer drag owns that exact target. |
| `src/CustomTrigger/RuleEditorWindow.xaml.cs` | 2605-2638 | Apply the same drag-only visibility predicate during feedback and define it once. |
| `tests/CustomTrigger.Tests/RC7AuditTests.cs` | 31-369 | Marker/focus lifecycle, stable nested IDs, exact rc6 image pattern, overlay-split detection, and synthetic designed-border controls. |
| `tests/CustomTrigger.Tests/Program.cs` | 27-43, 91-92 | Add the two rc7 tests and packaged-capture audit entry point. |
| `tools/verify-drag.ps1` | 159-238, 884-919, 1597-1637, 2743-3095 | AST check, stable-ID expansion, exact source/target IDs, and bounded UIA failure dump. |
| `scripts/clean-rc7-build.ps1` | all | Repository-bounded rc7 clean. |
| `scripts/verify-rc7-package.ps1` | all | rc7 manifest, capture, checksum, branch, and protected-package verification. |
| `scripts/verify-rc7-static.ps1` | all | rc7 source, tests, verifier AST, and capture-contract checks. |
| `BUILD-RELEASE.md` | 358-394 | Reproducible rc7 clean publish procedure. |

## Capture and test evidence

- The detector rejects the rc6 regression in all four reported files:
  `03` at y=315 h=2, `04` at y=456 h=2, `05` at y=464 h=2, and `08` at
  y=464 h=2. Evidence: `evidence/rc7-stray-line-before.txt`.
- Fresh rc7 captures embed candidate `e22fd35b51c7`, fixture `rc5-v1`, and
  `mode=offscreen-render-target-bitmap`. All eight PNG/TXT pairs are present.
- The packaged-capture audit reports eight images and zero stray insertion
  lines. Evidence: `evidence/rc7-packaged-capture-verification.txt`.
- The detector requires a floating two-to-four row blue band surrounded by
  unchanged background and also supports modal-scrim split bands. Synthetic
  selected/button/add-row borders must produce zero hits.
- Release build: 0 warnings, 0 errors. Full headless/unit/DLL suite:
  81 passed, 0 failed, 1 foreground smoke deferred. Evidence:
  `evidence/rc7-build-headless-verification.txt`.
- Static verification and AutomationId-only AST verification: PASS.
  Evidence: `evidence/rc7-static-verification.txt`,
  `evidence/rc7-drag-staticcheck.txt`.
- Two independent clean publishes were byte-identical. Raw 498-file aggregate
  `b0174ee8dcc5ad9b90515b47f3b037325ebccf28b25aa8f870ac610c03411ec1`;
  manifest differences: 0. Evidence: `evidence/rc7-reproducibility.txt`.

## rc7 package

Package: `dist/CustomTrigger-m15-rc7`

Raw reproducibility aggregate:
`b0174ee8dcc5ad9b90515b47f3b037325ebccf28b25aa8f870ac610c03411ec1`

Final package aggregate (498 files, including captures and checksum files):
`b006abe85728a1ba16aa1701f32593766ffd8f6cb5077d418d639af50bbb8439`

| File | SHA-256 |
|---|---|
| `CustomTrigger.exe` | `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346` |
| `CustomTrigger.dll` | `f803a23c2546a38ad0ae5cd38fdd319faeb1883b7d0d17b9263c057de27bdd93` |
| `PACKAGE-MANIFEST.sha256` | `349520569f95974710cb4eb64a9747dea3bae445892cd4d82ad45aba7756979e` |
| `SHA256SUMS.txt` | `da529e917b732ca71cc0e9918f1d2f5a2d771f16c4c55bf387076ddf9bdb07db` |

The verifier recomputed both checksum files and protected every earlier package,
including rc6 aggregate
`b62626dcf7dc8784d4b7fbd189c7325e30504c403606cb7e62ad9da94a8d0f24`.
Evidence: `evidence/rc7-package-verification.txt`.

## Remaining Reviewer checks

- When foreground work is separately authorized, run the updated
  AutomationId-only V-002, V-003, V-004 delete, and V-010 checks against rc7.
  V-004 must drag `Block.delete_me.Grip`, not a positional grip.
- Re-run the remaining V-002 through V-010 foreground drag matrix and the
  keyboard/focus behavior that cannot be proven by offscreen capture.
- Review the eight rc7 images visually for non-target hover, focus,
  reduced-motion, and DPI behavior.
