# V-021 environment attribution

Collected 2026-12-06 on CustomTrigger `v1.1-dev`.

## Revisions

- Released baseline `v1.1.0-M1.5`: `62429c1436f757cdfa7c1628aa8b5ea0d266c46d`
- Candidate HEAD before this evidence commit: `741b81995b932ae96eadcb5640fd412f860083ed`

## M2 Git scope

`git diff v1.1.0-M1.5..HEAD --stat` reports 2,101 files changed,
25,090 insertions, and 214 deletions. The full stat includes the committed
self-contained rc-m2 through rc-m2d package trees. Source plus tests account
for 37 files, 6,130 insertions, and 208 deletions.

`git diff v1.1.0-M1.5..HEAD --stat -- src/CustomTrigger/Execution` reports:

```text
.../Execution/CheckpointRecoveryService.cs         |  43 ++
src/CustomTrigger/Execution/FifoAsyncLock.cs       |  65 ++
src/CustomTrigger/Execution/RuleExecutionService.cs | 764 ++++++++++++++++++++-
src/CustomTrigger/Execution/RunCheckpointStore.cs  | 202 ++++++
src/CustomTrigger/Execution/TriggerRouter.cs       | 336 +++++++--
5 files changed, 1338 insertions(+), 72 deletions(-)
```

The targeted clipboard diff produced no output:

```powershell
git diff v1.1.0-M1.5..HEAD -- `
  src/CustomTrigger/Actions/DefaultStepActionRunner.cs `
  src/CustomTrigger/Actions/ActionContracts.cs `
  tests/CustomTrigger.Tests/M1Tests.cs `
  src/CustomTrigger/Services/PrivacyMasker.cs `
  src/CustomTrigger/Editing/BlockCatalog.cs
```

Every clipboard-relevant blob is byte-identical between M1.5 and candidate HEAD:

| Path | Blob at M1.5 and HEAD |
|---|---|
| `src/CustomTrigger/Actions/DefaultStepActionRunner.cs` | `3e3799a8161cbbf5de4287a88fdf4bd7f18ababf` |
| `src/CustomTrigger/Actions/ActionContracts.cs` | `1815bbd40fc298cdd253a9fbd78ad1512aaa3de7` |
| `tests/CustomTrigger.Tests/M1Tests.cs` | `6d161708647e09b4b50799b45878ea8a53036ac8` |
| `src/CustomTrigger/Services/PrivacyMasker.cs` | `728344d1e5ee39287ebf422d87537b8a7184d174` |
| `src/CustomTrigger/Editing/BlockCatalog.cs` | `cab817cc4c73af6e13a957a6df114e919152e8a4` |

`DefaultStepActionRunner.cs` contains `WindowsClipboardController` and the
clipboard action. `M1Tests.cs` contains V-021's real system-clipboard checks.
M2 did not modify either implementation or test.

## Headless rerun

The rerun completed on 2026-12-06 at approximately 08:40:37-08:40:41
(`+08:00`) with:

```text
AUTOMATED TESTS: 106 passed, 1 failed, 1 deferred foreground
FAILED: V-021 clipboard privacy: OpenClipboard failed
(0x800401D0 CLIPBRD_E_CANT_OPEN)
```

The application trace was regenerated at
`2026-12-06T08:40:37.6941318+08:00`; the dispatch-failure trace completed at
08:40:40. No `CustomTrigger` process remained afterward.

A direct `Get-Clipboard -Raw` probe was attempted 20 times over approximately
five seconds; all 20 failed. V-021 is therefore **BLOCKED (environment)**,
not a product failure.

## Release-note text

> V-021 clipboard privacy: BLOCKED by the host operating-system clipboard and
> signed as an environment exception, not a product failure. A 2026-12-06
> rerun produced 106 passed / 1 blocked / 1 deferred because all direct
> `Get-Clipboard` probes also failed with `CLIPBRD_E_CANT_OPEN`. M2 did not
> modify the clipboard action, controller, privacy masker, or V-021 test:
> their Git blobs are byte-identical to `v1.1.0-M1.5`. The same release also
> carries the signed physical-lock exception: actual `LockWorkStation` testing
> could not leave the input desktop on this host; all deterministic
> OpenInputDesktop/GetLastError mapping branches pass, while V-052 actual
> secure-desktop acceptance remains explicitly unclaimed.
