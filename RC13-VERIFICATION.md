# CustomTrigger M1.5 rc13 verification

Candidate code: `8020a2fd58d6330cbb589afa41c22fa984adbb9f`

Candidate parent: `c62b4832ee3510583b66707d780a7c191680b681`

Package: `dist/CustomTrigger-m15-rc13`

Post-build evidence: this commit

## Root cause and remediation

The selected-state regression was introduced by rc9 commit `43775b5`, which
replaced the card's own rounded `Border` with an overlaid `Border` stored in
`_blockCardOutlines`. That overlay was appended to the card's three-column
`Grid` without setting `Grid.ColumnSpan`. It therefore arranged only in the
default left connector column. The result was the observed left Primary stroke;
the occasional short bottom stroke was the same border's arranged edge.

The independent category stripe was the next grid column and had a lower
z-order than the expanded parameter surface. The selected overlay and the
body surface could therefore replace either part or all of the stripe,
especially in expanded captures. rc12's `AdaptiveChipPanel.EnableOverflowIndicator()`,
template title lookup, hidden `+N` hit target, and rc12 clipping path do not
participate in this failure. rc12 changed only `AdaptiveChipPanel`; the broken
selection path was already present in the rc11 capture.

rc13 adds `BlockSelectionOutline`, a zero-layout `FrameworkElement` that draws
a complete 2-DIP rounded stroke outside the clipped content grid. The source
card grid retains its clipping and all original content arrangement. The
category stripe is now an explicit 4-DIP layer at z-index 9, below the
selection frame and above expanded body surfaces, so it remains visible through
the full card height. The link between the first nested level and the
otherwise unconditional 16-DIP indentation is preserved by the existing
depth-specific child inset. The fixed overlay no longer incidentally inflates
the card's auto connector column.

## Selected-frame and stripe proof

`RC13AuditTests` creates a real 900x600 WPF editor, selects an action block,
renders it, and asserts:

- the selected frame is 2 DIP, uses `PrimaryBrush`, and has radius 10 DIP;
- rendered `#2563EB` pixels exist on the top, right, bottom, and left edges;
- the category stripe has a visible 4-DIP source width;
- its center is action green `#2A915E`, not Primary;
- the unselected frame remains 1 DIP;
- the frozen rc12 panel width remains 749 DIP;
- every nested outer-frame step remains exactly 16 DIP.

The observed samples are:

```text
top=(34,194) #2563EB right=(876,205) #2563EB
bottom=(34,386) #2563EB left=(22,205) #2563EB
stripe=(26,290) #2A915E
PASS: complete four-edge Primary frame and independent category stripe
```

The before/after visual is `evidence/rc13-selection-before-after.png`
SHA-256 `321998a98030c9443abf31c04b9f05654eb7bb1dfb95e99a9af44ffcd872ce04`.
The dedicated selected capture is
`captures/09-selected-frame.png`, SHA-256
`a88ec5aeafa74022a29674b8ab62b5f1145289b7ac8b35fb38e82f828cee629f`.
Captures 03, 04, 05, 08, and 09 were visually inspected: the Primary frame is
complete on all four sides and the four-DIP category color remains visible
beside it. Capture 05 shows the complete dimmed frame behind the modal.

## Changed files and lines

| File | Lines | Change |
|---|---:|---|
| `src/CustomTrigger/UI/BlockSelectionOutline.cs` | 1-74 | Zero-layout, hit-test-transparent rounded card overlay; selected strokes render outside the content grid. |
| `src/CustomTrigger/RuleEditorWindow.xaml.cs` | 51, 309-315, 1563-1570, 1867-1881, 1990-1996 | Use the overlay, preserve the independent 4-DIP stripe and z-order, and keep the rc9 first-level 16-DIP geometry. |
| `src/CustomTrigger/UI/VisualCaptureService.cs` | 208-214 | Add the dedicated `09-selected-frame` offscreen capture. |
| `tests/CustomTrigger.Tests/RC13AuditTests.cs` | 1-190 | Sample Primary on all four rendered edges and prove the category stripe remains green. |
| `tests/CustomTrigger.Tests/RC7AuditTests.cs` | 85-93, 238-395 | Update the outline contract and distinguish a complete/dimmed selection frame from a drag-only insertion line. |
| `tests/CustomTrigger.Tests/RC9AuditTests.cs` | 222-226 | Add measured geometry to the existing 16-DIP failure diagnostic. |
| `tests/CustomTrigger.Tests/Program.cs` | 108 | Register the rc13 regression. |
| `scripts/clean-rc13-build.ps1` | all | Repository-bounded rc13 clean build. |
| `scripts/verify-rc13-repro.ps1` | all | Two independent clean publishes and byte comparison. |
| `scripts/verify-rc13-static.ps1` | all | Scope, visual contract, capture, protected-ref, and XML/XAML gate. |
| `scripts/verify-rc13-package.ps1` | all | Nine-capture, checksum, protected-package, and branch gate. |
| `BUILD-RELEASE.md` | 471-508 | Exact reproducible rc13 Release/publish controls. |

No UIA, focus, editor, keyboard, drag, overflow, or unrelated visual behavior
was changed.

