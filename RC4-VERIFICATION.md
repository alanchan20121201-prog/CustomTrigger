# CustomTrigger M1.5 rc4 verification

Candidate code commit and package build source:
`112a7a278f4899917614bb8f55e3c9227ef83069`

Post-build evidence commit: this follow-up evidence commit only. It adds this
report and the two final `evidence/` transcripts after the rc4 package was
frozen; it does not rebuild or alter any file under `dist/CustomTrigger-m15-rc4`.

## Scope and root-cause findings

The implementation follows the ten `[block]` rows and twelve `[fine-tune]`
rows in `mockups/RC3-AUDIT.md`; no audited value conflicted with the frozen
design baseline. Lucide is the existing v0.468.0 ISC integration and only the
project-baseline icon names are used.

The unexplained 2px red border on main card 3 was **not focus residue**. The
fixture's third rule had `LastResult=Failed`; `MainWindow.xaml.cs` converted
that state into a 2px `DangerBrush` card border without related text. rc4
keeps a normal 1px card border and makes the state explicit through the
required 22px failure pill with a triangle-alert icon and text.

## 22-item remediation matrix

| # | Audit item | Implementation | Change | Deterministic evidence / remaining check |
|---|---|---|---|---|
| 1 | Real Lucide icons | `Themes/Icons.xaml:4`, `UI/LucideIcons.cs:15,47,57`, `MainWindow.xaml.cs:204`, `RuleEditorWindow.xaml.cs:566,682,1395` | Mechanically integrated all 52 approved v0.468.0 geometries; replaced main, editor, panel, template, status, and history text badges with stroked `Path` icons. | RC4 test walks all 52 geometries and checks rendered cards have `Path` children and no `TIME`/`USB` badges; static check proves exact icon-name set and ISC/MIT notice. Foreground: exact DPI rendering only. |
| 2 | Main search icon/placeholder | `MainWindow.xaml:171,178,183`; `SemanticTokens.xaml:503` | Added 16px `search`, 224x36 field, 34px text inset, and visible “搜尋捷徑” placeholder. | RC4 test checks `Main.Search`, 224x36 source contract, placeholder and icon resource. Foreground: caret/I-beam interaction. |
| 3 | Card status pills | `MainWindow.xaml.cs:244,275,287,298`; `SemanticTokens.xaml:608` | Added 22px success/waiting/paused/failure pills, 12px Medium, semantic tint/icon/text, visible in offscreen state. | Unit/UI test finds written “失敗” pill in card 3; `01-main.png`. Foreground: 160ms state crossfade only. |
| 4 | Card 3 red border | `MainWindow.xaml.cs:137` | Removed state-derived 2px danger border; normal card chrome is always 1px. Root cause documented above. | UI test asserts card 3 `BorderThickness.Left == 1`; `01-main.png`; source contract verifies failure explanation remains. |
| 5 | Empty-state illustration | `MainWindow.xaml:76` | Replaced blank rectangles with the audited 250x160 line-art card: trigger tile, color bar, rows, chip/check, chevron, and plus. | Static/UI contract checks size and all four required elements; `02-empty.png`. Foreground: exact pixel/shadow comparison only. |
| 6 | Editor title overlap/truncation | `RuleEditorWindow.xaml:42,51,59,67` | Flexible title host (min 120/max 520, height 40, 10px inset), single-line overlay ellipsis when not editing, tooltip, and full text while focused. | UI layout test asserts title right edge stays left of Save; `03`/`04` captures show no overlap. Foreground: active caret/IME insertion. |
| 7 | Replace 3D ComboBox styling | `SemanticTokens.xaml:563,574` | Added flat 32px/r6/1px ComboBox template with Lucide chevron, rounded menu, flat item hover/selected states, keyboard focus border. | UI test verifies every realized editor ComboBox uses the template; static verifier checks `PART_Popup`; captures `04` and `06`. Foreground: opened popup and keyboard navigation. |
| 8 | History status pills | `HistoryWindow.xaml.cs:217,244`; `SemanticTokens.xaml:608` | Added 22px Medium success/failure/waiting pill with Lucide state icon in every history row. | UI test finds both “成功” and “失敗” pill text; `06-history.png`. Foreground: pill transition only. |
| 9 | Human-readable history sources | `HistoryWindow.xaml.cs:201,454,461` | Converts internal trigger/source values to USB, Wi-Fi, 時間, 程式, 快捷鍵 and 手動執行/程式關閉/自動觸發. | Unit/UI labels plus rendered history text assertions; `06-history.png`. |
| 10 | History width 920 | `HistoryWindow.xaml:33` | Added a 920px measured inner width while retaining center alignment and shrinking below 920. | UI test asserts actual content width 920 at 1024; `06-history.png`. |
| 11 | Card width 334 / gap 18 / content 1040 | `MainWindow.xaml:71,200`; `UI/RuleCardGrid.cs:18,59,89,107`; `Editing/M15DesignSystem.cs:43` | Added a gap-aware grid: 1040px canvas, 3 columns, 18px horizontal/vertical gaps. | UI test measures 334.667px cards and 18px gaps; `01-main.png`. Foreground: 150%/200% layout. |
| 12 | Card radius 14 | `SemanticTokens.xaml:166`; `MainWindow.xaml.cs:138` | Uses the frozen `RadiusCard=14` resource and audited single 1px/2px `.04` resting shadow. | Static token/source checks; `01-main.png`. Foreground: exact shadow depth and hover. |
| 13 | Toolbar primary placement | `MainWindow.xaml:41,44,47,50` | Reordered actions to History → Settings → About, with New as the trailing primary button. | Static source/visual contract; `01-main.png`/`02-empty.png`. |
| 14 | Empty-state button alignment | `MainWindow.xaml:138,142,145` | Primary button and template link are vertically stacked/centered with 16px gap. | Static/UI source contract; `02-empty.png`. |
| 15 | Section labels | `RuleEditorWindow.xaml:106,180` | Added 12px Semibold muted “觸發器” and “動作” labels. | UI visual-tree test finds both labels; `03`/`04`. |
| 16 | Trigger chip styling | `RuleEditorWindow.xaml.cs:1121`; `SemanticTokens.xaml:444` | Trigger chips use 20px, SurfaceAlt, 1px border, 6px radius, 12px text, hover/pressed states. | Token/source checks and trigger chip behavior tests; `03`/`04`. Foreground: hit target/focus ring. |
| 17 | Parameter width / grid | `RuleEditorWindow.xaml.cs:252,285,291,316`; `RuleEditorWindow.xaml:149` | Trigger parameters now use an equal two-column grid; fields stretch instead of 248/126 fixed widths. | UI test finds rendered `UniformGrid(Columns=2)`; source checks bounded 32px fields. |
| 18 | Trigger color bar and Change affordance | `RuleEditorWindow.xaml:121,127`; `RuleEditorWindow.xaml.cs:1084,1178,1195` | Added 3px left trigger color bar and right-side “更改 ›” affordance with Lucide chevron. | UI/source checks; `03`/`04`. Foreground: pointer/keyboard open behavior. |
| 19 | Status-bar duplication | `RuleEditorWindow.xaml:194,203,209`; `RuleEditorWindow.xaml.cs:1246,1256,1259` | Left side now shows save dot/state; center shows blocks/layers; right shows trigger summary. Insert messages moved to Toast. | UI test asserts save state and trigger summary are separate; `03`/`04`. Foreground: live updates during edits. |
| 20 | Segmented tabs | `SemanticTokens.xaml:751`; `RuleEditorWindow.xaml:336` | Replaced underline tabs with a 36px SurfaceSunken capsule and 30px white selected segment. | UI/source checks; `05-plus-panel.png`. Foreground: selection animation. |
| 21 | Footer spacing | `RuleEditorWindow.xaml:384,387` | Split keyboard help and search-language note with a 14px divider and right alignment. | Source/static contract; `05-plus-panel.png`. |
| 22 | Toast 40/r10/24 | `RuleEditorWindow.xaml:243,246` | Keeps 40px height and radius 10; moved bottom offset from 56 to the audited 24px. | UI/source checks and `08-toast.png`. Foreground: 2.6s duration/in-out motion/click-through. |

