# CustomTrigger M1.5 rc12 verification

Candidate code: `4322d91566e089bd540e13734d82bee41143bc65`

Candidate parent: `4ba00eae8f4dbc0118e1d924edc644e4393a51f2`

Package: `dist/CustomTrigger-m15-rc12`

Post-build evidence: this commit

## Root cause and remediation

`AdaptiveChipPanel.EnableOverflowIndicator()` inserted the `+N` border before
the block title. The panel then treated `InternalChildren[0]` as the title, so
the hidden 32-DIP hit target plus the 10-DIP title-to-chip gap became a 42-DIP
name offset. rc9 did not have the overflow child, which explains the exact
rc9-to-rc11 difference.

rc12 resolves the title by identity, excluding the overflow indicator, and
excludes both the title and indicator when enumerating ordinary chips. The `+N`
layout remains after the placed chips on the second row. It therefore uses the
existing right-side overflow region without becoming child zero or consuming
the title, name-start, or first-row chip origin. The 40/64 row-height rule,
638-DIP chip capacity, 240-DIP chip maximum, second-row origin, and A32 wrap
decisions are unchanged.

## Changed files and lines

| File | Lines | Change |
|---|---:|---|
| `src/CustomTrigger/UI/AdaptiveChipPanel.cs` | 28, 86, 113, 128, 285-289 | Resolve the title by identity; exclude the title and overflow indicator from ordinary chips. |
| `tests/CustomTrigger.Tests/RC12AuditTests.cs` | 17-139 | Frozen 900x600 headless WPF regression for ordinary and `+N` states. |
| `tests/CustomTrigger.Tests/Program.cs` | 107 | Register the rc12 regression. |
| `scripts/clean-rc12-build.ps1` | all | Repository-bounded rc12 clean build control. |
| `scripts/verify-rc12-repro.ps1` | all | Two independent clean publishes and byte comparison. |
| `scripts/verify-rc12-static.ps1` | all | Source-scope, layout-contract, protected-ref, and XML/XAML gate. |
| `scripts/verify-rc12-package.ps1` | all | Capture, manifest, checksum, forbidden-content, and protected-package gate. |
| `BUILD-RELEASE.md` | 471-508 | Exact rc12 Release and publish controls. |

Only `AdaptiveChipPanel.cs` changed under `src/`. No UIA, focus, editor,
keyboard, drag, visual-token, or design behavior outside D-M15-04 changed.

## Headless layout proof

The regression first ran unchanged on candidate parent rc11 and failed:

```text
FAIL  RC12 D-M15-04 overflow title-slot isolation
Expected '4', got '6'
```

That count exposed the rc11 behavior: the title was being enumerated as a
sixth ordinary chip. The preserved transcript is
`evidence/rc12-rc11-regression-failure.txt`.

The passing rc12 regression uses a real 900x600 `RuleEditorWindow`, then lays
out equivalent non-overflow and `+N` panels in WPF at the actual 900-width
editor slot. It uses arranged `ActualWidth`, `ActualHeight`, and translated
bounds rather than values inferred from XAML:

```text
frozen 900 editor: panel-width=745.0 DIP;
name-start=0.0/0.0 DIP;
row-height=40/64;
+N=408.0,32.0 32.0x32.0 DIP
```

The test asserts equal title position and size, equal bounds for the five chips
common to both states, a visible nonzero `+N`, right-half placement on the
second row, containment inside the panel, and no intersection with the title
or any visible chip surface.

## Capture before/after geometry

`03-editor-collapsed.png` is rendered at 96 DPI, so image x pixels are DIP. A
fixed crop at `(125,238)`, size `220x62`, was inspected for rc9, rc11, and rc12.
The first dark block-name pixel was:

| Build | Name x | Difference from rc9 |
|---|---:|---:|
| rc9 | 184 | 0 |
| rc11 | 226 | +42 |
| rc12 | 184 | 0 |

The before/after visual is `evidence/rc12-d-m15-04-crops.png` with SHA-256
`108cde89c3db5657e2b9d8ad715b790b5b2bff292748f16a2a37d95b4124a40f`.
The visual review confirms the rc12 icon-to-name gap matches rc9 while the
three short chips retain the rc11 A32 40-DIP row.

The dedicated fresh overflow fixture is `evidence/rc12-overflow-capture.png`
SHA-256 `f08751d638fe3a141f010548f4c9655754ea712935af6aa89974f99c383cb9df`.
It visibly shows `+5` at the right end of the second row, with the title and
first-row chips unchanged from the non-overflow row.

## Commands and results

