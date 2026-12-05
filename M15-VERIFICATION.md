# CustomTrigger M1.5 implementation and verification

Date: 2026-12-06  
Branch: `v1.1-dev`  
Starting commit: `cf2922abd1704b574632f78360e6db4a329c4c94`

## Frozen design resolution

The worktree was clean at the required starting commit. `git fetch --all --prune --tags`
was run before implementation. Local `master` was newer than `origin/master`; its
approved design content was copied forward as a non-destructive cherry-pick rather
than changing `master`.

- Final design source commit: `941bdecd91d40840abd6ab3818db8e3c91ff3eab`
- Incorporated implementation commit: `7c1ee4f`
- Incorporated design commit on `v1.1-dev`: `7a27524`
- Frozen specifications: `DESIGN.md` v1.7 and `VISUAL-DESIGN.md` v1.3
- `master`, `v1.0.0`, and published package directories were not modified.

The final Tech Lead ruling was applied as follows:

- Add-panel scrim: `rgba(15,23,42,0.34)`, represented as `#570F172A`.
- Trigger parameters: only the visible parameter chips open the inline parameter
  panel. There is no extra “參數” button.
- The chip is keyboard-focusable; opening schedules focus to the first field.
- Esc from that field collapses the panel and schedules focus back to the chip.
- The selected trigger row remains 40px whether its parameter panel is open or closed.
- M15-A31 was added from `VISUAL-DESIGN.md` v1.3 section 11.7.

## Sequence 0–6

| Stage | Implementation | Evidence |
|---|---|---|
| 0. Spike skeleton | 64px toolbar, responsive rule-card host, 40px collapsible row model, 44/40px trigger row, 36px add row, and 560×620 add-panel structure | `M15 semantic tokens and 10-block layout`, `M15 collapsed-by-default and expansion memory`, and `M15 headless window construction` |
| 1. Semantic tokens | [SemanticTokens.xaml](src/CustomTrigger/Themes/SemanticTokens.xaml) defines colors, typography, spacing, radii, borders, focus visuals, durations, and layout dimensions | `M15 semantic tokens and 10-block layout`; `scripts/verify-m15-static.ps1` |
| 2. Main screen | 1180×760 responsive 3/2-column card grid, empty state, no main-screen template cards, “從範本開始” opens the add panel's template tab | `M15 accessibility names and responsive layout`, `M15-A01 fresh data functional empty state`, `M15-A21 delete last rule returns to empty state` |
| 3. Editor | Single centered canvas, no permanent palette, 40px collapsed rows, inline parameter expansion, container indentation/connectors, branch-tail add rows, trigger-chip parameter panel | `M15 collapsed-by-default and expansion memory`, `M15 insertion positions and ordering`, `M15-A31 trigger parameter chip contract` |
| 4. Add panel | Modal/focus-trapped panel, trigger/block/template tabs, search, empty and unreleased-feature states, insertion context, keyboard selection, template application, focus-return scheduling | `M15 insertion positions and ordering`, `M15 plus-panel search and templates`, `M15-A31 trigger parameter chip contract` |
| 5. History | 64px records, 36px steps, all/success/failure/waiting filters, date/rule filters, expansion and duration totals | `M15 history row/filter model`, `M15 headless window construction` |
| 6. Regression | 100-block limit, collapsed-by-default behavior, responsive DIP layout, UIA names/IDs, complete M1 unit suite, and A01–A31 mapping | Full headless suite below; `scripts/verify-m15-static.ps1` |

## Changed implementation files

- `src/CustomTrigger/App.xaml`
- `src/CustomTrigger/AssemblyInfo.cs`
- `src/CustomTrigger/Editing/BlockCatalog.cs`
- `src/CustomTrigger/Editing/BlockEditorModel.cs`
- `src/CustomTrigger/Editing/M15DesignSystem.cs`
- `src/CustomTrigger/HistoryWindow.xaml`
- `src/CustomTrigger/HistoryWindow.xaml.cs`
- `src/CustomTrigger/MainWindow.xaml`
- `src/CustomTrigger/MainWindow.xaml.cs`
- `src/CustomTrigger/RuleEditorWindow.xaml`
- `src/CustomTrigger/RuleEditorWindow.xaml.cs`
- `src/CustomTrigger/Services/HistoryViewLogic.cs`
- `src/CustomTrigger/Themes/SemanticTokens.xaml`
- `src/CustomTrigger/CustomTrigger.csproj`
- `src/CustomTrigger/app.manifest`
- `tests/CustomTrigger.Tests/M1Tests.cs`
- `tests/CustomTrigger.Tests/M15ManifestTests.cs`
- `tests/CustomTrigger.Tests/M15Tests.cs`
- `tests/CustomTrigger.Tests/Program.cs`
- `DESIGN.md`
- `VISUAL-DESIGN.md`
- `M15-VERIFICATION.md`
- `scripts/verify-m15-static.ps1`

