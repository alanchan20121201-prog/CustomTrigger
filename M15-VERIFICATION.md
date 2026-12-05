# CustomTrigger M1.5 rc3 implementation and verification

Date: 2026-12-06
Branch: `v1.1-dev`
Starting verifier head: `b06d00d870ba459244f6532c3fa2ad9d287bfeca`
Frozen design baseline: `a88cf67f6cfff098a1a1901076fd80294a70601e`

## Frozen design resolution

`DESIGN.md` v1.10, `VISUAL-DESIGN.md` v1.6,
`mockups/MOCKUP-WPF-MAPPING.md`, and `mockups/RC3-AUDIT.md` were copied
byte-for-byte from `a88cf67`. The working blobs match the frozen commit.

The earlier rule-name conflict was resolved by Tech Lead ruling and design
commit `15ee9b6`: rule names are always single-line with character ellipsis and
a full-text tooltip in main cards, history rows, the editor toolbar, and block
names. Only a card description that is not the rule name may use up to two
lines. `a88cf67` carries the same rule forward as v1.5/v1.6 and adds A47-A57.

No prebuilt rules, sample data, logs, settings, fonts, or user data were added
to the application.

## Five-stage implementation

| Stage | Scope | Release evidence | Result |
|---|---|---|---|
| 1 | `VISUAL-DESIGN` v1.6 typography, six-family system fallback, 12 semantic text tokens, line-width/truncation rules, muted/success colors, 64/56 numeric columns | `dotnet build CustomTrigger.slnx -c Release` | Pass, 0 warnings, 0 errors |
| 2 | A32-A38 adaptive trigger/block rows, 40/64px bounds, 48px two-line indent and action reserve, bounded fields/parameters, internal scrolling, drag-height freeze | Release build | Pass, 0 warnings, 0 errors |
| 3 | A04 disabled add-block guidance, 45% disabled affordance, no focus/click, disabled tooltip, persistent hint and UIA explanation, no toast | Release build | Pass, 0 warnings, 0 errors |
| 4 | V-006/A44-A45 keyboard movement, hierarchy validation, one undo entry, dirty state, visible/UIA reasons, field/chip/button key ownership | Release build | Pass, 0 warnings, 0 errors |
| 5 | A46 non-virtualized 100-rule/100-block lists, real WPF `ScrollItemPattern`, card/search/editor keyboard navigation, graph navigation, stable grip AutomationIds | Release build | Pass, 0 warnings, 0 errors |

After the frozen design advanced to v1.6/v1.10, A47-A57 were added and the full
solution was again built in Release with 0 warnings and 0 errors.

## Implemented contracts

### A32-A43: adaptive layout and typography

- Collapsed rows use `MinHeight=40`, `MaxHeight=64`, and only snap to 40 or 64.
- Chips wrap once at a 48px name-aligned second-line indent. The right action
  region reserves 48px; hover changes visibility/opacity only.
- Containers and trigger rows use the same adaptive header path.
- Multiline fields are 32-96px with wrapping and vertical internal scrolling.
  Parameter regions cap at 360px and non-container blocks cap at 424px.
- Drag start freezes every realized row at its actual height; drop/cancel rebuild
  restores automatic height. No height animation is used.
- The fallback chain is exactly: `Segoe UI Variable Text` -> `Segoe UI` ->
  `Microsoft JhengHei UI` -> `Microsoft JhengHei` -> `Microsoft YaHei UI` ->
  `Microsoft YaHei`.
- Twelve semantic typography styles cover display, heading, window, rule,
  body-strong, body, secondary, caption, pill, chip, label, and mono roles.
- `TextMuted=#68707E` and `Success=#0F7A52` are shared tokens.
- Rule names are single-line ellipsis with full tooltips. Descriptions and
  wrapping paragraphs continue to wrap within their frozen line widths.
- History time and duration columns are right-aligned at 64px and 56px.
- No source or packaged font files are allowed; both the DLL suite and static
  verifier reject `.ttf/.otf/.ttc/.woff/.woff2`.

### A04: no-trigger add guidance

The constructed “＋ 加入積木” row remains present with the frozen 45% disabled
visual. It is not focusable or a tab stop, cannot open the panel, shows its
reason while disabled, and exposes the same reason through UIA HelpText. The
persistent trigger hint stays visible. Clicking cannot emit a toast or mutate
the rule.

### A44-A45: keyboard ordering

- Alt+Up/Down moves one sibling, carries a container subtree, leaves focus on
  the moved block, and does not wrap at either boundary.
- Ctrl+Down moves a block adjacent to a container into that container’s
  primary body tail, matching the A45 “container-behind block” case.
