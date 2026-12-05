# CustomTrigger M1.5 rc11 verification

Candidate code: `ca794e54e1165152b5c27478b8502b142542b34a`

Candidate parent: `c8f351788f7aa26860be79d57cf0e99b3287e42a`

Package: `dist/CustomTrigger-m15-rc11`

rc10 remains `dist/CustomTrigger-m15-rc10` with aggregate
`aed1853bd1970131d9504fbe7354a6143721b540e83bba9db06ef9af5b26986a`.

## Root causes and remediation

### A46 native UIA

The observed rc10 native tree, not the XAML or a directly constructed
AutomationPeer, was authoritative:

```text
A46 r_100: type=ControlType.DataItem invoke=no scrollItem=no rect=741.0,7,180.0 418.0x183.0
A46 focus start=|ControlType.Window
A46 after End focus=|ControlType.Window
A46 ScrollIntoView fail: Unsupported Pattern.
```

The custom `ScrollableCard` peer was correct in isolation, but the generic
`ItemsControl` item producer inserted an `ItemAutomationPeer` around every
realized card. Native UIA therefore exposed the synthetic
`ItemsControlItem` / `DataItem`, which has no Invoke or ScrollItem provider and
does not route focus or Enter to the card.

rc11 replaces that producer with the existing measured `RuleCardGrid`. The grid
has an explicit UIA `List` peer whose children are the actual
`ScrollableCardAutomationPeer` instances. Cards remain the realized, stable
`RuleCard.<id>` elements. The main window owns key-down and key-up routing before
the outer scroller, performs finite manual visibility positioning, and repairs
the native `ScrollableCard -> MainWindow` focus handoff during keyboard
navigation. UIA Invoke schedules editor opening without blocking the provider
call on a modal window.

The pack/test regression walks the production `RulesItems` peer, requires one
direct `ListItem` child per rule, and requires Invoke and ScrollItem on the
100th child. It also exercises Down at the final row so the rc10 DataItem or
Window fallback cannot pass.

### Editor-open regression (`OpenEditor`)

The rc10 pointer hit target itself was intact: the native verifier opened the
editor from the card center and from inward top-left and bottom-right points.
The failing path was UIA focus and keyboard activation. The rc10 transcript
shows focus on `DataItem`, class `ItemsControlItem`, with an offscreen
`0,0,334x146` rectangle; `SetFocus` followed by Enter timed out waiting for the
editor. The synthetic wrapper had captured focus, so `RuleCard.<id>` never
received Enter even though the whole-card visual surface remained clickable.

rc11 exposes the real focusable card directly, explicitly owns the complete
rule-card key route, retains or restores the finite card target after scroll
layout, and retains the established transparent whole-card hit surface. The
pointer probes and SetFocus+Enter now open the editor.

## Changed files and lines

| File | Lines | Change |
|---|---:|---|
| `src/CustomTrigger/MainWindow.xaml` | 69-71, 196-200 | Stops outer-scroller direction navigation from taking keys; replaces `ItemsControl` with the direct `RuleCardGrid` host while retaining `RulesItems` and the frozen layout/gaps. |
| `src/CustomTrigger/MainWindow.xaml.cs` | 31-35, 57-58, 76-88, 344-357, 381-438, 471-519 | Direct card children; production peer access; async Invoke; finite visibility and focus restoration; window-level key-down/key-up ownership; End/arrow/Enter routing. |
| `src/CustomTrigger/UI/RuleCardGrid.cs` | 49-50, 122-144 | Explicit UIA List peer and direct card peer children; no generated item wrapper. |
| `tests/CustomTrigger.Tests/RC11AuditTests.cs` | 13-66 | Production peer regression: 100 direct ListItems, Invoke, ScrollItem, stable ID, focus request, and final-row Down ownership. |
| `tests/CustomTrigger.Tests/Program.cs` | 106 | Registers the RC11 regression. |
| `tools/verify-rc11-uia.ps1` | all | Repeatable native 100-rule UIA probe for ControlType, patterns, identity, finite geometry, ScrollIntoView, SetFocus, End, and four arrows. |
| `scripts/clean-rc11-build.ps1` | all | Repository-bounded clean build controls. |
| `scripts/verify-rc11-repro.ps1` | all | Two independent clean publishes and byte comparison. |
| `scripts/verify-rc11-static.ps1` | all | Static source, stable-ID, script, and XML/XAML gate. |
| `scripts/verify-rc11-package.ps1` | all | Capture, manifest, checksum, forbidden-content, and protected-package gate. |
| `BUILD-RELEASE.md` | 471-510 | Exact rc11 Release/publish controls and authorized output. |

