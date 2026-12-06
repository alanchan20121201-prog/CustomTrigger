# Known Limitations — v1.3.0（觸發器輸出）

## Deliberately out of scope

- No installer, updater, cloud sync, telemetry, AI, or network feature is included.
- Conditional skip (「若 … → 跳過本輪」) is still not a block; the unconditional skip remains. Variables now exist, but the conditional variant was not part of M3's delivery.
- `.ctrule` exports every rule at once; per-rule selection is not implemented.

## Variables and data (M3)

- Variables live for one run only. A waiting run that resumes after a restart starts with an empty variable store; expressions that reference variables then fail with `variable_not_found`, and a `forEach` over an unresolvable list records `skipped(variable_lost)` for the remaining iterations.
- Values are limited to text (1 MB), number (double), boolean, list (10,000 items) and dictionary (1,000 keys). There are no dates, binary values, or nested type declarations.
- Names are 1–50 characters of letters, digits and underscore; at most 32 distinct variables per run.
- `previousOutput` is the previous block's output inside the same sequence; loop iterations do not propagate their output back to the parent sequence.
- Conditions compare numbers numerically, booleans as booleans, everything else as text. Ordering a number against non-numeric text fails the block with `type_error` instead of guessing.
- The condition editor offers the value menu (▾) on each operand; typing over an expression replaces it with a literal.
- Regular expressions use .NET syntax with a one-second timeout; catastrophic patterns fail with `regex_timeout`.

## Scripts (M4)

- Scripts are off by default. Both the global 「允許腳本積木」 setting and the per-rule consent must be set; otherwise the rule cannot be saved and the engine refuses to run it.
- Scripts run with the user's own token; there is no elevation, no service, and no UAC prompt. Scripts that need administrator rights fail.
- PowerShell runs with `-NoProfile -NonInteractive -ExecutionPolicy Bypass -File`; cmd runs with `/d /c`. Windows are hidden, stdout/stderr are capped at 64 KB each, and the timeout (15–600 seconds, default 60) kills the whole process tree.
- The full script body, exit code, duration and the first 2,000 characters of stdout are always written to the run log; this cannot be turned off.
- Scripts can read/write files, use the network and start programs with the user's permissions. CustomTrigger does not sandbox them.
- A rule with a script shows 「含腳本」 in red on its card; the consent checkbox lives in the script block's parameter panel.

## Import and export (M4)

- `.ctrule` files contain rules only: no logs, history, settings, or consent. Imported rules are always disabled, get new rule and block ids, never overwrite same-named rules, and lose script consent.
- Unknown block or trigger types in an imported file are rejected by validation; the file itself is not modified.
- Import/export only reads and writes local files. Exported files contain whatever the rules contain, including script bodies.

## Behaviour limits carried over from v1.1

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

## V-029 semantics

Skip Current Iteration is unconditional and has no hidden one-shot state. It skips only the remaining blocks in the current loop iteration, does not terminate the loop or shortcut, and is not a failure.

## Trigger outputs (v1.3)

- Outputs are a snapshot taken when the trigger fires. A resumed waiting run deliberately uses the snapshot, even if the SSID, power source, or foreground window has changed since.
- There is no free-form interpolation: a value is either a literal, a variable, a magic value, or one whole trigger reference. To build a path from a drive letter, use a text block with two parts.
- Wi-Fi names still depend on Windows location permission; `available=false` is expected there and the error says so. USB labels, audio friendly names, battery percentage, and app paths are hardware/driver dependent and report `has*`/`available` instead of inventing a value.
- Trigger output values are not written to the run log or exported `.ctrule`; the checkpoint keeps them in local plaintext for resume, is deleted on completion, and is swept after 30 days with the log cleaner.
- A checkpoint written before v1.3 has no snapshot; referencing an output then fails with `trigger_output_unavailable` rather than re-querying.

## Verification gaps

- The M3, M4, and v1.3 engine logic is covered by `tests/CustomTrigger.DataTests` (18 checks) and `tests/CustomTrigger.HeadlessTests` (17 checks, five of them v1.3).
- The WPF editor, settings dialog, import/export dialogs, real cmd/PowerShell execution, log files, and UAC behaviour still need a Windows pass with `tests/CustomTrigger.Tests`.
- The new value fields, variable menu, consent checkbox, and settings group have not had a Designer visual sign-off.

## Technical debt

- The editor is WPF code-behind; the new value editors follow the existing pattern.
- Variables are not written into run checkpoints; restoring them would change the checkpoint schema and is deferred.
- The condition editor has not been upgraded to the value-expression model.
