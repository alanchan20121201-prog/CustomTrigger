# CustomTrigger M1.5 rc10 verification

Candidate code: `1d97840b56fc0a09cb683c3c21e13d833ca9e0c3`

Evidence parent: `075eaf9289e750b15d6590fd9201218cf5f6484d`

rc9 candidate: `43775b5ec8521a12290627795418eb4f73e7216d`

Package: `dist/CustomTrigger-m15-rc10`

## Root causes and remediation

| Item | Root cause | Fix | Deterministic evidence |
|---|---|---|---|
| A45 focus | A block card was a focusable `Border`, but selection was routed through the general `Changed` event. Selecting the focused block rebuilt the entire canvas and replaced the card during its own focus event. A stale selection could then make Ctrl+Arrow target a different block. | Realized cards are now focusable `ContentControl` list-item peers. Selection has a separate event that updates styles/state without rebuilding the realized card tree. Focus requests synchronize the model, and keyboard moves re-check the focused card before moving. | The fifth-level card reports ListItem, Invoke, ScrollItem, and keyboard focusability; peer `SetFocus` selects `level_5` without increasing canvas rebuild count. The `m1` peer path enters and exits `c1`, remains selected, and keeps a finite realized focus target. |
| A46 rule cards | Main-window cards used a generic `Border` peer, so the native tree exposed only a data item and rejected Invoke/ScrollItem. A final rule outside the offscreen viewport also had no usable peer rectangle. | `ScrollableCard` now has a real list-item AutomationPeer with stable AutomationId/name, Invoke and ScrollItem, explicit SetFocus, and finite offscreen geometry. Rule-card navigation is centralized for Left/Right/Up/Down/Home/End/Enter. | A 100-rule headless window realizes all 100 cards. The last peer is `RuleCard.rule_099`, exposes both patterns, ScrollIntoView leaves finite nonzero bounds, and End routes to index 99. Enter and Invoke open the final rule through the editor factory. |
| A32 row threshold | The adaptive chip panel wrapped after a fixed count of two chips instead of measuring the actual chip line, and it had no visible overflow indicator. | The first line now accepts any number of measured chips up to **638 DIP**. A measured total over 638 wraps to 64 DIP; if both lines cannot hold the measured chips, the second line retains `+N` at 64 DIP. Designer ruling `26d2c87` is included verbatim in `VISUAL-DESIGN.md`. | At 900 px, three short Notification chips stay at exactly 40 DIP. Three 220-DIP chips wrap to 64. Ten 200-DIP chips remain 64 and show a visible `+N`. |

## Changed files and lines

| File | Lines | Change |
|---|---:|---|
| `src/CustomTrigger/Editing/BlockEditorModel.cs` | 87, 120-174 | Adds selection-only notification; `Select`, `ToggleAndSelect`, and `ExpandAndSelect` no longer rebuild layout. |
| `src/CustomTrigger/Editing/M15DesignSystem.cs` | 15 | Adds the frozen 638-DIP chip line capacity. |
| `src/CustomTrigger/UI/AdaptiveChipPanel.cs` | 16-321 | Width-based first/second-line layout, measured overflow, `+N`, hidden overflow retention, finite arrangement. |
| `src/CustomTrigger/UI/ScrollableCard.cs` | 16-138 | ContentControl card, ListItem peer, Invoke/ScrollItem, SetFocus, stable metadata, finite offscreen bounds. |
| `src/CustomTrigger/Themes/SemanticTokens.xaml` | 263-289 | Border-equivalent `ScrollableCard` control template preserving the established card chrome. |
| `src/CustomTrigger/RuleEditorWindow.xaml.cs` | 103-105, 140, 233-238, 1541-1545, 1630, 1828, 3007-3024 | Selection-only updates, explicit block focus target, `+N` setup, pointer focus, focused-block synchronization. |
| `src/CustomTrigger/MainWindow.xaml.cs` | 51, 182, 347-396 | Requested card focus and deterministic grid keyboard/End/Enter routing. |
| `tests/CustomTrigger.Tests/RC10AuditTests.cs` | 18-224 | A32 three-width cases, five-level peer focus, container entry/exit, 100-rule peer/ScrollItem/End/Enter tests. |
| `tests/CustomTrigger.Tests/Program.cs` | 103-105 | Registers all RC10 checks in the headless suite. |
| `tests/CustomTrigger.Tests/RC5AuditTests.cs` | 196-207 | Updates the prior count-based expectation to the finalized width-based 40-DIP contract. |
| `tests/CustomTrigger.Tests/RC9AuditTests.cs` | 84 | Updates the short-chip Notification expectation to 40 DIP. |
| `VISUAL-DESIGN.md` | 604, 621-626 | Includes Designer ruling `26d2c87` and the exact 638-DIP calculation. |
| `scripts/clean-rc10-build.ps1`, `scripts/verify-rc10-static.ps1`, `scripts/verify-rc10-package.ps1`, `BUILD-RELEASE.md` | all / rc10 section | Repository-bounded clean, static gate, package gate, and reproducible publish procedure. |