Stable identifiers remain `Main.Search`, `RulesItems`, `RuleCard.<id>`,
`Block.<id>`, `Block.<id>.Grip`, and the established `Editor.*` IDs. No visual
token, card chrome, spacing, or feature outside the two regressions changed.

## Actual native UIA evidence

Package EXE SHA-256:
`64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346`.

Verbatim values from `evidence/rc11-native-uia.txt`:

```text
ASSERT PASS: RulesItems is a UIA List
r_100 initial: type=ControlType.ListItem; invoke=supported; scrollItem=supported; id='RuleCard.r_100'; class='ScrollableCard'; focusable=True; focused=False; offscreen=False; rect=x=741.0,y=7,180.0,w=418.0,h=183.0
r_100 after ScrollIntoView: type=ControlType.ListItem; invoke=supported; scrollItem=supported; id='RuleCard.r_100'; class='ScrollableCard'; focusable=True; focused=False; offscreen=False; rect=x=741.0,y=833.0,w=418.0,h=183.0
focus after SetFocus: id='RuleCard.r_001'; type=ControlType.ListItem
focus after End: id='RuleCard.r_100'; type=ControlType.ListItem
direction: Left -> 'RuleCard.r_099' (ControlType.ListItem)
direction: Right -> 'RuleCard.r_100' (ControlType.ListItem)
direction: Up -> 'RuleCard.r_097' (ControlType.ListItem)
direction: Down -> 'RuleCard.r_100' (ControlType.ListItem)
```

The final rectangle is finite and nonzero both before and after
ScrollIntoView, and ScrollIntoView leaves the last card on-screen. The probe
closes the owned CustomTrigger process in its `finally` block.

## Editor and hit-region evidence

rc10 failure evidence is preserved verbatim in
`evidence/rc11-rc10-editor-failure.txt`:

```text
D-M15-03 keyboard focus target: type=ControlType.DataItem; automation_id='RuleCard.r_long'; class='ItemsControlItem'; offscreen=True; rect=x=0.0,y=0.0,w=334.0,h=146.0
D-M15-03 SetFocus+Enter editor (timeout 30s); FAIL
RESULT: FAIL; D-M15-03=FAIL
```

The packaged rc11 result in `evidence/rc11-foreground-editor.txt` is:

```text
D-M15-03 center click: PASS
D-M15-03 top-left click: PASS; offset_dip=(50.0,40.0)
D-M15-03 bottom-right click: PASS; offset_dip=(12.0,12.0)
D-M15-03 keyboard focus target: type=ControlType.ListItem; automation_id='RuleCard.r_long'; class='ScrollableCard'
D-M15-03 SetFocus+Enter: PASS
D-M15-03: PASS; positions=4
```

Center, inward top-left (left and top regions), inward bottom-right (right and
bottom regions), and SetFocus+Enter therefore reach the editor. The verifier
closes the editor after every activation and closes the owned app at the end.

## Commands and results

| Gate | Command | Result |
|---|---|---|
| Release | `dotnet build CustomTrigger.slnx -c Release` after `clean-rc11-build.ps1` | PASS, 0 warnings, 0 errors |
| Headless/unit/DLL | `dotnet run --project tests\\CustomTrigger.Tests\\CustomTrigger.Tests.csproj -c Release --no-build -- --headless` | PASS, 90 passed, 0 failed, 1 foreground test deferred |
| Native UIA | `tools\\verify-rc11-uia.ps1` against packaged EXE | PASS |
| Editor | `tools\\verify-drag.ps1 -OnlyCheck D-M15-03` against packaged EXE | PASS, 4 positions |
| Static | `scripts\\verify-rc11-static.ps1` | PASS, see `evidence/rc11-static-verification.txt` |
| Drag static | `tools\\verify-drag.ps1 -StaticCheck` | PASS, 5 selectors; no candidate process, input, or window |
| Capture audit | Tests `--verify-rc8-captures` over packaged captures | PASS, 8 PNGs, zero stray insertion lines |
| Manifest/protected | `scripts\\verify-rc11-package.ps1 -BuildCommit ca794e5...` | PASS; checksums and all protected packages match |

