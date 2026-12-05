# CustomTrigger M1.5 rc9 verification

Candidate code: `43775b5ec8521a12290627795418eb4f73e7216d`

Evidence parent: `784211d74b33e593b328f1b55cbd612a31f5c2a2`

rc8 candidate: `1fd3ee6ccb39852cec656ebf8be4ee7524c8dbb9`

Package: `dist/CustomTrigger-m15-rc9`

## Root causes and remediation

| Item | Root cause | Fix | Deterministic evidence |
|---|---|---|---|
| A32/A36 exact rows | The 40-DIP header was measured inside the card's 1/2-DIP content borders, so those strokes were added to the outer frame. The trigger row had the same source and layout rounding pushed it to 40.8 DIP. | Card and trigger borders are non-layout overlays. Collapsed cards have no border layout cost, selected/error strokes are drawn above the frame, and the trigger row resolves to exactly 40 or 64 DIP. | Headless selected and unselected rows both measure 40 DIP; wrapped content measures 64 DIP; trigger row measures 40 DIP. |
| A35 indentation | The child-sequence group supplied 16 DIP, the child card supplied a second 16-DIP margin, and 12-DIP branch padding + a 2-DIP connector + 14-DIP content margin sat outside the child frame. Reviewer geometry at 125% was c1 left `79 px`, c2 left `141 px`, a `62 px = 49.6 DIP` step; deeper absolute positions extended through `96.8 DIP`. Designer ruling `17f264c` freezes the frame-to-frame value at 16 DIP. | Removed the duplicate card depth margin. The nested card now owns the 2-DIP connector and 3-DIP category bar. Expanded content spans the card chrome before applying the existing 12-DIP padding and 4-DIP group inset. A35 does not invent a new fixed absolute x position. | `RC9AuditTests` expands all five child levels and measures child outer-frame left minus parent title outer-frame left at every level; every value is exactly 16 DIP. |
| A38 hit targets | Parameter chips were themselves 20 DIP, mini icon buttons were 24 DIP, and trigger chips were 20 DIP. Their hit regions therefore equaled the small visuals. | Chips use transparent 32-DIP containers around 20-DIP visual chrome. Mini icon buttons use 32-DIP controls around 24-DIP chrome. Two 32-DIP targets share the existing 48-DIP action reserve with non-overlapping visual chrome. Row height is unchanged. | Headless tests assert 32-DIP chip and icon bounds, 20-DIP chip visuals, and 24-DIP icon chrome for the selected and unselected row contracts. |
| A45 depth five | `InsertFromPalette` called `DepthOfSequence` without the rule root, so every nested destination looked like depth 1. Other insertion checks added one after the sequence depth, preventing the fifth nested level from being inserted through the live/headless path. | Model calls now pass `Rule.Blocks`; destination depth is the sequence depth itself. Paste checks use destination depth plus subtree depth minus one. Selection reveal expands each ancestor in order, focuses and calls `BringIntoView`; the card's ScrollItem peer uses the same framework reveal. | Tests insert a block at depth index 5, validate the six-level chain, reject insertion below it, reveal `level_5` through the real card peer, and verify finite geometry. |
| Status depth | The status calculated the maximum depth of the whole rule instead of the current selection path. | `M15DesignSystem.LayerCount` resolves the current selected block and returns its one-based path depth, with 1 for no selection. | A selected `level_5` reports 6 layers; an empty/default path reports 1. |
| WarningTint | `WarningTintColor` was `#FEF3E2`, not the frozen value. | Set the single semantic color token and brush source to `#FDF3E4`; no duplicate override remains. | Headless resource lookup equals ARGB `#FFFDF3E4`; static scanning finds no `#FEF3E2`. |
| Post-move focus | A move into a collapsed container selected a child that had no realized card. Canvas rebuild then dropped focus. | Rebuild now schedules focus recovery. FocusSelected walks the selected block's ancestor path, expands it top-to-bottom, focuses the moved card, and reveals it. | The keyboard move test enters a collapsed container, verifies the model peer, drains layout, and finds the moved card realized with finite bounds and still selected. |
| Path fields | All block fields defaulted to single-line 32 DIP unless their call site opted into multiline. Path-bearing keys were among the omissions. | `path`, `workingDir`, `source`, and `destination` use the established wrapped multiline mode: 32 DIP minimum, 96 DIP maximum, top alignment, and automatic internal vertical scrolling. | A long path renders between 32 and 96 DIP with wrap, internal scroll, top alignment, and constant width. |
| Tooltip bounds | Plain string tooltips could measure at the full unwrapped string width, producing a multi-thousand-pixel offscreen popup. | Added a 360-DIP maximum tooltip style, wrapping text template, and screen-constrained mouse placement. | Headless style/resource assertions verify width, wrap template, and mouse placement; static checks verify all definitions. |