- Ctrl+Up moves a child after its parent container.
- Depth above five, lock/power into a container, invalid skip placement, and
  missing adjacent containers are rejected with readable reasons.
- One successful key press creates one undo snapshot. The existing model change
  path marks the editor unsaved.
- Status/validation text is a live region and the block automation peer raises
  an `ActionCompleted` notification containing the new position or reason.
- Key handling exits before movement when focus is in a TextBox, ComboBox, or
  Button, so fields, chips, and buttons retain their normal keys.

### A46: non-virtualized reachability

- Main rule cards and editor blocks explicitly set
  `VirtualizingPanel.IsVirtualizing=False` within the 100-item cap.
- Main and block cards use the real production `ScrollableCard` peer, which
  implements `IScrollItemProvider.ScrollIntoView`.
- Main rules support search, Down+Enter, Left/Right, Up/Down by grid row,
  Home/End, and Enter.
- The editor supports realized document-order Up/Down, Home/End, Enter expansion,
  and `BringIntoView`.
- Every grip exposes `Block.<blockId>.Grip`; `tools/verify-drag.ps1` locates
  grips by that AutomationId rather than glyph text.
- Established `Editor.Save`, `Editor.Validate`, `Editor.Test`, and
  `Editor.Trigger` IDs remain unchanged.

#### UIA / AutomationId reference

| AutomationId | Product element / use |
|---|---|
| `RulesItems` | Main rule-card list |
| `RuleCard.<ruleId>` | Whole rule-card activation/focus target |
| `Main.Search`, `Main.History`, `Main.Settings`, `Main.About`, `Main.New` | Main toolbar/search controls |
| `Editor.Save`, `Editor.Validate`, `Editor.Test`, `Editor.Trigger` | Stable editor actions/trigger row |
| `Editor.AddBlock` | Root tail insertion action |
| `Block.<blockId>` | Whole editor block summary/invoke target |
| `Block.<blockId>.Grip` | Drag grip; unchanged |
| `Block.<blockId>.Add` | Insert-after action for a block |
| `Block.<blockId>.<kind>.Add` | Insert-tail action for a child sequence |
| `Editor.Sequence.Root` | Root sequence body |
| `Editor.Sequence.Root.<index>` | Root drop marker |
| `Editor.Sequence.Block.<blockId>.<kind>` | Container sequence body; `<kind>` is `Body`, `Then`, `Else`, `ElseIf.<n>`, or `MenuBranch.<n>` |
| `Editor.Sequence.Block.<blockId>.<kind>.<index>` | Child-sequence drop marker |

### A47-A57: rc3 polish and microinteractions

- Shared hover/pressed/focus/disabled tokens match `VISUAL-DESIGN` §4.3.
  Keyboard focus uses the 2px Primary visual with 2px offset; disabled uses 45%.
- Rule cards lift -1px, deepen their shadow for 120ms, and return on leave.
  Buttons translate +1px for 80ms and release in 120ms.
- Trigger chip parameters expand in 140ms and close in 120ms using opacity and
  scale transforms. Only one trigger-parameter panel exists; row height never
  changes. Esc reverses, then returns focus to the opening chip.
- The plus panel uses the approved 34% scrim, 180ms scrim/opacity/scale
  `.98 -> 1`, and 120ms close. Focus returns to the opener after close.
- One toast exists at bottom-center, 24px above the 32px status bar, max 480px
  wide, 40px high, 13px text, 2.6s dwell, 160ms in, 120ms out, and non-hit-testable.
- Drag feedback uses a 60% ghost scaled 1.01, a 40% source row, a 3px insertion
  line, and a 2px dashed container outline with 4% tint. Row heights remain frozen.
- Scrollbars are 8px with the frozen thumb/track colors and a 32px minimum thumb.
- Rule icon tiles are 42px/radius 11 with deterministic per-rule blue, cyan,
  purple, amber, or green 145-degree 14%-to-4% tints; paused rules are gray.
- Empty state uses a static 250x160 illustration and at least 120 DIP vertical
  padding.
- Status pills fade over 160ms. Errors retain red border, icon, and text.
- `SystemParameters.ClientAreaAnimation` and
  `CUSTOMTRIGGER_REDUCE_MOTION=1` force every duration to zero, remove movement,
  and preserve focus/functionality. No third-party animation library is used.

## Acceptance mapping