| Gate | Command | Result |
|---|---|---|
| Release | `scripts\\clean-rc12-build.ps1`; `dotnet build CustomTrigger.slnx -c Release` | PASS, 0 warnings, 0 errors |
| Full headless/unit/DLL | `dotnet run --project tests\\CustomTrigger.Tests\\CustomTrigger.Tests.csproj -c Release --no-build -- --headless` | PASS, 91 passed, 0 failed, 1 foreground test deferred |
| Native UIA | `tools\\verify-rc11-uia.ps1 -ExePath dist\\CustomTrigger-m15-rc12\\CustomTrigger.exe` | PASS, List/ListItem, Invoke, ScrollItem, focus, End, four arrows |
| Editor activation | `tools\\verify-drag.ps1 -OnlyCheck D-M15-03` | PASS, 4 activation positions |
| Static | `scripts\\verify-rc12-static.ps1` | PASS |
| Drag StaticCheck | `tools\\verify-drag.ps1 -StaticCheck` | PASS, 5 selectors; no app, input, or window |
| Capture audit | Tests `--verify-rc8-captures` on packaged captures | PASS, 8 PNGs, zero stray insertion lines |
| Reproducibility | `scripts\\verify-rc12-repro.ps1` | PASS, independent publishes byte-identical |
| Manifest/protected | `scripts\\verify-rc12-package.ps1 -BuildCommit 4322d91...` | PASS; rc11 and all earlier packages unchanged |

Canonical transcripts:

- `evidence/rc12-release-build.txt`
- `evidence/rc12-headless-final.txt`
- `evidence/rc12-native-uia.txt`
- `evidence/rc12-foreground-editor.txt`
- `evidence/rc12-static-verification.txt`
- `evidence/rc12-drag-staticcheck.txt`
- `evidence/rc12-packaged-capture-verification.txt`
- `evidence/rc12-reproducibility.txt`
- `evidence/rc12-final-clean-publish.txt`
- `evidence/rc12-package-verification.txt`

## Eight fresh offscreen captures

Mode: `offscreen-render-target-bitmap`, build commit
`4322d91566e089bd540e13734d82bee41143bc65`.

| Capture | SHA-256 |
|---|---|
| `01-main.png` | `76295d7eb5647d0423eb3493787cfc2d5531c4c331b4da472128a01f990f3ed1` |
| `02-empty.png` | `a298f1b4734e0ad82c785c96c3a94c9efa5241a78eb7064012cd6314aef56b46` |
| `03-editor-collapsed.png` | `cac461fa8dd965049300cbf7c4c9737c0cd5561dd4872faada37370ad22274b9` |
| `04-editor-expanded.png` | `8c8cdb76914022a301e37290ea12577c769786b4bed978a621d269bcd0849988` |
| `05-plus-panel.png` | `5cc6f24d2a580ecc35ecb60f4b886cede2fd7040a664cff458b41701528d5e1f` |
| `06-history.png` | `41f4cae959fda3e833faf1dcf1ecc3453303276455f729b137d5dff23d48fe8e` |
| `07-dialog.png` | `46d3566b65f6d59364f65fe9ccddca6ab7a9aca5630366fab94e8cc3f75e9051` |
| `08-toast.png` | `d03e05b1055ff550c0b08598ed3e964dbcd6f9ed82e8009905521c00ab43790d` |

The package contains all eight PNG/TXT pairs under `captures/`.

## Reproducibility and package hashes

Two independent cleans and publishes were byte-identical:

```text
run_a_files=479
run_a_aggregate=e323792b3ca563ed04cc857719a6afb7d188eba332f831dbbbb5f67c8009a071
run_b_files=479
run_b_aggregate=e323792b3ca563ed04cc857719a6afb7d188eba332f831dbbbb5f67c8009a071
byte_identical=true
```

The final clean authorized publish has the same raw file aggregate. After
captures and checksum files were added:

```text
file_count=498
package_aggregate=3e5e2182756dc014b63eb65975d8cbdef7e1585f9c5cddd80093cb2d921bac22
```

| File | SHA-256 |
|---|---|
| `CustomTrigger.exe` | `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346` |
| `CustomTrigger.dll` | `980df5d68699f9ee648118567f3ae05d6fc3abea6647a4d82919845de48efb72` |
| `PACKAGE-MANIFEST.sha256` | `d383b3617d1cc95e5d587eb4894bf8f720e5bae90e3d4e61311e70aba00fc54b` |
| `SHA256SUMS.txt` | `cde6d07576d9f89782590555fa05a3b1a3e303a7d56f5aa8a6725667a9d45b69` |

rc11 remains byte-identical with aggregate
`336944cae48ec5c18ca8905dc583b8ad9052aca19dd908fd174c3e5c2dd8caa9`.
The protected-package gate also checked every older `dist` package,
`release-v1.1.0-M1`, master, `v1.0.0`, and `v1.1.0-M1`.

## Remaining Reviewer-only checks

- Live visual review at 125% and 200% per-monitor DPI.
- Screen-reader speech for the updated overflow label in a real assistive session.
- Live focus-ring and pointer-cursor modality review.
- Live tooltip, popup, and compositor review.
- Final visual review that the frozen design remains unchanged outside D-M15-04.