## D-M15-01 DPI manifest remediation

`src/CustomTrigger/app.manifest` preserves the existing `MyApplication.app`
assembly identity and `asInvoker` trust declaration while adding
`dpiAware=true/pm` and `dpiAwareness=PerMonitorV2`. The project embeds it through
`ApplicationManifest`.

`built EXE RT_MANIFEST PerMonitorV2` is part of the normal suite. It opens the
built `CustomTrigger.exe` as a data file, extracts resource name `1` of type
`RT_MANIFEST` (`24`) through Win32 resource APIs, parses the PE resource, and
asserts the identity, trust, `true/pm`, and `PerMonitorV2` values. It therefore
tests the embedded executable resource rather than the source manifest.

The D-M15-01 Release build completed with 0 warnings and 0 errors. Its headless
suite completed with 72 passed, 0 failed, and 1 deferred foreground WPF smoke.
No foreground WPF smoke, application launch, keyboard or mouse input, or real
DPI observation was performed.

## Acceptance mapping

“Static/headless” means code inspection, model tests, WPF construction without
showing a window, or calculated DIP geometry. It does not claim the deferred
foreground measurements.

| ID | Implementation evidence | Status |
|---|---|---|
| M15-A01 | Fresh repository starts with `rules: []`; headless main window retains functional empty state | Static/headless pass |
| M15-A02 | Blank rule starts with no trigger/blocks; save, test, and add gating are tested; no auto modal/tour | Static/headless pass; real first-add flow deferred |
| M15-A03 | Editor XAML has one max-920 canvas and no palette/280px sidebar; headless construction succeeds | Static/headless pass; UIA tree confirmation deferred |
| M15-A04 | Add/add-row handlers reject before trigger selection and open the panel after selection | Static pass; real click/focus deferred |
| M15-A05 | `InsertionDescription.After` and panel target text produce “插入到第 2 塊之後”; Esc close path preserves model order | Model/static pass; hover and focus return deferred |
| M15-A06 | Inserting Wait at the calculated target yields A/B/Wait/C; new block is expanded and selected; panel closes with undo status | Model/static pass; real search/Enter/focus deferred |
| M15-A07 | Trigger-row plus targets root index 0; test verifies new JSON first block | Model/static pass |
| M15-A08 | Branch-tail target resolves to Repeat body end; exact title and 16px indent token are tested | Model/static pass; actual row geometry deferred |
| M15-A09 | Ctrl+F target-after-selection path, panel Enter activation, and non-drag insertion are wired and model-tested | Static/model pass; real Tab/arrow/Enter sequence deferred |
| M15-A10 | Empty search renders suggestion text and a clear-search action without closing the panel | Static pass; real clearing/input deferred |
| M15-A11 | Script/data searches produce the M3/M4 unavailable message and no activatable item | Model/static pass |
| M15-A12 | Templates tab is enabled only for a completely blank rule; disabled tab style uses 45% opacity and tooltip | Static pass; visual opacity/tooltip deferred |
| M15-A13 | USB template has trigger + 2 blocks, naming rule is implemented, expansion resets, and status text reports application | Model/static pass; real focus/status rendering deferred |
| M15-A14 | Existing rules start fully collapsed; collapsed cards use the 40px token | Model/headless pass; UIA BoundingRectangle deferred |
| M15-A15 | Header click/Enter toggle is isolated from the parameter area; expansion state is in memory only | Static/model pass; real pointer/key input deferred |
| M15-A16 | New editor/model starts collapsed; serialized rule contains no expanded-state field | Automated pass |
| M15-A17 | Container and child state are modeled separately; collapsed container hides the child sequence and retains child count | Model/static pass; visual row height deferred |
| M15-A18 | Ten-block formula is 542px against 632px available; 10 rows + trigger + add row are laid out without marker height | Static/headless layout pass; real scrolling deferred |
| M15-A19 | Tokens are 40/6/20/10/12/32; cards, chips, padding, and fields use them | Static pass; real UIA measurement deferred |
| M15-A20 | Main XAML/code contains no template-card host; secondary empty-state link opens a blank editor on the Templates tab | Static/headless pass |
| M15-A21 | Controller test deletes the last rule and confirms reload is empty | Automated pass |
| M15-A22 | Panel stores its opener and schedules focus to it on close | Static pass; real focus-return deferred |
| M15-A23 | DIP layout logic and horizontal-scroll suppression are present | Static pass; actual 150%/200% rendering deferred |
| M15-A24 | Unit test verifies collapsed/expanded names, container count, and panel item “name, category” names | Unit/static pass; real UIA tree deferred |
| M15-A25 | Blank editor has exactly one NoWrap guidance line and no guide/tour window | Automated/static pass |
| M15-A26 | Trigger row opens trigger tab; same-type parameter preservation and different-type reset are explicit | Model/static pass; real panel interaction deferred |
| M15-A27 | 1024/900 layouts use two columns, no main/editor horizontal scrolling, and MaxWidth constraints | Static/headless pass; real clipping/scrollbars deferred |
| M15-A28 | No main-screen template cards; template list is constructed only in the add-panel Templates tab | Static pass |
| M15-A29 | History filter/status/duration model tested; records use 64px and steps 36px; visible history text uses TextSecondary for contrast | Model/static pass; real row geometry/contrast tooling deferred |
| M15-A30 | Column-count helper returns 3 for 1180 content and 2 for 1024/900 content; cards use 146px minimum, radius 14, one shadow, hover border/shadow | Static/headless pass; actual hover/render measurements deferred |
| M15-A31 | Scrim `#570F172A`; chip-only parameter opener; stateful UIA names/IDs; 12px panel padding; 4px spacing; first-field and Esc-chip focus paths; selected row remains 40px | Static/headless contract pass; real Tab/Enter/Space/focus/row geometry deferred |