| ID | Deterministic evidence | Remaining foreground evidence |
|---|---|---|
| A32 | 40/64 constants; adaptive panel test renders wrapping at 64 with second row Y=40 inside a 48px indent; complete Notify parameters provide three chips | Exact 900x600 UIA geometry, hover jump, long-tooltip behavior |
| A33 | Multiline controls use `MinHeight=32`, `MaxHeight=96`, Wrap, vertical Auto; parameter scroller max 360 | Typing 500 characters and observing internal scroll/caret |
| A34 | Parameter max 360 and block max 424 constants and static bounds | Four 96px fields visual measurement |
| A35 | Trigger row XAML 40/64; container/block share adaptive builder and 16px sequence indent | Real overlap/chevron/child geometry |
| A36 | Editor/root horizontal scrolling disabled; action reserve 48; internal parameter scrolling | 900x600 clipping measurement |
| A37 | Drag freeze method and drop rebuild; no height animation; drag ghost 60%/1.01 | Real hover/drag row-height sampling |
| A38 | 40/64 DIP constants; UIA names include index/depth/collapse state; chips visual 20 with 32 target floor | Actual DPI, hit targets, focus stability |
| A39 | Twelve semantic styles and cross-window rule/time/pill tokens | Screenshot/font metric comparison |
| A40 | Exact muted #68707E and success #0F7A52; contrast values frozen | Independent pixel/contrast measurement |
| A41 | Empty max width 420; dialog paragraph max width 520 and wrapping | Screenshot line-length count |
| A42 | Single-line ellipsis and full tooltip in main, history, toolbar, block name; no two-line name implementation | Real 200-character rendering |
| A43 | Exact six-family chain; 64/56 right-aligned columns; no font files | DPI fallback and exact font selection |
| A44 | Alt sibling/boundary/subtree/undo tests; field key ownership static check | Real Alt key and UIA speech |
| A45 | Adjacent-container in/out, depth-five rejection, terminal rejection, one undo, automation notification | Real Ctrl key, drag-equivalence and UIA speech |
| A46 | 100 realized headless blocks, non-virtualization static checks, real ScrollItemPattern peer, keyboard/search wiring | Real 100-rule geometry, ScrollIntoView rectangle, UIA key sequence |
| A47 | Shared dimensions/state token assertions | Four-window pixel comparison |
| A48 | Exact state colors and 120/80ms timings; reduced-motion zeros | Real color transition, focus modality, rectangle stability |
| A49 | -1px card lift behavior and 120ms timing | Real hover shadow/neighbor stability |
| A50 | +1px press behavior and 80/120ms timings | Real pointer press/release |
| A51 | 140/120ms chip timing, one panel, row-height invariant, Esc return | Real focus and timing recording |
| A52 | 34% scrim, 180/120ms plus-panel transition, focus return | Real focus-return and no-flash observation |
| A53 | 480x40 toast, 24px offset, 2.6s dwell, 160/120ms, hit-test false | Real timing/non-blocking observation |
| A54 | Ghost 60%/1.01, source 40%, 3px line, dashed 2px outline, frozen heights | Real drag and cursor observation |
| A55 | 8px scrollbar, frozen thumb colors, 32px minimum | Real 100-block scroll behavior |
| A56 | 250x160 static empty illustration, 120px vertical margins, no template cards | Real empty-state rendering |
| A57 | 160ms pill timing and error border/icon/text structure | Real crossfade and focused-error ring |

## Offscreen rc3 captures

The product exposes a no-window capture mode:

```powershell
$repo = (Resolve-Path '.').Path
$commit = (git -C $repo rev-parse HEAD).Trim()
$exe = Join-Path $repo 'dist\CustomTrigger-m15-rc3\CustomTrigger.exe'
$out = Join-Path $repo 'dist\CustomTrigger-m15-rc3\captures'
$process = Start-Process -FilePath $exe `
  -ArgumentList @('--capture', $out, '--capture-commit', $commit) `
  -Wait -PassThru -WindowStyle Hidden
if ($process.ExitCode -ne 0) {
  throw "Capture failed; inspect $out\capture-failed.txt"
}
```

The command never calls `Show`, never sends mouse/keyboard input, and uses a
deterministic bundled fixture rather than live rules, history, clocks, logs, or
paths. It forces the reduced-motion/final-state path so the PNG is stable. It
also renders at a fixed 96 DPI without live animations.

Required files:

| File | Surface | Render size |
|---|---|---|
| `01-main.png` | Main window, exactly three fixed rules | 1180x760 |
| `02-empty.png` | Empty state | 1180x760 |
| `03-editor-collapsed.png` | Editor with fixed blocks collapsed | 1180x760 |
| `04-editor-expanded.png` | Editor with one expanded parameter panel | 1180x760 |
| `05-plus-panel.png` | + panel, Blocks tab, fixed “等待” result | 1180x760 |
| `06-history.png` | History, fixed all/7-day filter and reference time | 1024x720 |
| `07-dialog.png` | Deterministic delete dialog surface | 640x400 |
| `08-toast.png` | Editor with deterministic insertion toast | 1180x760 |

