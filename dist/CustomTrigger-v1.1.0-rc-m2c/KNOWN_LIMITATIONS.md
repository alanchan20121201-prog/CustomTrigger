# Known Limitations — v1.1.0 M2

## Deliberately out of scope

- M3 variables, magic variables, data types, JSON/regex/string/list/dictionary blocks, and conditional skip are not in this build. M1 conditions use literal operands only.
- M4 scripts and `.ctrule` import/export are not in this build. The palette shows these categories greyed out with an explanation.
- No installer, updater, cloud sync, telemetry, AI, or network feature is included.

## Behavior limits

- USB recognizes mounted volumes with a drive letter. MTP and unsupported/encrypted devices are skipped.
- Wi-Fi SSID availability depends on Windows location permission; without it, detection degrades to connection state.
- Time triggers do not catch up after sleep or shutdown.
- Application triggers observe foreground/window changes, not background process creation.
- Process start/stop triggers poll every 2 seconds; programs shorter than one polling interval can be missed.
- Resume waits survive restart, but there is no wake timer and no Windows service. The app cannot wake a sleeping PC or run while it is closed.
- Global hotkeys work only while CustomTrigger is running and can conflict with Windows or another application.
- Focus Assist can suppress a tray notification while the action is still recorded as sent successfully.
- Mute controls the current default playback device. Switching devices may make state appear inconsistent.
- Audio-device connect/disconnect depends on the driver publishing default-endpoint notifications. Unsupported drivers produce a visible `skipped(device_unsupported)` result.
- Desktops without a battery never trigger the battery mode; this is not reported as an error.
- At most three enabled folder-change rules are allowed globally. Folder events use a 5-second debounce and are not queued while the app is closed.
- `untilManual` mute is not restored automatically after the process exits or Windows restarts.
- Lock, power, copied/moved files, written files, clipboard changes, sound, and dialog choices have real side effects. There is no rollback.
- Power tests use sign-out/logout only. Automated tests use a recording power controller and never invoke shutdown.

## V-029 semantics

Skip Current Iteration is unconditional and has no hidden one-shot state. It skips only the remaining blocks in the current loop iteration, does not terminate the loop or shortcut, and is not a failure. Conditional skip waits for M3 variables.

## Platform verification still requiring a human or physical environment

- Actual audio-device switching, 30-minute wall-clock mute restoration, and physical power-source transitions.
- Physical USB, Wi-Fi location permission, sleep/wake, display lock, and UAC behavior.
- Windows SmartScreen/Defender reputation and clean-machine launch.
- The owner’s acceptance on their Windows hardware.

## Technical debt

- The editor is WPF code-behind. Service and editor-model tests cover deterministic behavior, while the package smoke exercises real window construction and old-rule editing.
- No installer, updater, scheduler service, code signing, or release publication is part of this M1 handoff.
