# CustomTrigger M1.5 rc8 verification

Candidate code: `1fd3ee6ccb39852cec656ebf8be4ee7524c8dbb9`

Evidence parent: `c3264c17012152b032ab97e13e4054d9a3e5298f`

rc7 candidate: `e22fd35b51c76a686837180da411951cba42911a`

## Root causes and fixes

### V-002 process isolation

The application used one machine-wide mutex and activation event,
`Local\CustomTrigger.1.1.0`, even when `--config` selected a different data
directory. The verifier already used a unique directory per case, but the
second process could still enter the single-instance branch and present a
dialog titled `CustomTrigger`. The full-run transcript consequently found the
same-title dialog instead of `RulesItems`; the standalone run started after the
first instance was gone and passed.

The mutex and activation event are now scoped by a stable SHA-256 prefix of the
normalized data-directory path. Smoke-test instances retain their per-process
suffix. Separate config directories therefore have separate live application
instances, while two launches against one data directory still provide normal
single-instance behavior. The verifier logs the isolated PID/config pair and
terminates only its owned process.

### V-003 ancestor realization

The old UIA expansion path queried the replacement tree immediately after
`InvokePattern.Invoke`. The product responded by clearing and rebuilding the
entire canvas, while the automation provider traversed the same changing WPF
tree. At depth one/two this deadlocked between WPF arrange
(`Visual.GetDpi`) and the UIA provider. The runtime stack was captured in
`artifacts/rc8-v003-managed-stack.txt`.

Expansion now has its own model event and updates the existing block card's
expanded body in place. Selection plus expansion is one notification
(`ExpandAndSelect`/`ToggleAndSelect`), so the invoked card's peer identity is
not replaced. Stable `Block.<id>` and `Editor.Sequence.*` automation IDs remain
unchanged. The deep verifier pre-realizes the explicit ancestor chain
`depth_0` through `depth_5` during editor construction, before UIA is queried,
then uses the real `Editor.Sequence.Block.depth_5.Body.0` peer for hit testing.
The previous bounded 30-node UIA failure dump remains in
`artifacts/g4-m15-review/run/drag-rc7-all.txt` and the standalone transcript.

### V-010 invalid-target geometry

The invalid target was correctly identified as
`Editor.Sequence.Block.invalid_container.Body.0`, the 4-DIP child-sequence
insertion marker inside the expanded Repeat. UIA returned that peer before WPF
had arranged it, so its `BoundingRectangle` was empty even though the target
identity was correct. The old helper immediately converted the rectangle into
a center point and threw.

The verifier now classifies peers as missing, layout-empty, layout-zero,
layout-nonfinite, offscreen-laid-out, or hittable. Before every drag hit test it
waits for a finite, nonzero, on-screen rectangle and repeats that check after
the grab. The expanded child area also has a nonzero minimum layout height.
This distinguishes transient 0x0 layout from an intentionally hidden element
after the drag ends.

## Changed files

| File | Lines | Change |
|---|---:|---|
| `src/CustomTrigger/App.xaml.cs` | 79-110, 705-712 | Data-directory instance scope for mutex and activation event. |
| `src/CustomTrigger/Infrastructure/AppPaths.cs` | 10, 50-55, 91 | Deterministic verifier expansion IDs. |
| `src/CustomTrigger/Editing/BlockEditorModel.cs` | 87, 111, 119-143 | Separate expansion notifications and combined select/toggle operations. |
| `src/CustomTrigger/RuleEditorWindow.xaml.cs` | 90-102, 160, 228-285, 1717-1724, 1813-1846, 1903, 1969 | Initial stable-ID expansion, incremental card updates, and nonzero child peer layout. |
| `tests/CustomTrigger.Tests/RC8AuditTests.cs` | 13-105 | Instance-scope, expansion-ID, deferred-update, and finite-layout regressions. |
| `tests/CustomTrigger.Tests/Program.cs` | 27-43, 94-97 | RC8 tests and packaged-capture mode. |
| `tools/verify-drag.ps1` | 94-162, 1001-1017, 1768-1770, 2921-3010, 3267-3276 | Rect-state classification, hittable waits, stable-ID initial expansion, subsets, and cleanup. |
| `scripts/clean-rc8-build.ps1` | all | Repository-bounded clean. |
| `scripts/verify-rc8-package.ps1` | all | rc8 manifest, captures, hashes, branch, and protected packages. |
| `scripts/verify-rc8-static.ps1` | all | rc8 source, selector, test, and XML contracts. |
| `BUILD-RELEASE.md` | rc8 section | Reproducible rc8 clean-publish procedure. |

