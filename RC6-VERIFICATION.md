# CustomTrigger M1.5 rc6 verification

Candidate code: `3c7069ff43dfbd1224841df31f12bbf16986397a`

Parent: `003e7d48ec4e63478e5901b1e0628f233f5159c8`

## V-001 root cause and fix

The failed rc5 transcript recorded the target as
`Editor.Sequence.Root.1` while the source was the second root block,
`Block.drag_second.Grip`. The event reached the model, but source index `1`
and target index `1` are the same insertion slot. `BlockEditorModel.Drop`
correctly adjusted that to an in-place removal/reinsertion, and save persisted
the unchanged order. The persistence layer therefore wrote the model result
faithfully; the failure occurred while resolving/selecting the requested
root-front drop slot.

rc6 resolves realized insertion markers from their transformed window bounds
before using card-half hit fallback. A point within 3 DIP of a marker is bound
to that marker's own `BlockDropTarget`, including `Editor.Sequence.Root.0`.
This keeps marker identity stable when a four-pixel marker overlaps adjacent
card geometry. The assertion was not weakened.

- `src/CustomTrigger/RuleEditorWindow.xaml.cs:30`: marker-hit record.
- `src/CustomTrigger/RuleEditorWindow.xaml.cs:2511-2589`: marker-first
  resolution and nearest-marker selection.
- `src/CustomTrigger/RuleEditorWindow.xaml.cs:1359,3465`: retain the rendered
  marker beside its target and insertion line.
- `tests/CustomTrigger.Tests/M1Tests.cs:25`: second-root-to-front model and
  persistence contract.
- `tests/CustomTrigger.Tests/RC5AuditTests.cs:218`: independent Root.0/Root.1
  marker resolution tests.

## V-006 keyboard repair

WPF reports Alt+arrow as `Key.System` with the arrow in `SystemKey`. The old
handler compared only `args.Key`, so Alt+Down never entered the move switch.
rc6 normalizes the effective key, explicitly leaves arrow ownership with
text fields, combo boxes, buttons, and parameter chips, and focuses the block
card only for non-interactive title-row clicks. Ctrl+Down now matches the
frozen contract only when the selected block immediately follows a container.

- `src/CustomTrigger/RuleEditorWindow.xaml.cs:1684,2791`: title focus and
  interactive-descendant ownership.
- `src/CustomTrigger/RuleEditorWindow.xaml.cs:2644,2730-2812`: effective-key
  normalization, routing, execution, and UIA announcement path.
- `src/CustomTrigger/Editing/BlockEditorModel.cs:398-505`: sibling/subtree
  movement, container entry/exit, limits, and one undo snapshot per move.
- `tests/CustomTrigger.Tests/M15ExpansionTests.cs:126`: boundaries, exact undo
  count, subtree movement, container directions/rejections, dirty state,
  route normalization, and field/button ownership.

Live key injection and UIA focus observation remain Reviewer checks. rc6
foreground budget was reserved for V-001 only.

## Foreground invocations

| # | Time | Scope | Executable | Result | Residual |
|---|---|---|---|---|---|
| 1 | 2026-12-06 02:54:38 +08:00 | V-001 only | Release `bin` EXE, SHA-256 `64410f...82346` | PASS; persisted `drag_second,drag_first,drag_container` | PASS; no process |
| 2 | 2026-12-06 02:58:26 +08:00 | Final V-001 only | rc6 package EXE, SHA-256 `64410f...82346` | PASS; Root.0 selected before/after grab; required order persisted | PASS; no process |

Full transcripts:
`evidence/rc6-foreground-v001-attempt1.txt` and
`evidence/rc6-foreground-v001-final.txt`. Residual checks:
`evidence/rc6-foreground-v001-attempt1-residual.txt` and
`evidence/rc6-foreground-v001-final-residual.txt`.

## Build, source, and package evidence

- `dotnet build CustomTrigger.slnx -c Release`: 0 warnings, 0 errors.
- Full headless/unit/DLL suite: 79 passed, 0 failed, 1 foreground test
  deferred. Evidence: `evidence/rc6-build-headless-verification.txt`.
- rc6 static/frozen check: PASS. Evidence:
  `evidence/rc6-static-verification.txt`.
- Drag no-window StaticCheck: PASS; candidate started, input, and window flags
  are all false. Evidence: `evidence/rc6-drag-staticcheck.txt`.
- Two independent clean publishes were byte-identical. Aggregate
  `da037c58a1c7bd56610edcefbbfd846c36353bdbd87d263bf76657609fe2cc0d`.
  Evidence: `evidence/rc6-reproducibility.txt`.
- Eight offscreen PNG/TXT pairs plus `capture-ok.txt` are present in
  `dist/CustomTrigger-m15-rc6/captures`.
- Package verifier recomputed and checked the sorted manifest, protected every
  earlier package (including rc5), rejected PDB/font/data content, and confirmed
  no checkout-branch metadata. Evidence:
  `evidence/rc6-package-verification.txt`.

Package hashes:

| File | SHA-256 |
|---|---|
| `CustomTrigger.exe` | `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346` |
| `CustomTrigger.dll` | `d7dc8644acaca388cac03c7a1a47e6d429f47068a20750e4fbdfca3a1d06fb2a` |
| `PACKAGE-MANIFEST.sha256` | `147999cbf4e9db2ff126be13c87c096756b65819851b8a1fc6249a81f37bdb6e` |
| `SHA256SUMS.txt` | `cca163ede5c7ee8b8c320302b62e246d626f5834fee22a085adc290d6507e1db` |

## A32 fixture

The frozen v1.6 definition at `VISUAL-DESIGN.md:792` explicitly specifies a
Notification fixture with title, 200-character body, and sound. No parameter
was invented. `BlockEditorModel` creates persisted `sound="default"`; the
editor exposes the `聲音` combo and UIA values; the collapsed summary and
adaptive UIA name contain all three chips. Existing rc5 A32 geometry tests
remain green.

## Remaining Reviewer checks

- D-M15-03 bottom-right whole-card click and keyboard activation using the
  carried verifier repair.
- V-006 live Alt+Up/Down and Ctrl+Up/Down key injection, focus retention, UIA
  announcements, dirty state, and save persistence.
- V-002 through V-010 foreground drag matrix and the full card-click matrix.
- Visual review of the eight rc6 captures and remaining foreground-only hover,
  focus, and reduced-motion behavior.