Stable IDs remain unchanged: `Block.<id>`, `Block.<id>.Grip`,
`Editor.Sequence.*`, `RuleCard.<id>`, editor action IDs, and `Main.Search`.
The existing drag verifier failure tree still dumps bounded AutomationId,
control type, name, and geometry for Reviewer.

## Verification results

- Clean Release build: 0 warnings, 0 errors.
- Full allowed headless/unit/DLL suite: **89 passed, 0 failed, 1 foreground test deferred**.
- RC10 static gate: PASS; source contracts, stable IDs, XML/XAML parsing, and no-window test source all verified.
- `tools/verify-drag.ps1 -StaticCheck`: PASS; selectors 5; `candidate_started=False`, `input_sent=False`, `windows_opened=False`.
- V-002, V-003, V-004, and V-010 remain covered by the existing drag verifier and peer selectors. No product structure was changed for those checks.
- Eight PNG/TXT captures were generated by `RenderTargetBitmap` at 96 DPI with candidate `1d97840b56fc0a09cb683c3c21e13d833ca9e0c3`.
- Packaged capture audit: 8 images, zero stray insertion lines.
- Protected rc9 and every earlier package match their recorded aggregates; rc9 remains `32fb5e9b5ed2f02a0fba731fb7411d7f00cdf8fbc5c86f10e49f15c95556e74f`.

Evidence:

- `evidence/rc10-build-headless-verification.txt`
- `evidence/rc10-static-verification.txt`
- `evidence/rc10-drag-staticcheck.txt`
- `evidence/rc10-reproducibility.txt`
- `evidence/rc10-final-clean-publish.txt`
- `evidence/rc10-packaged-capture-verification.txt`
- `evidence/rc10-package-verification.txt`

## Reproducible package

Two independent clean publishes into temporary directories outside `dist`
were byte-identical: 479 raw files, aggregate
`16e70d31b2843c14b0e5ab618007526534cea6ddb55608bfff9e0d7b00b6ddc3`.
The final clean authorized publish has the same raw file aggregate.

Final package aggregate (498 files including captures and checksums):
`aed1853bd1970131d9504fbe7354a6143721b540e83bba9db06ef9af5b26986a`

| File | SHA-256 |
|---|---|
| `CustomTrigger.exe` | `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346` |
| `CustomTrigger.dll` | `46a3ca24f9c32a3d2bf68bd8d118ea9bc95cce003529b2c914fc254ac0b9b7b4` |
| `PACKAGE-MANIFEST.sha256` | `01bda7921db093db814cbf70b4071838d6dec129a409e7a99eb700c8a76c54f0` |
| `SHA256SUMS.txt` | `ad6cfdaadc152b6d11858c6a140a976fb698bcd467104f9655d33b0d4e481059` |

## Remaining foreground-only checks

The task prohibited shown windows and synthetic input. Native UIA SetFocus
against the compositor, real Ctrl+Arrow and End keystrokes, screen-reader
speech, native bounding rectangles and ScrollIntoView at 125%/200% scaling,
physical focus-ring modality, and live popup composition remain independent
foreground checks. The deterministic suite instead exercises AutomationPeers,
offscreen measure/arrange, selection events, keyboard routing, and finite card
geometry without showing WPF UI or sending input.