## Focused foreground results

Every run started with zero CustomTrigger processes and ended with zero owned
processes. Each harness-owned config directory was removed in its `finally`
block.

| Run | Transcript | Result | Residual assertion |
|---|---|---|---|
| V-001 then V-002 | `evidence/rc8-foreground-v001-v002.txt` | PASS; V-001 PASS, V-002 PASS | Two distinct config/PID sessions; second main window exposed `RulesItems`; no process. |
| V-003 | `evidence/rc8-foreground-v003.txt` | PASS | Stable deepest target found; forbidden cursor; “最多 5 層”; structure unchanged `7 -> 7`. |
| V-010 | `evidence/rc8-foreground-v010.txt` | PASS | Target rect `x=427,y=546,w=1090,h=5`; forbidden cursor and visible reason; structure unchanged. |

`evidence/rc8-residual-checks.txt` records the final process count and focused
residual assertions. Four `%TEMP%\verify-drag-*` directories predate the final
confirmation or are from an interrupted diagnostic capture; names are random,
are never reused, and therefore cannot supply V-002 state.

## Build, test, and static results

- Release build: 0 warnings, 0 errors.
- Headless/unit/DLL suite: 83 passed, 0 failed, one foreground smoke deferred.
- RC8 regressions: instance isolation, deferred expansion, and deepest marker
  finite-layout checks pass.
- Static source/selector/AST/XML verification and AutomationId-only drag
  verifier: PASS.
- Evidence: `evidence/rc8-build-headless-verification.txt`,
  `evidence/rc8-static-verification.txt`,
  `evidence/rc8-drag-staticcheck.txt`.

## Reproducible package

Two independent clean publishes were byte-identical. Raw 498-file publish
aggregate `d4c68994af62aec4f70ad39b4e2f6c547dc8077f7667f56013f0eb996a4f1346`;
manifest differences: 0. Evidence: `evidence/rc8-reproducibility.txt`.

Final clean publish evidence:
`evidence/rc8-final-clean-publish.txt`.

Package: `dist/CustomTrigger-m15-rc8`

Final package aggregate (498 files, including captures and checksum files):
`5daa2a244037e7e63ca0fc78cd68fbb0fc32d328318b4add126173642859cf9e`

| File | SHA-256 |
|---|---|
| `CustomTrigger.exe` | `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346` |
| `CustomTrigger.dll` | `67e254bac0d674f837f7f303e1c4aca3ff2dd625527b67eb66777705b5d55647` |
| `PACKAGE-MANIFEST.sha256` | `f2e4816d01035068c71191fb269debcd0c661ad8f6ead012263aeb2b82c01091` |
| `SHA256SUMS.txt` | `8f7586516c5cd8d4a69d440501d4190166d1b4b5df7d18da9b0adc6771cd68b3` |

All eight PNG/TXT pairs are offscreen captures embedding candidate
`1fd3ee6ccb39`. Package verification recomputed both checksum files and
protected rc7 and every earlier package. Evidence:
`evidence/rc8-package-verification.txt`,
`evidence/rc8-packaged-capture-verification.txt`.

## Residual scope

The full acceptance matrix was intentionally not run. V-001, both V-004 cases,
and D-M15-03 retain their rc7 PASS results and source behavior. RC8 changes are
limited to instance naming, expansion rendering/notification, test-only stable
ID realization, and verifier geometry waits.