Each PNG has a same-basename `.txt` containing render size, 96 DPI, build
commit, fixture id/hash, and `mode=offscreen-render-target-bitmap`.

Two runs with the same executable, fixture, size, and commit produced identical
SHA-256 values for all eight PNGs in the reproducibility check.

### Capture limitations

`RenderTargetBitmap` does not prove live UIA focus/action, pointer hover/press,
animation timing, native window chrome, monitor DPI migration, text fallback
after a missing Windows font, live drag hit-testing, OS drawing effects, or
motion under the user’s actual system setting. It renders a deterministic final
state with reduced motion and cannot replace the foreground batch.

The frozen design keeps dark/high-contrast states in the later B stage, so they
are intentionally not represented in rc3 captures.

## Automated evidence

Commands:

```powershell
dotnet build CustomTrigger.slnx -c Release
dotnet run --project tests/CustomTrigger.Tests/CustomTrigger.Tests.csproj -c Release --no-build -- --headless
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify-m15-static.ps1
```

Final pre-package results:

- Release build: 0 warnings, 0 errors.
- Headless/unit/DLL suite: **77 passed, 0 failed, 1 deferred foreground smoke**.
- Static verifier: **0 failed checks**, evidence in
  `evidence/m15-static-verification.txt`.
- Built EXE manifest regression: PerMonitorV2 and `dpiAware=true/pm` observed.
- No application launch, shown WPF window, foreground smoke, mouse/keyboard
  injection, or real DPI observation was performed.

## Prior package protection snapshot

These aggregate hashes were taken before rc3 publication. Aggregates hash a
sorted manifest of every file's SHA-256 and relative path.

| Package | Files | Aggregate SHA-256 |
|---|---:|---|
| `CustomTrigger-m1` | 479 | `ff545346b4465506b1d8fcdc298616fc35e865617641359e210fc7b652d8ae09` |
| `CustomTrigger-m1-fix` | 480 | `3124dabb8536b50c3bd23eb834d1dbc8d34c788a73681e61e43e22e65345306a` |
| `CustomTrigger-m1-rc` | 477 | `706790e5818f39e66dc466248d5fc909d38a533a82a0611eabac40cba5179f65` |
| `CustomTrigger-m1-rc2` | 477 | `ecc594bae24024da2d903b926b32e1b445777a8e535c464b6018f1f385bf13eb` |
| `CustomTrigger-m15-rc` | 481 | `ace9fb56bd10d4b6b32be21d80cf59c2b3fc829b029183572ba25e5384378859` |
| `CustomTrigger-m15-rc2` | 480 | `ee087b26da98272ecf54b39d4ca3802c30b3bd7a09fe3a9688d711b6d468980e` |
| `release-v1.1.0-M1` | 3 | `a9fc947457090db41d6f2ce9ec0107fe3ba3953dca6d49baa32f07a0286a5ad4` |

## Deferred foreground checks

1. Exact collapsed and expanded row heights, trigger height, container height,
   card height, history row/step height, and radius/border measurements.
2. Hover stability and BoundingRectangle invariance; all four-state color
   transitions; real focus-visible only from keyboard.
3. Real Alt/Ctrl keyboard ordering, native key routing from fields/chips/buttons,
   UIA position speech, drag equivalence, focus retention, and undo behavior.
4. Real 100-rule and 100-block geometry, keyboard traversal, focus at block 100,
   `ScrollIntoView`, finite BoundingRectangle, scroll performance, and frame loss.
5. Real `ScrollItemPattern` behavior through Windows UI Automation and live UIA
   tree role/name confirmation.
6. Real 150%/200% DPI, monitor changes, font fallback after missing-font
   simulation, hit targets, clipping, and pixel alignment.
7. Real mouse drag in/out/delete/cancel, forbidden cursor, ghost/source opacity,
   dashed container feedback, and frozen height sampling.
8. Real hover/press/pill/chip/panel/toast timing, toast non-blocking behavior,
   reduced-motion system setting, plus-panel focus return, and no white flash.
9. Real gradient, shadow, scrollbar thumb, empty-state whitespace, screenshot
   line-length, exact contrast, and RC3-AUDIT per-window comparison.

## Candidate

The candidate is published only from the final committed implementation:

`dist/CustomTrigger-m15-rc3`

The package contains the eight PNG/TXT capture pairs under `captures/`, a sorted
package manifest, `SHA256SUMS.txt`, and no font files. The final commit and
artifact hashes are reported in the worker handoff; the report cannot embed its
own commit hash without changing that commit.
