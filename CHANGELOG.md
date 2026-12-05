# Changelog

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
