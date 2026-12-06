# CustomTrigger v1.1.0 rc-m2c verification

Baseline: `9d575c33b5e62932087246968bb9e03b4c1d4355` on `v1.1-dev`.

Verified source candidate:
`0db2ab3ecfb37bc9ced6ad38f0ab4354aa11acec`.

Reviewer inputs read without modification:

- `C:\Users\alanc\.orca\bots\codex\M2-RC1-REPORT.md`, 12,348 bytes,
  SHA-256 `9fd0dd2484acc6df922799661497505a00cd4c77d81fc8eb4f76911927664cc3`
- `C:\Users\alanc\.orca\bots\codex\M2-RC2-REPORT.md`, 10,157 bytes,
  SHA-256 `b802ea6f34e06df977fbdcd97be9ea8a0f7b0a76fdc6bf7a9e61573f00a0f14a`

## Resolution verdicts

| Finding | Verdict | Direct evidence |
|---|---|---|
| V-051 / D-M2-05 | **PASS** | `M2 V-051 production idle start-end-start` executes the production watcher observation path three times through `EnvironmentTriggerWatcher` and `TriggerRouter`. The actual action sequence is `idle-start=1`, `idle-end=1`, `idle-start=2`; canonical state is `active -> idle -> active -> idle`. A thresholdless end-only regression also advances `idle -> active` and executes idle-end once despite having no start rule. |
| D-M2-06 | **PASS** | `M2 D-M2-06 lock probe unknown retry` forces the native fallback to return a zero `OpenInputDesktop` handle and observes `unknown`, then retries with a successful handle and observes `unlocked`. The failure causes no action; the successful observation causes no false unlock; explicit lock followed by the successful probe executes lock and unlock actions once each. |

## V-051 production watcher path

`IdleTriggerPolicy` resolves an idle-end rule without an explicit threshold to
the canonical group: the minimum explicit idle-start threshold, or 1 minute when
there is no start rule. The watcher and router use the same policy. The watcher
therefore submits the `active` observation at threshold 1 even when only the
start mode exists; `TriggerRouter` advances canonical idle phase before it
selects matching rules.

The regression uses a controllable `IEnvironmentStateProbe` with the real
`EnvironmentTriggerWatcher` and real `TriggerRouter`, then invokes
`ObserveIdleTimeAsync`, the same gated observation core used by the timer. It
does not mutate canonical state directly.

Actual sequence and assertions:

| Observation | Idle time | Canonical state | Executed action |
|---|---:|---|---|
| Initial | 0s | `active` | none |
| First idle segment | 66s | `idle` | idle-start #1 |
| Activity returns | 6s | `active` | idle-end #1 |
| Second idle segment | 66s | `idle` | idle-start #2 |
| End-only initial idle observation | 66s | `idle` | none, mode does not match |
| End-only activity return | 6s | `active` | idle-end #1 |

The assertions also require every recorded run to be `ok`; there is no
expected-vs-actual waiver or exception.

## D-M2-06 probe failure and retry

`WindowsEnvironmentStateProbe` now returns `unknown` when both WTS session
information and `OpenInputDesktop` cannot establish a state. The watcher does
not initialize or advance canonical lock state from `unknown`; the router
rejects unknown lock transitions defensively.

A pending probe failure is retried by the next watcher observation. The
regression sequence is:

1. `OpenInputDesktop` fails: direct result `unknown`; persisted state remains
   `unlocked`; run action count remains zero.
2. Next watcher observation succeeds: result `unlocked`; no false unlock action.
3. A known lock observation advances canonical state to `locked` and executes
   the lock rule once.
4. The successful probe observes `unlocked` and executes the unlock rule once.

## Limited matrix rerun

| Entry | Previous result | rc-m2c result | Evidence |
|---|---|---|---|
| V-051 | FAIL | **PASS** | `rc-m2c-matrix-rerun.txt`, `rc-m2c-headless-suite.txt` |
| D-M2-06 | open observation | **PASS** | `rc-m2c-matrix-rerun.txt`, `rc-m2c-headless-suite.txt` |
| M2 router state machines | PASS | **PASS** | `rc-m2c-matrix-rerun.txt` |
| V-052 / V-054 paired lock-power hook path | PASS | **PASS** | `M2 paired trigger transitions` in `rc-m2c-matrix-rerun.txt` |
| G2 Release isolation | PASS | **PASS** | `M2 Release test-control isolation` in `rc-m2c-matrix-rerun.txt` |
| V-042 loop/block limit | PASS | **PASS** | `M2 run/block limits, cancellation, and expiry` in full suite |
| Other prior passing entries | PASS | unchanged | Retained rc-m2 evidence; no source path dependency was changed |

## Commands and results

All commands ran from the `v1.1-dev` worktree.