## Commands and results

| Gate | Command | Result |
|---|---|---|
| Release | `scripts\\clean-rc13-build.ps1`; `dotnet build CustomTrigger.slnx -c Release` | PASS, 0 warnings, 0 errors |
| Full headless/unit/DLL | `dotnet run --project tests\\CustomTrigger.Tests\\CustomTrigger.Tests.csproj -c Release --no-build -- --headless` | PASS, 92 passed, 0 failed, 1 foreground test deferred |
| Static | `scripts\\verify-rc13-static.ps1` | PASS |
| Drag StaticCheck | `tools\\verify-drag.ps1 -StaticCheck` | PASS; 5 selectors, no app/input/window |
| Capture audit | Tests `--verify-rc8-captures` on rc13 captures | PASS, 8 standard PNGs, zero stray insertion lines |
| Dedicated capture | `09-selected-frame.png` / `RC13AuditTests` | PASS, four Primary edges plus visible green stripe |
| Reproducibility | `scripts\\verify-rc13-repro.ps1` | PASS, independent publishes byte-identical |
| Manifest/protected | `scripts\\verify-rc13-package.ps1 -BuildCommit 8020a2f...` | PASS; rc12 and every older package unchanged |

Canonical transcripts:

- `evidence/rc13-release-build.txt`
- `evidence/rc13-headless-final.txt`
- `evidence/rc13-static-verification.txt`
- `evidence/rc13-drag-staticcheck.txt`
- `evidence/rc13-packaged-capture-verification.txt`
- `evidence/rc13-selected-frame-checks.txt`
- `evidence/rc13-reproducibility.txt`
- `evidence/rc13-final-clean-publish.txt`
- `evidence/rc13-package-verification.txt`

## Captures

Mode: `offscreen-render-target-bitmap`, build commit
`8020a2fd58d6330cbb589afa41c22fa984adbb9f`, fixture `rc5-v1`.

| Capture | SHA-256 |
|---|---|
| `01-main.png` | `76295d7eb5647d0423eb3493787cfc2d5531c4c331b4da472128a01f990f3ed1` |
| `02-empty.png` | `a298f1b4734e0ad82c785c96c3a94c9efa5241a78eb7064012cd6314aef56b46` |
| `03-editor-collapsed.png` | `a8fe8c45e6419097a327e92b5f06f669746bc1cc6c7010dcd2f5e77a5ad36185` |
| `04-editor-expanded.png` | `f47e7770fc86eb829bd84303b68b8a050de16f3fd31eafab9072b8d5aab57199` |
| `05-plus-panel.png` | `91359df6b883bde097a93f968930e5bfc179654bd87fc4326ad396646c3969b5` |
| `06-history.png` | `41f4cae959fda3e833faf1dcf1ecc3453303276455f729b137d5dff23d48fe8e` |
| `07-dialog.png` | `46d3566b65f6d59364f65fe9ccddca6ab7a9aca5630366fab94e8cc3f75e9051` |
| `08-toast.png` | `7ae217905d0b4cfa0c2ddb6c8d0d4c84326cf564a24b1e0900a58263c6e62c47` |
| `09-selected-frame.png` | `a88ec5aeafa74022a29674b8ab62b5f1145289b7ac8b35fb38e82f828cee629f` |

The package contains nine PNG/TXT pairs plus `capture-ok.txt`.

## Reproducibility and package hashes

Two independent cleans and publishes were byte-identical:

```text
run_a_files=479
run_a_aggregate=44a5869f1f9e22d602399d8b2b0294fb9739d6da3644360123f22dd580f76577
run_b_files=479
run_b_aggregate=44a5869f1f9e22d602399d8b2b0294fb9739d6da3644360123f22dd580f76577
byte_identical=true
```

After captures and checksum files were added:

```text
file_count=500
package_aggregate=30ba5a559ea83553e757794ff4bb9519c8ffc4ef8e38162e14ee8c84f343868c
```

| File | SHA-256 |
|---|---|
| `CustomTrigger.exe` | `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346` |
| `CustomTrigger.dll` | `162d5b0664c4abd2f0d2715f9c6cf8cd98df7e930c450a119f0755c06f7f337f` |
| `PACKAGE-MANIFEST.sha256` | `becd4df3c0e008759b4113c6e99d5f769f669c349e525616b19ec0800b2cf199` |
| `SHA256SUMS.txt` | `01169c397eda6f898e463ce344874798378f49d8ec1e5bce2d8ebacb307161f7` |

rc12 remains byte-identical with aggregate
`3e5e2182756dc014b63eb65975d8cbdef7e1585f9c5cddd80093cb2d921bac22`.
The protected-package check also verified every older `dist` package,
`release-v1.1.0-M1`, `master`, `v1.0.0`, and `v1.1.0-M1`.

## Remaining Reviewer-only checks

- Live visual review at 125%, 150%, and 200% per-monitor DPI.
- Live keyboard focus-ring review while moving selection between collapsed,
  expanded, and nested cards.
- Live screen-reader verification that the overlay does not alter UIA peers.
- Live hover, pointer, modal-dim, and compositor review of the external frame.