Canonical transcripts:

- `evidence/rc11-build-headless-verification.txt`
- `evidence/rc11-native-uia.txt`
- `evidence/rc11-rc10-editor-failure.txt`
- `evidence/rc11-foreground-editor.txt`
- `evidence/rc11-static-verification.txt`
- `evidence/rc11-drag-staticcheck.txt`
- `evidence/rc11-reproducibility.txt`
- `evidence/rc11-final-clean-publish.txt`
- `evidence/rc11-packaged-capture-verification.txt`
- `evidence/rc11-package-verification.txt`

No CustomTrigger process remains after the foreground runs.

## Eight offscreen captures

Mode: `offscreen-render-target-bitmap`, build commit
`ca794e54e1165152b5c27478b8502b142542b34a`.

| Capture | SHA-256 |
|---|---|
| `01-main.png` | `76295d7eb5647d0423eb3493787cfc2d5531c4c331b4da472128a01f990f3ed1` |
| `02-empty.png` | `a298f1b4734e0ad82c785c96c3a94c9efa5241a78eb7064012cd6314aef56b46` |
| `03-editor-collapsed.png` | `9ee22f0d6e85a722393a6632c1786cc347cc0eb86f6571cfe27f60c320b1b63e` |
| `04-editor-expanded.png` | `0079631f9c9084e56256967ee6f51669be2433f7d2498824f6786940673da3cf` |
| `05-plus-panel.png` | `2769fcb90e346c7cbaa63340b13c755e3c23be79166e114ad8d8619028fc4572` |
| `06-history.png` | `41f4cae959fda3e833faf1dcf1ecc3453303276455f729b137d5dff23d48fe8e` |
| `07-dialog.png` | `46d3566b65f6d59364f65fe9ccddca6ab7a9aca5630366fab94e8cc3f75e9051` |
| `08-toast.png` | `4cd6c1f21f0ed00ea6a5b719aab672bde01911d40363f717fe4a74ce920505a2` |

The package contains all eight PNG/TXT pairs under `captures/`.

## Reproducibility and package hashes

Two independent cleans and publishes were byte-identical:

```text
run_a_files=479
run_a_aggregate=229888edb6ad0b0d5a33d63f8114178ce572fd5b620c46bb4786b1ca14db4b19
run_b_files=479
run_b_aggregate=229888edb6ad0b0d5a33d63f8114178ce572fd5b620c46bb4786b1ca14db4b19
byte_identical=true
```

The final clean authorized publish has the same raw file aggregate. After
captures and checksum files were added:

```text
file_count=498
package_aggregate=336944cae48ec5c18ca8905dc583b8ad9052aca19dd908fd174c3e5c2dd8caa9
```

| File | SHA-256 |
|---|---|
| `CustomTrigger.exe` | `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346` |
| `CustomTrigger.dll` | `f8fe1194dcefdf90d324597908b4ff454839db2bed4e1cfafa46efd6b13aa9af` |
| `PACKAGE-MANIFEST.sha256` | `042708e95f8431bdd94672a42d2e825b330ac8597ad15cd290d781f3378a1f66` |
| `SHA256SUMS.txt` | `6a74e8c093678765f8a0535238a905a17ee1bba9219d1f02b98b21ec2c8c29a0` |

## Remaining Reviewer-only checks

- Screen-reader announcements and speech after arrow/End/Enter navigation.
- Independent focus-ring modality review in a normal interactive session.
- 125% and 200% live per-monitor DPI visual confirmation.
- Live popup, tooltip, and compositor behavior outside deterministic captures.
- Final visual review that the frozen design remains unchanged.
