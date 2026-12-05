# Changelog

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
