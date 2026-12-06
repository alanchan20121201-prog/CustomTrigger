# Changelog

## [1.3.0] - 2026-12-06

### Added

- Trigger outputs for all 12 triggers (USB, Wi-Fi, foreground app, process
  start/stop, folder change, power, audio device, session lock, time, idle,
  boot; hotkey intentionally has none), referenced as
  `{ "trigger": "usb.driveLetter" }` in block parameters and both sides of
  conditions.
- Trigger-time output snapshot written to the run checkpoint; a resumed run
  uses the snapshot and never re-queries SSID, power, foreground window, etc.
  Missing snapshots (old checkpoints) fail loudly instead of guessing.
- Availability flags (`available`, `hasLabel`, `hasPath`, `hasPid`,
  `hasPercent`) so “really empty” and “could not read” stay distinct; an
  unavailable reference fails with a message naming the output.
- Editor support: an output chip strip under the trigger, and the value menu
  in parameter fields and condition operands now lists trigger outputs.
- Three data-aware templates: copy reports to the inserted drive, remind on
  company Wi-Fi with the real SSID, and append new-file paths to a log.
- Validation rejects wrong prefixes, unknown output names, trigger outputs in
  trigger parameters, and lists the available outputs in the error.

### Changed

- `schemaVersion` stays 3 and `.ctrule` `formatVersion` stays 1; the new value
  form and checkpoint field are additive. v1.2 rejects `{ "trigger": … }`
  instead of silently ignoring it.
- The condition editor now edits operands through the same value menu
  (literal, variable, magic, trigger output).

### Fixed

- `src/CustomTrigger/Data` was excluded by the broad `data/` ignore rule; the
  M3 value engine source is now tracked and builds from a clean clone.
- Stale version/metadata and M15 copy assertions were updated to the shipped
  1.3.0 surface.

## [1.2.0] - 2026-12-06

### Added

- M3 variables, magic variables (previous output, item, index, menu choice, now),
  typed values with text/number/boolean/list/dictionary, and the 32-variable limit.
- Eleven data blocks: set variable, text, number, list, dictionary, get item,
  count, get key, parse JSON, regular expression, and string operations.
- Typed condition operators (equals, ordering, contains, starts/ends with,
  regex with a one-second timeout, is empty) and environment checks.
- Value fields in the editor with an insert-variable menu, text-part editor, and
  summaries/chips for the new blocks.
- M4 script block for PowerShell and cmd, off by default, per-rule consent,
  hidden windows, 15–600 second timeout with process-tree termination, 64 KB
  output caps, and an always-on log entry with the full script, exit code and
  output preview.
- `.ctrule` export and import: new rule and block ids, imported rules disabled,
  script consent cleared, format/version validation, and a preview before import.
- Settings toggle for scripts with a one-time warning dialog; script rules show
  a red "含腳本" marker on the card.

### Changed

- `schemaVersion` stays 3; the new trigger/block params and `scriptConsent` are additive.
- Invalid literal numbers are a save-time warning and fail at run time with `type_error`.

### Fixed

- Blank shortcuts could not pick a trigger: the + panel refused to open the trigger
  tab while no trigger was selected.

### Known limitations

- Variables live for one run and are not restored when a waiting run resumes.
- Script execution, UAC behaviour, and the WPF dialogs still need a Windows pass.

## [1.1.1] - 2026-12-06

### Fixed

- 空白捷徑無法選觸發器：按「選擇」或點觸發器列時只閃出「先選擇觸發器」提示，選單永遠不開。觸發器分頁與範本分頁現在都能在尚未選擇觸發器時開啟。

## [1.1.0] - 2026-12-06

### Added

