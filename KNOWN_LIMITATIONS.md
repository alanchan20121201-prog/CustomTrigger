# Known Limitations and Technical Debt

This document is the engineering handoff for G2. Reviewer must independently execute the formal test plan; nothing here declares acceptance.

## Product limitations

- USB P0 recognizes only mounted volumes with a drive letter. MTP devices, unallocated/encrypted volumes, and devices without a drive letter are logged as skipped.
- Wi-Fi SSID availability depends on Windows location permission. Without an SSID, the trigger explicitly degrades to connection-state detection and cannot distinguish target SSIDs.
- Time triggers do not catch up after shutdown or sleep. Missed schedule occurrences are recorded and never executed later.
- Application triggering observes foreground/window changes, not arbitrary background process creation.
- Global hotkeys work only while CustomTrigger is running and can be unavailable because another process or Windows owns the combination.
- Windows Focus Assist / Do Not Disturb can suppress a system-tray notification even though the action was sent successfully. The execution history therefore records success while the notification may be absent from the notification center; this is expected Windows behavior, not a rule failure.
- Mute controls the current default playback endpoint. Audio-device switching after the action can make the mute state appear inconsistent.
- v1 has no rollback. Programs, folders, notifications, lock state, and mute changes have real side effects.
- `untilManual` mute has no persisted cross-session timer/state object; after exiting, restore it through Windows volume controls or start the app and use tray "cancel mute".

## Verification gaps

- Unit-style automated tests cover core logic with fakes; physical USB, Wi-Fi location-permission, sleep/wake, audio hardware, defender, clean machine, and UAC scenarios still require Reviewer execution.
- The WPF smoke test verifies process startup and main-window visibility only. It deliberately does not invoke lock, mute, program launch, or other side effects.
- No final `dotnet publish`, EXE, ZIP, code-signing, Defender scan, or clean-machine test was performed in this task by instruction.
- A non-developer first-use walkthrough has not been performed.

## Technical debt

- UI is code-behind rather than a full MVVM/DI composition root. It is functional and testable at service boundaries but less modular for large future UI growth.
- USB identification is driven by volume-arrival messages and `DriveInfo`; Windows does not expose a stable "this volume came from USB" check without more device-topology work.
- The Wi-Fi poll reads the connected network list through WLAN API and falls back to interface state. Detailed permission diagnostics vary by Windows build.
- The single logger lock lives in one process. Multiple CustomTrigger instances are prevented by a named mutex.
- Log rotation and retention are tested with smaller/test hookable paths only where practical; the formal 5 MB/30-day boundary still needs Reviewer validation.
- No installer, updater, multi-language UI, exporter/importer, conditions, variables, or cross-device sync is included.
