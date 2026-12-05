# P0 drag and log-privacy verification

Baseline: `f0d037f5ff5d45a206da027a7e6eba6620fd2fbc` on `v1.1-dev`.

## Root cause and fix

The old grip was a `Button`, so `ButtonBase` captured the pointer and consumed
the button gesture. The only drag start was the grip's `PreviewMouseMove`, which
called the OLE `DragDrop.DoDragDrop` path. The source handlers were subscribed,
but the drag was owned by a captured button and the editor did not own the
matching window-level mouse-up transaction. Completion was also split between
card/child OLE drops and a window drop fallback. That fallback could interpret
an ambiguous drag-over state as a delete.

The fixed editor starts a pointer transaction in `PreviewMouseLeftButtonDown`
and marks that event handled before `ButtonBase` can capture it. The window
tracks the pointer through release, resolves the insertion target from the
visual under the current point, keeps the marker updated, and commits only when
that transaction reaches a valid target. Dropping inside the editor but outside
the canvas is a rejected drag and leaves the block intact. Drag-out deletion now
requires an explicit release outside the editor window.

There are no `ListBox` or `ItemsControl` containers in this custom
`StackPanel` editor. Block selection is attached to the card and delete remains
an explicit button-click or keyboard command; the grip's handled mouse-down
cannot fall through to either.

## Data-layer proof

`BlockEditorModel.MoveBlock` is the deterministic move entry point used by the
mouse transaction. `V-058 deterministic drag model` uses four independent,
fresh fixtures:

- reorder root index 1 to index 0;
- reparent root into `Repeat.Body`;
- move a child back to root;
- reject `Power` inside a container and assert the complete structure is
  unchanged.

The earlier V-058 failure was a test-fixture error, not a prior-state dependency:
the first fixture asserted that control-flow `Stop` was a terminal action. The
model correctly defines terminal actions as `LockScreen` and `Power`. The final
test uses a fresh `Power` fixture and passed in every final suite run.

## Real-input acceptance

The fixed WPF editor was launched from the isolated workspace build with
`--drag-acceptance-test --config artifacts/p0-drag-acceptance`. The protected
`dist/CustomTrigger-m1` and `dist/CustomTrigger-m1-fix` directories were not
launched or modified.

`cua-driver` first returned its expected `background_unavailable` refusal for a
WPF drag. The task authorizes foreground test input, so the drag was repeated
with foreground SendInput. The real pointer sequence produced:

- reorder: `drag_second` moved from root index 1 to index 0;
- drag in: `drag_first` moved from root to
  `Repeat.Body index 0`, leaving the container body non-empty;
- drag out: `drag_first` moved from the container to root index 1, leaving the
  container body empty;
- invalid drop: an in-window drop outside the canvas emitted `drop_rejected`
  and retained all three blocks.

Structured evidence:

- [runtime drag log](evidence/p0-drag-fix/drag-acceptance.jsonl)
- [initial editor](evidence/p0-drag-fix/initial.png)
- [prepared reorder layout](evidence/p0-drag-fix/prepared.png)
- [reorder result](evidence/p0-drag-fix/reorder-result.png)
- [drag-in result](evidence/p0-drag-fix/drag-in-result.png)
- [drag-out result](evidence/p0-drag-fix/drag-out-result.png)
- [failed drag retained](evidence/p0-drag-fix/failed-drag-retained.png)

The JSONL log records `pointer_down`, `drag_start;captured=True`,
`drag_target`, and `drop_committed` with the resulting structure.

## Owner manual check

Reorder, about 30 seconds:

1. Open a rule with at least two blocks.
2. Hold the second block's `≡` grip.
3. Drag upward until the blue insertion line is above the first block.
4. Release. The former second block must now be first.

Drag into a container:

1. Expand a compatible `Repeat`, `ForEach`, `If`, or `Menu` branch.
2. Hold a root block's grip and drag into the child sequence until the blue
   insertion line appears inside it.
3. Release. The block must become indented inside that branch.

Drag out of a container:

1. Hold the child block's grip.
2. Drag to a root insertion line before or after the container.
3. Release. The block must return to root and the container must no longer
   contain it.

## Privacy audit

`RunLogStore` now redacts every step `output` at the JSON log boundary. It keeps
only the block type, character length, and the first eight lowercase SHA-256
characters. Raw output remains available only to the in-process execution
result; it is never serialized to the log.

Fixed-token regressions cover clipboard read, clipboard write, write-file
content, dialog input, and generic future action output. V-021 additionally
performs a real system-clipboard write and read and proves the token is absent
from JSONL. Script stdout and file-read-content actions are outside M1 and are
not implemented by `RuleTypes.StepTypes`; their future raw outputs are still
covered by the generic log-boundary redaction.

## Verification

Release build:

```text
Build succeeded.
0 warnings
0 errors
```

Final full-suite sequence, ten separate processes after all fixes:

| Run | Started | Result |
|---|---|---|
| 1 | 2026-12-05 23:39:29 +08:00 | 59 passed, 0 failed, 0 skipped |
| 2 | 2026-12-05 23:39:38 +08:00 | 59 passed, 0 failed, 0 skipped |
| 3 | 2026-12-05 23:39:47 +08:00 | 59 passed, 0 failed, 0 skipped |
| 4 | 2026-12-05 23:39:56 +08:00 | 59 passed, 0 failed, 0 skipped |
| 5 | 2026-12-05 23:40:05 +08:00 | 59 passed, 0 failed, 0 skipped |
| 6 | 2026-12-05 23:40:14 +08:00 | 59 passed, 0 failed, 0 skipped |
| 7 | 2026-12-05 23:40:23 +08:00 | 59 passed, 0 failed, 0 skipped |
| 8 | 2026-12-05 23:40:32 +08:00 | 59 passed, 0 failed, 0 skipped |
| 9 | 2026-12-05 23:40:41 +08:00 | 59 passed, 0 failed, 0 skipped |
| 10 | 2026-12-05 23:40:50 +08:00 | 59 passed, 0 failed, 0 skipped |

A preliminary run exposed a transient empty OS-clipboard read in the V-021
assertion. The test now waits briefly for the real clipboard write to become
observable; the final ten-run sequence above was executed after that correction.