```powershell
dotnet build CustomTrigger.slnx -c Debug
dotnet build CustomTrigger.slnx -c Release
dotnet run --project tests/CustomTrigger.Tests/CustomTrigger.Tests.csproj -c Release --no-build -- --headless
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts\verify-rc-m2c-static.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts\clean-rc-m2c-build.ps1
dotnet publish src\CustomTrigger\CustomTrigger.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=false -p:PublishTrimmed=false `
  -p:DebugType=None -p:DebugSymbols=false `
  -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
  -p:DeterministicSourcePaths=true -p:EnableSourceLink=false `
  -p:PublishRepositoryUrl=false `
  -p:IncludeSourceRevisionInInformationalVersion=false `
  -p:InformationalVersion=1.1.0 "-p:PathMap=<repo>=/source" `
  -o dist\CustomTrigger-v1.1.0-rc-m2c
Start-Process -FilePath dist\CustomTrigger-v1.1.0-rc-m2c\CustomTrigger.exe `
  -ArgumentList "--capture dist\CustomTrigger-v1.1.0-rc-m2c\captures --capture-commit 0db2ab3ecfb37bc9ced6ad38f0ab4354aa11acec" `
  -Wait -WindowStyle Hidden
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts\verify-rc-m2c-package.ps1 `
  -BuildCommit 0db2ab3ecfb37bc9ced6ad38f0ab4354aa11acec
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts\verify-rc-m2c-repro.ps1
```

- Debug build: PASS, 0 warnings, 0 errors.
- Release build: PASS, 0 warnings, 0 errors.
- Full Release headless suite: **105 passed, 0 failed, 1 deferred foreground**.
- Static verification: PASS for the new idle/lock contracts, inherited M2
  contracts, schema 3, Release isolation, frozen documents, and safety checks.
- The only deferred automated test is the existing M1 empty-state WPF smoke,
  intentionally skipped under `--headless`. No visible window was opened.

## Package and reproducibility

Package: `dist\CustomTrigger-v1.1.0-rc-m2c`

- Files: **501**
- `PACKAGE-MANIFEST.sha256`: **499 rows**
- `SHA256SUMS.txt`: **500 rows**
- Aggregate:
  `0f6e34bfbd3b3c21325a1785064257373679bdb1383a7970b5dd104c0232e26b`
- `CustomTrigger.exe`:
  `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346`
- `CustomTrigger.dll`:
  `3201d21553287886236668cd6cafccf4253d98b53731690ee26eb65ee179b9c5`
- `capture-metadata.json`:
  `c20fd479dc3f82528ee1b5eda57f8188c455464b0597212501488965ce4814f8`
- `PACKAGE-MANIFEST.sha256`:
  `7c0cee9bb6830077e0287e1a34cbc319ee3829e90ab99d3af057dbdb552c2ee2`
- `SHA256SUMS.txt`:
  `461b141db26cc23d4fb8d39b15db1a34e846c5499e5cc8cb41a8b1c4ceb4fadf`

Two independent deterministic publishes each contained **479 files**. Both
aggregate hashes were
`49ada3c5c91895c53a82d6db427ad184545950f48920a116f858d1f81bffec13`;
both EXE/DLL hashes matched the package, and `byte_identical=true`.

## Offscreen captures

Location: `dist\CustomTrigger-v1.1.0-rc-m2c\captures\`

| Capture | Size | PNG bytes | PNG SHA-256 |
|---|---:|---:|---|
| `01-main` | 1180x760 | 81,308 | `76295d7eb5647d0423eb3493787cfc2d5531c4c331b4da472128a01f990f3ed1` |
| `02-empty` | 1180x760 | 43,846 | `a298f1b4734e0ad82c785c96c3a94c9efa5241a78eb7064012cd6314aef56b46` |
| `03-editor-collapsed` | 1180x760 | 47,326 | `a8fe8c45e6419097a327e92b5f06f669746bc1cc6c7010dcd2f5e77a5ad36185` |
| `04-editor-expanded` | 1180x760 | 44,602 | `f47e7770fc86eb829bd84303b68b8a050de16f3fd31eafab9072b8d5aab57199` |
| `05-plus-panel` | 1180x760 | 82,562 | `91359df6b883bde097a93f968930e5bfc179654bd87fc4326ad396646c3969b5` |
| `06-history` | 1024x720 | 60,936 | `41f4cae959fda3e833faf1dcf1ecc3453303276455f729b137d5dff23d48fe8e` |
| `07-dialog` | 640x400 | 15,992 | `46d3566b65f6d59364f65fe9ccddca6ab7a9aca5630366fab94e8cc3f75e9051` |
| `08-toast` | 1180x760 | 56,723 | `7ae217905d0b4cfa0c2ddb6c8d0d4c84326cf564a24b1e0900a58263c6e62c47` |

`capture-metadata.json` records the candidate commit, eight offscreen
`RenderTargetBitmap` captures, dimensions, byte counts, and PNG hashes. The
harness's pre-existing `09-selected-frame` regression capture is retained but
is not one of the eight delivery captures.

## Deferred checks

- The existing foreground M1 empty-state smoke is deferred under the mandated
  headless policy.
- Physical lock/unlock, actual AC cable removal, Bluetooth endpoint switching,
  reboot, and boot-logon were not performed. No visible application window was
  opened or driven.
- `schemaVersion` remains 3. `TEST_PLAN.md`, `MAPPING.md`, `DESIGN.md`, and
  `VISUAL-DESIGN.md` are unchanged.