## Automated verification

Commands:

```powershell
dotnet build CustomTrigger.slnx -c Release
dotnet run --project tests/CustomTrigger.Tests/CustomTrigger.Tests.csproj -c Release --no-build -- --headless
./scripts/verify-m15-static.ps1
```

PerMonitorV2 admission verification on 2026-12-06 (Asia/Shanghai):

- Admission head: `9a0a3806116b3c815fc4ba4b07fc312a35944f6f`.
- Previous evidence head: `ed523b7ada11bef8c96ab1e3c7ca69b8533a95e4`.
- Changes from `ed523b7` to the admission head are
  `src/CustomTrigger/CustomTrigger.csproj`, `src/CustomTrigger/app.manifest`,
  `tests/CustomTrigger.Tests/M15ManifestTests.cs`,
  `tests/CustomTrigger.Tests/Program.cs`, and `M15-VERIFICATION.md`; no
  application `.cs` or `.xaml` source changed.
- `dotnet build CustomTrigger.slnx -c Release`: 0 warnings, 0 errors.
- Complete allowed headless/unit/DLL suite: 72 passed, 0 failed, 1 deferred
  foreground WPF smoke.
- The built-EXE `RT_MANIFEST` regression passed and observed
  `<dpiAware>true/pm</dpiAware>` and
  `<dpiAwareness>PerMonitorV2</dpiAwareness>`.
- `scripts/verify-m15-static.ps1`: 0 failed checks; evidence is written to
  `evidence/m15-static-verification.txt`.
- The admission candidate is `dist/CustomTrigger-m15-rc2`; its
  `CustomTrigger.exe` and `CustomTrigger.dll` match the Release build outputs
  byte for byte.
- Candidate EXE SHA-256:
  `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346`.
- Candidate managed DLL SHA-256:
  `fc18626bbe68aaab03a7097ea489f202a3278d81491941017f256cd6091e1f5a`.
- Candidate `package-manifest.sha256` SHA-256:
  `a32c0d11e35383f34a0fdb3e3d81eee5852320e814cea07d869c6cedf0331f43`
  (479 sorted entries; 481 package files including the manifest and
  `SHA256SUMS.txt`).

## Deferred Reviewer checks

The following checks require real input, foreground rendering, UIA focus/click
automation, DPI observation, or visual measurement and are intentionally deferred:

1. 40±1px trigger row, collapsed block row, expanded header, history record, and history step heights.
2. Exact 1px/2px borders, radius 10/14/16, single-layer shadows, hover states, and mockup fidelity.
3. Actual UIA tree shape, dialog role, automation names, automation IDs, and BoundingRectangle dimensions.
4. Focus return after panel Esc/cancel/overlay close for row plus, trigger plus, Ctrl+F source, and trigger chip.
5. Actual Tab/Shift+Tab order, chip Enter/Space activation, panel arrows/Enter, focus trap, IME search, and Ctrl+F placement.
6. Ten blocks without unintended scrolling and 100-block scrolling/performance.
7. Actual 1024×720 and 900×600 clipping/scrollbar behavior.
8. Actual 150% and 200% DPI behavior.
9. Real drag reorder, drag into/out of containers, invalid drop, drag-out deletion, and keyboard ordering.
10. Real history filtering, expansion/collapse, text contrast, and 1024/900 layout.
11. Real rule-card hover/grid-column behavior and main-window empty-state rendering.
12. Template-tab disabled opacity/tooltip and first-field focus after chip activation.
13. Font metrics, full text wrapping/trimming, and all remaining screenshot fidelity.

## Candidate

Candidate directory: `dist/CustomTrigger-m15-rc2`

The candidate is published only after this report and all source/tests are committed.
Its EXE SHA-256, managed DLL SHA-256, sorted full-package manifest SHA-256, and package
manifest file are reported in the delivery summary. The candidate contains a generated
`SHA256SUMS.txt` for direct file verification.