- M2 checkpointed long-running execution, restart recovery, cancellation, 24-hour/5000-block limits, three-run concurrency, 20 waiting/20 queued capacity, and per-rule single-flight.
- Process start/stop, boot, idle start/end, session lock/unlock, default audio-device, power-source, and folder-change triggers.
- Daily/weekly/once time scheduling with persistent `lastTimeKey` and one-time `expiredAt`.
- Separate atomic trigger state in `data/state/triggers.json` and restartable run checkpoints in `data/runs/`.
- Global FIFO serialization for mutating/modal actions, Debug-only event/clock/config hooks, and M2 UIA/editor fields.

### Changed

- `schemaVersion` remains 3; `expiredAt` and the documented trigger type/param values are additive.
- Foreground `app` and background process triggers remain separate.
- rc-m2b tracks lock, idle-threshold, and power transitions independently from
  rule mode matching; initializes the actual lock state at startup; preserves
  the executed-block counter across loops, checkpoints, and continuations; and
  exposes per-run cancellation from cards, history, and the tray.
- rc-m2c binds thresholdless idle-end rules to the canonical idle group, advances
  idle phase from probe observations even when no rule matches, retries an
  uncertain startup lock probe, and never converts probe failure to locked.
- rc-m2d moves idle observation to a synchronous timer critical path and a
  separate dispatch pump, preserves thresholdless and repeated idle segments,
  records per-tick application traces, and maps locks only from
  `OpenInputDesktop`/`GetLastError` (`unlocked`, `locked`, or `unknown`).
- Release builds ignore all test-only arguments, paths, smoke modes, and event
  injection rather than only ignoring the event-hook switch.

### Limitations

- Program polling can miss very short-lived processes; audio and desktop power behavior depend on hardware/drivers.
- No wake timer, service, network, admin elevation, or catch-up while the app is closed.

## [1.1.0-m1] - 2026-12-05

### Added

- Searchable, categorized block palette and nested canvas with drag insertion lines, container drops, drag-out deletion, 5-level nesting, 100-block limit, copy/delete/undo/redo, and full keyboard commands.
- M1 actions 1–12 from DESIGN §21.2, including open file, power, file copy/move, text-file writes, clipboard, sound, and dialogs.
- Seven control-flow blocks: wait, repeat, for-each, if/else-if/else, menu, stop shortcut, and skip current iteration.
- Literal M1 conditions, branch routing, loop histories, and v1.4 unconditional skip-current-iteration semantics.
- Schema v3 persistence with lossless v1/v2 migration, byte-identical migration backup, deterministic re-migration, and rollback procedure.
- Five runnable templates and executable old-v2-rule open/edit/run smoke coverage.

### Safety

- Power is mandatory-confirm, has a 10-second timeout, supports 0–300 seconds delay, and is restricted to the final outer block.
- Unknown future block types invalidate execution without rewriting `rules.json`.
- M3 variables/data and M4 scripts or import/export remain absent.

## [1.0.0] - 2026-12-05

### Added

- WPF shortcut-style card editor with 1–5 ordered action steps.
- Five triggers: mounted USB volume, Wi-Fi SSID with explicit connection-only fallback, local time without catch-up, foreground application/window, and global hotkey with conflict detection.
- Five actions: open folder, safe program launch, lock workstation, default-output mute with timed/manual restore, and tray notification.
- Step reordering by drag, buttons, and Alt+Arrow; stop/continue failure policies; 15-second timeout; per-rule single-flight; globally serialized action execution.
- Three built-in templates, manual test, side-effect-free validation, independent run history, and three-state NotifyIcon tray.
- UTF-8 v2 data, v1.0 `actions` migration, atomic writes, corruption backup/recovery, monthly JSONL logging, privacy masking, and log rotation.

### Security

- Program execution uses `ProcessStartInfo.ArgumentList`, `UseShellExecute=false`, and rejects shell/script hosts.
- No network, upload, AI, or telemetry code paths.

### Known limitations

See `KNOWN_LIMITATIONS.md`. No final publish, EXE, ZIP, or acceptance claim is included in this engineering delivery.