## Automated verification

Final rerun results:

- `dotnet build CustomTrigger.slnx -c Release`: 0 warnings, 0 errors.
- Headless/unit/DLL suite: **78 passed, 0 failed, 1 deferred foreground**.
- rc4 static verifier: **0 failed checks**.
- frozen-design/protected-source verifier: **0 failed checks**.
- drag AST parse: **0 errors**; `-StaticCheck`: **PASS**, with
  `candidate_started=False`, `input_sent=False`, `windows_opened=False`.

Evidence paths:

- `tests/CustomTrigger.Tests/RC4AuditTests.cs:26` — 22-item UI/static contracts,
  measurable card/history geometry, icon/license, human-readable labels, build
  controls, capture mode.
- `evidence/rc4-static-verification.txt` — rc4 static verifier.
- `evidence/m15-static-verification.txt` — frozen-design/protected-source suite.
- `evidence/rc4-drag-staticcheck.txt` — drag verifier `-StaticCheck`; no app
  start, input, or window.

## Reproducible build

SDK is pinned to **10.0.401** by `global.json`. Source revision metadata,
SourceLink, PDB/debug directory, and checkout-path variance are controlled as
documented in `BUILD-RELEASE.md`. The 1024-byte delta reproduced when a stale
non-clean publish was compared with a clean publish. Two clean publishes of
the same source then matched the EXE and DLL exactly.