## Changed files

| File | Lines | Change |
|---|---:|---|
| `src/CustomTrigger/Editing/M15DesignSystem.cs` | 15-16, 44-55 | Hit-target/tooltip tokens and selected-path layer count. |
| `src/CustomTrigger/Editing/BlockEditorModel.cs` | 228, 341, 447-447, 715-716 | Correct root-aware sequence depth and fifth-level insertion/paste acceptance. |
| `src/CustomTrigger/RuleEditorWindow.xaml` | 111-132 | Non-layout trigger border and exact adaptive trigger frame. |
| `src/CustomTrigger/RuleEditorWindow.xaml.cs` | 1244-1404, 1444-1448, 1511-1548, 1674-1757, 1838-1938, 2314-2339, 2614, 3096-3129 | Exact rows, overlays, 16-DIP child frame, 32-DIP targets, depth reveal/focus, path fields, status depth. |
| `src/CustomTrigger/Themes/SemanticTokens.xaml` | 42, 152, 287-297, 375-417, 463-493 | Frozen warning token, tooltip clamp/wrap/placement, 32/24 icon target and 32/20 chip target templates. |
| `src/CustomTrigger/UI/AdaptiveChipPanel.cs` | 13-15, 82, 118-124 | Two-row 64-DIP layout with 32-DIP target slots. |
| `tests/CustomTrigger.Tests/RC9AuditTests.cs` | 26-231 | RC9 geometry, A35 frame measurement, depth-five insertion/ScrollItem/focus, fields, hit targets, tooltip, token. |
| `tests/CustomTrigger.Tests/Program.cs` | 100-102 | Registers all RC9 checks in the full headless suite. |
| `scripts/clean-rc9-build.ps1` | all | Repository-bounded rc9 clean. |
| `scripts/verify-rc9-static.ps1` | all | Static rc9 source, XML/XAML, token, and script contracts. |
| `scripts/verify-rc9-package.ps1` | all | rc9 captures, manifests, hashes, protected packages, and branch metadata. |
| `BUILD-RELEASE.md` | rc9 section | Reproducible rc9 clean-publish procedure. |

## Verification results

- Release build: 0 warnings, 0 errors.
- Full allowed headless/unit/DLL suite: 86 passed, 0 failed, one foreground smoke deferred.
- Static rc9 checks: PASS; every XAML/XML document parsed.
- Drag verifier static AST/selector check: PASS; candidate started, input sent, and windows opened are all false.
- Eight PNG/TXT captures are `RenderTargetBitmap` offscreen renders at 96 DPI and embed candidate `43775b5ec852`.
- Packaged capture audit: 8 images, zero stray insertion lines.
- Protected rc8 and all earlier packages match their recorded aggregates. The rc8 aggregate is `5daa2a244037e7e63ca0fc78cd68fbb0fc32d328318b4add126173642859cf9e`.
- No CustomTrigger process remained after verification.

Evidence:

- `evidence/rc9-build-headless-verification.txt`
- `evidence/rc9-static-verification.txt`
- `evidence/rc9-drag-staticcheck.txt`
- `evidence/rc9-reproducibility.txt`
- `evidence/rc9-final-clean-publish.txt`
- `evidence/rc9-packaged-capture-verification.txt`
- `evidence/rc9-package-verification.txt`

## Reproducible package

Two independent clean publishes were byte-identical: 479 raw files, aggregate
`9610114bd368744089f632045cd9bcf88b7501f9f326db9f43b77fbb6d7cd8a0`,
manifest differences 0. The final clean authorized publish has the same raw
aggregate.

Final package aggregate (498 files including captures and checksums):
`32fb5e9b5ed2f02a0fba731fb7411d7f00cdf8fbc5c86f10e49f15c95556e74f`

| File | SHA-256 |
|---|---|
| `CustomTrigger.exe` | `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346` |
| `CustomTrigger.dll` | `7cbbed8f5eae390fea26923465819e9adb905723ba38198fdabaa2910a1a97db` |
| `PACKAGE-MANIFEST.sha256` | `aa5a0d46faccd54b7dad211e214416e1f6ef481b75124c91a406b84e0cee3df8` |
| `SHA256SUMS.txt` | `0f603602a491961a1765f089a9bb03f66e1ba51df4533b4fd266ffbbb224ead8` |

## Foreground-only checks not run

The task prohibited shown windows and input. Live popup composition against a
physical monitor, real pointer hit-testing at 125%/200%, native UIA bounding
rectangles at those scale factors, and screen-reader speech remain independent
foreground checks. The headless suite instead exercises offscreen WPF
measure/arrange, AutomationPeers, Scroller reveal, styles, and resource values.