Canonical command: `BUILD-RELEASE.md`, section “rc4 reproducible clean build”.

Clean-build comparison (two independent clean publishes of `112a7a2`):

| Artifact | Final clean publish | Independent clean publish | Match |
|---|---|---|---|
| `CustomTrigger.exe` | `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346` | same | yes |
| `CustomTrigger.dll` | `0e566debc6be73254382b19eae5b798a6df56e59b7da97b251c03594b4a67508` | same | yes |
| `PACKAGE-MANIFEST.sha256` | `45d61dec1638f3a56a2dc31f089d5043e4205dc7e1da7e267e76052c62664674` | same | yes |

The old `v1.1-dev` string is absent from the published DLL. The Reviewer's
1024-byte delta was a stale non-clean `obj/bin` publish versus a clean publish;
the required clean script and exact property set are in `BUILD-RELEASE.md`.

## Offscreen captures

All eight PNG/TXT pairs are generated by the existing `--capture` mode with
reduced motion and `RenderTargetBitmap`; no window is shown and no input is
sent. Final capture path:
`dist/CustomTrigger-m15-rc4/captures`.

Fixture id: `rc4-v1`; fixture hash:
`ab89e2ca283d713b5e55a9652d3d95c72206a2c9433825637cf71fc811163839`.
Capture-set aggregate SHA-256:
`2e33041f104dbe373fbcd599ffa57c2e4f17afdda604ea258450460c40eef8d1`.

## Package

Only `dist/CustomTrigger-m15-rc4` is created from the final code commit.
`rc3` and every earlier package are aggregate-hash protected. The package
contains a sorted manifest, SHA256SUMS, all eight capture pairs, the app,
self-contained runtime, and third-party license; it excludes PDBs, fonts, test
data, and the mutable post-build report.

Package path: `dist/CustomTrigger-m15-rc4` (498 files, 180,373,509 bytes).

| Artifact | SHA-256 |
|---|---|
| `CustomTrigger.exe` | `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346` |
| `CustomTrigger.dll` | `0e566debc6be73254382b19eae5b798a6df56e59b7da97b251c03594b4a67508` |
| `PACKAGE-MANIFEST.sha256` | `45d61dec1638f3a56a2dc31f089d5043e4205dc7e1da7e267e76052c62664674` |
| `SHA256SUMS.txt` | `9001a96c180a9dba4f646c7636dcce3c32fe280726843008ad645f25b85ea96d` |
| Package aggregate | `a102eefdea10ba787c8d846db00f2e0ec09a5fd8eedab4bd2344b003a865e113` |

## Remaining foreground-only checks

Real focus/hover/pressed/disabled states; IME/caret behavior; opened ComboBox
popup and keyboard routing; animation timings and reduced-motion system state;
native window chrome, monitor DPI changes at 150%/200%, exact shadows/contrast,
100-rule/100-block live UIA geometry, and the existing real drag verifier batch.
These do not block deterministic headless verification and were not run.
