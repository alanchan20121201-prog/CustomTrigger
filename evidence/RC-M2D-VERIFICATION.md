# CustomTrigger v1.1.0 rc-m2d verification

Candidate source: `b2aed09` on `v1.1-dev`.

rc-m2d replaces the gated, awaited idle observation path with a
synchronous timer observation and a separate fire-and-forget dispatch
pump. It also removes WTS from lock detection and maps only
`OpenInputDesktop` plus `GetLastError` as `unlocked`, `locked`, or
`unknown`. Schema version 3 and the frozen v1.6 visual/M1/M1.5
contracts are unchanged.

## Verdicts

| Entry | Verdict | Scope |
|---|---|---|
| V-051 | **PASS** | Production watcher and application lifecycle produce start/end/start actions at cumulative counts 1/1/2; canonical phase is active -> idle -> active -> idle; end-only and second-segment behavior pass. |
| D-M2-06 | **BLOCKED** | Success, ACCESS_DENIED, unknown-error, retry, close-handle, and no-false-route regressions pass. Actual locked-desktop acceptance could not be observed on this host. |
| V-052 | **BLOCKED** | Paired synthetic lock/unlock transitions and the real unlocked startup probe pass. Actual locked-desktop acceptance remains unverified. |

The lock block is an environment limitation, not an expected-vs-actual
exception and not a synthetic PASS. `LockWorkStation` returned success, but
the input desktop remained `Default` through a four-second post-request
observation.

## Architecture

- The real `System.Threading.Timer` callback `TickIdle` synchronously reads
  idle time, advances the canonical one-minute active/idle machine, records
  a trace, and performs a nonblocking channel write. It awaits no gate,
  router, rule evaluation, or action execution.
- `IdleDispatchPump` owns all awaited rule dispatch. An exception or failed
  action is traced/logged and the pump continues with later observations.
- Canonical phase depends only on observed idle seconds. Rule thresholds are
  advanced independently per threshold group; thresholdless end-only rules
  use the one-minute canonical boundary instead of a start-rule-derived group.
- Idle transition cooldowns are bypassed so a later real idle segment is not
  suppressed by the previous segment.
- Lock decisions call only `OpenInputDesktop`. A nonzero handle closes with
  `CloseDesktop` and maps unlocked. A zero handle plus error 5 maps locked;
  every other failure maps unknown. Unknown never mutates state or dispatches.

## Application-layer V-051 proof

The test starts `TriggerCoordinator` on an STA/WPF Dispatcher lifecycle
thread, with the real application timer, production router and execution
service, real `DefaultStepActionRunner`, and real
`RuleExecutionService.RuleExecuted` publication. Only the idle-seconds
probe is scripted. The first idle-start action deliberately contains a
one-second wait.

- Canonical sequence: **active -> idle -> active -> idle**
- Successful action counts: **idle-start #1 = 1, idle-end #1 = 1, idle-start #2 = 2** (cumulative)
- Application log: `idle-start` / `idle-end` / `idle-start`
- Timer ticks observed before the deliberately slow first action completed: **104**
- Main trace errors: **0**
- Failure-isolation ticks after the failing action completed: **72**
- Full main trace artifact: `evidence/rc-m2d-idle-app-trace.json`
- Full failure trace artifact: `evidence/rc-m2d-idle-dispatch-failure.json`

Failure isolation uses the production action path with a write target that
is intentionally a directory. That action is recorded as failed, later
timer observations continue, and a second idle segment is dispatched.

## Full per-tick application trace

Each row below is one real timer observation. `matches` lists the rule
results returned through the application publish path; `none` means the
idle observation event transitioned no rule.

| Seq | Timestamp | Idle s | Phase | Transition | Queued | Event | Matches | Dispatch error |
|---:|---|---:|---|---|---|---|---|---|
| 1 | 2026-12-06T08:36:45.3650504+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 2 | 2026-12-06T08:36:45.3799139+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 3 | 2026-12-06T08:36:45.4113026+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 4 | 2026-12-06T08:36:45.4274677+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 5 | 2026-12-06T08:36:45.4435459+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 6 | 2026-12-06T08:36:45.4750158+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 7 | 2026-12-06T08:36:45.4901221+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 8 | 2026-12-06T08:36:45.5056712+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 9 | 2026-12-06T08:36:45.5213616+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 10 | 2026-12-06T08:36:45.5528814+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 11 | 2026-12-06T08:36:45.5688794+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 12 | 2026-12-06T08:36:45.5841425+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 13 | 2026-12-06T08:36:45.6014156+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 14 | 2026-12-06T08:36:45.6328939+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 15 | 2026-12-06T08:36:45.6555209+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 16 | 2026-12-06T08:36:45.6631371+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 17 | 2026-12-06T08:36:45.6946766+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 18 | 2026-12-06T08:36:45.7111280+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 19 | 2026-12-06T08:36:45.7266359+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 20 | 2026-12-06T08:36:45.7415201+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 21 | 2026-12-06T08:36:45.7760306+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 22 | 2026-12-06T08:36:45.7910388+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 23 | 2026-12-06T08:36:45.8058702+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 24 | 2026-12-06T08:36:45.8224416+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 25 | 2026-12-06T08:36:45.8543272+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 26 | 2026-12-06T08:36:45.8695422+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 27 | 2026-12-06T08:36:45.8849395+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 28 | 2026-12-06T08:36:45.9003835+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 29 | 2026-12-06T08:36:45.9308492+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 30 | 2026-12-06T08:36:45.9465313+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 31 | 2026-12-06T08:36:45.9792142+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 32 | 2026-12-06T08:36:45.9925001+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 33 | 2026-12-06T08:36:46.0082275+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 34 | 2026-12-06T08:36:46.0232196+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 35 | 2026-12-06T08:36:46.0545791+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 36 | 2026-12-06T08:36:46.0706111+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 37 | 2026-12-06T08:36:46.0864644+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 38 | 2026-12-06T08:36:46.1023643+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 39 | 2026-12-06T08:36:46.1339971+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 40 | 2026-12-06T08:36:46.1499864+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 41 | 2026-12-06T08:36:46.1657703+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 42 | 2026-12-06T08:36:46.1812241+08:00 | 0.000 | active | active -> active | true | idle | none |  |
| 43 | 2026-12-06T08:36:46.2122003+08:00 | 66.000 | idle | active -> idle | true | idle | r_m2d_idle_start=ok |  |
| 44 | 2026-12-06T08:36:46.2283032+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 45 | 2026-12-06T08:36:46.2431797+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 46 | 2026-12-06T08:36:46.2752278+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 47 | 2026-12-06T08:36:46.2912227+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 48 | 2026-12-06T08:36:46.3065926+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 49 | 2026-12-06T08:36:46.3219952+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 50 | 2026-12-06T08:36:46.3538740+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 51 | 2026-12-06T08:36:46.3683160+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 52 | 2026-12-06T08:36:46.3845006+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 53 | 2026-12-06T08:36:46.4157357+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 54 | 2026-12-06T08:36:46.4315011+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 55 | 2026-12-06T08:36:46.4475975+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 56 | 2026-12-06T08:36:46.4626455+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 57 | 2026-12-06T08:36:46.4940768+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 58 | 2026-12-06T08:36:46.5095927+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 59 | 2026-12-06T08:36:46.5246763+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 60 | 2026-12-06T08:36:46.5561587+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 61 | 2026-12-06T08:36:46.5711134+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 62 | 2026-12-06T08:36:46.5866859+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 63 | 2026-12-06T08:36:46.6025143+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 64 | 2026-12-06T08:36:46.6345259+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 65 | 2026-12-06T08:36:46.6506281+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 66 | 2026-12-06T08:36:46.6681180+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 67 | 2026-12-06T08:36:46.6807182+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 68 | 2026-12-06T08:36:46.7115900+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 69 | 2026-12-06T08:36:46.7271853+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 70 | 2026-12-06T08:36:46.7432146+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 71 | 2026-12-06T08:36:46.7752920+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 72 | 2026-12-06T08:36:46.7912347+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 73 | 2026-12-06T08:36:46.8064740+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 74 | 2026-12-06T08:36:46.8219669+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 75 | 2026-12-06T08:36:46.8533926+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 76 | 2026-12-06T08:36:46.8693312+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 77 | 2026-12-06T08:36:46.8853015+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 78 | 2026-12-06T08:36:46.9162504+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 79 | 2026-12-06T08:36:46.9316470+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 80 | 2026-12-06T08:36:46.9473012+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 81 | 2026-12-06T08:36:46.9637343+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 82 | 2026-12-06T08:36:46.9951519+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 83 | 2026-12-06T08:36:47.0116185+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 84 | 2026-12-06T08:36:47.0257092+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 85 | 2026-12-06T08:36:47.0413842+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 86 | 2026-12-06T08:36:47.0735688+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 87 | 2026-12-06T08:36:47.0893767+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 88 | 2026-12-06T08:36:47.1049346+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 89 | 2026-12-06T08:36:47.1365621+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 90 | 2026-12-06T08:36:47.1512657+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 91 | 2026-12-06T08:36:47.1673677+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 92 | 2026-12-06T08:36:47.1834000+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 93 | 2026-12-06T08:36:47.2149234+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 94 | 2026-12-06T08:36:47.2308813+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 95 | 2026-12-06T08:36:47.2470863+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 96 | 2026-12-06T08:36:47.2622053+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 97 | 2026-12-06T08:36:47.2938454+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 98 | 2026-12-06T08:36:47.3095105+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 99 | 2026-12-06T08:36:47.3265220+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 100 | 2026-12-06T08:36:47.3409560+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 101 | 2026-12-06T08:36:47.3720727+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 102 | 2026-12-06T08:36:47.3878525+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 103 | 2026-12-06T08:36:47.4029817+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 104 | 2026-12-06T08:36:47.4348717+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 105 | 2026-12-06T08:36:47.4507782+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 106 | 2026-12-06T08:36:47.4669237+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 107 | 2026-12-06T08:36:47.4825326+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 108 | 2026-12-06T08:36:47.5139897+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 109 | 2026-12-06T08:36:47.5301149+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 110 | 2026-12-06T08:36:47.5456308+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 111 | 2026-12-06T08:36:47.5614643+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 112 | 2026-12-06T08:36:47.5918565+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 113 | 2026-12-06T08:36:47.6078153+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 114 | 2026-12-06T08:36:47.6235734+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 115 | 2026-12-06T08:36:47.6468911+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 116 | 2026-12-06T08:36:47.6701477+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 117 | 2026-12-06T08:36:47.6859722+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 118 | 2026-12-06T08:36:47.7016228+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 119 | 2026-12-06T08:36:47.7331605+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 120 | 2026-12-06T08:36:47.7492057+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 121 | 2026-12-06T08:36:47.7666174+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 122 | 2026-12-06T08:36:47.7804060+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 123 | 2026-12-06T08:36:47.8124006+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 124 | 2026-12-06T08:36:47.8284394+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 125 | 2026-12-06T08:36:47.8441252+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 126 | 2026-12-06T08:36:47.8615864+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 127 | 2026-12-06T08:36:47.8904484+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 128 | 2026-12-06T08:36:47.9059745+08:00 | 6.000 | active | idle -> active | true | idle | r_m2d_idle_end=ok |  |
| 129 | 2026-12-06T08:36:47.9215317+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 130 | 2026-12-06T08:36:47.9532963+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 131 | 2026-12-06T08:36:47.9685401+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 132 | 2026-12-06T08:36:47.9862287+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 133 | 2026-12-06T08:36:48.0163049+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 134 | 2026-12-06T08:36:48.0320337+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 135 | 2026-12-06T08:36:48.0476377+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 136 | 2026-12-06T08:36:48.0632789+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 137 | 2026-12-06T08:36:48.0934850+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 138 | 2026-12-06T08:36:48.1093807+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 139 | 2026-12-06T08:36:48.1246699+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 140 | 2026-12-06T08:36:48.1553328+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 141 | 2026-12-06T08:36:48.1707773+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 142 | 2026-12-06T08:36:48.1867948+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 143 | 2026-12-06T08:36:48.2024003+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 144 | 2026-12-06T08:36:48.2332471+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 145 | 2026-12-06T08:36:48.2486485+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 146 | 2026-12-06T08:36:48.2640963+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 147 | 2026-12-06T08:36:48.2960704+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 148 | 2026-12-06T08:36:48.3117619+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 149 | 2026-12-06T08:36:48.3274001+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 150 | 2026-12-06T08:36:48.3429047+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 151 | 2026-12-06T08:36:48.3751262+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 152 | 2026-12-06T08:36:48.3908327+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 153 | 2026-12-06T08:36:48.4072762+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 154 | 2026-12-06T08:36:48.4231641+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 155 | 2026-12-06T08:36:48.4540197+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 156 | 2026-12-06T08:36:48.4697619+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 157 | 2026-12-06T08:36:48.4858923+08:00 | 6.000 | active | active -> active | true | idle | none |  |
| 158 | 2026-12-06T08:36:48.5026123+08:00 | 66.000 | idle | active -> idle | true | idle | r_m2d_idle_start=ok |  |
| 159 | 2026-12-06T08:36:48.5334543+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 160 | 2026-12-06T08:36:48.5487717+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 161 | 2026-12-06T08:36:48.5651646+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 162 | 2026-12-06T08:36:48.5824414+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 163 | 2026-12-06T08:36:48.6130211+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 164 | 2026-12-06T08:36:48.6296418+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 165 | 2026-12-06T08:36:48.6448256+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 166 | 2026-12-06T08:36:48.6607739+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 167 | 2026-12-06T08:36:48.6920036+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 168 | 2026-12-06T08:36:48.7076086+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 169 | 2026-12-06T08:36:48.7224835+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 170 | 2026-12-06T08:36:48.7547054+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 171 | 2026-12-06T08:36:48.7702089+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 172 | 2026-12-06T08:36:48.7852036+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 173 | 2026-12-06T08:36:48.8011977+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 174 | 2026-12-06T08:36:48.8323921+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 175 | 2026-12-06T08:36:48.8481903+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 176 | 2026-12-06T08:36:48.8633041+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 177 | 2026-12-06T08:36:48.8950887+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 178 | 2026-12-06T08:36:48.9200046+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 179 | 2026-12-06T08:36:48.9258167+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 180 | 2026-12-06T08:36:48.9407063+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 181 | 2026-12-06T08:36:48.9725658+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 182 | 2026-12-06T08:36:48.9872253+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 183 | 2026-12-06T08:36:49.0029122+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 184 | 2026-12-06T08:36:49.0375999+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 185 | 2026-12-06T08:36:49.0489099+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 186 | 2026-12-06T08:36:49.0650086+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 187 | 2026-12-06T08:36:49.0809519+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 188 | 2026-12-06T08:36:49.1129707+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 189 | 2026-12-06T08:36:49.1289506+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 190 | 2026-12-06T08:36:49.1484147+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 191 | 2026-12-06T08:36:49.1605079+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 192 | 2026-12-06T08:36:49.1924878+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 193 | 2026-12-06T08:36:49.2099152+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 194 | 2026-12-06T08:36:49.2237826+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 195 | 2026-12-06T08:36:49.2554528+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 196 | 2026-12-06T08:36:49.2714515+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 197 | 2026-12-06T08:36:49.2874823+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 198 | 2026-12-06T08:36:49.3025848+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 199 | 2026-12-06T08:36:49.3348435+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 200 | 2026-12-06T08:36:49.3507242+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 201 | 2026-12-06T08:36:49.3667082+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 202 | 2026-12-06T08:36:49.3829203+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 203 | 2026-12-06T08:36:49.4140352+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 204 | 2026-12-06T08:36:49.4287792+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 205 | 2026-12-06T08:36:49.4467102+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 206 | 2026-12-06T08:36:49.4609488+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 207 | 2026-12-06T08:36:49.4916531+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 208 | 2026-12-06T08:36:49.5078422+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 209 | 2026-12-06T08:36:49.5236861+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 210 | 2026-12-06T08:36:49.5548423+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 211 | 2026-12-06T08:36:49.5704231+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 212 | 2026-12-06T08:36:49.5862519+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 213 | 2026-12-06T08:36:49.6069621+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 214 | 2026-12-06T08:36:49.6344895+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 215 | 2026-12-06T08:36:49.6492424+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 216 | 2026-12-06T08:36:49.6655754+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 217 | 2026-12-06T08:36:49.6966893+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 218 | 2026-12-06T08:36:49.7123021+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 219 | 2026-12-06T08:36:49.7276885+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 220 | 2026-12-06T08:36:49.7438153+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |
| 221 | 2026-12-06T08:36:49.7742705+08:00 | 66.000 | idle | idle -> idle | true | idle | none |  |

Full failure-isolation trace summary:

| Seq | Timestamp | Idle s | Phase | Queued | Matches | Dispatch error |
|---:|---|---:|---|---|---|---|
| 1 | 2026-12-06T08:36:29.0209437+08:00 | 0.000 | active | true | none |  |
| 2 | 2026-12-06T08:36:29.0367102+08:00 | 0.000 | active | true | none |  |
| 3 | 2026-12-06T08:36:29.0525493+08:00 | 0.000 | active | true | none |  |
| 4 | 2026-12-06T08:36:29.0828603+08:00 | 0.000 | active | true | none |  |
| 5 | 2026-12-06T08:36:29.0988724+08:00 | 0.000 | active | true | none |  |
| 6 | 2026-12-06T08:36:29.1140956+08:00 | 0.000 | active | true | none |  |
| 7 | 2026-12-06T08:36:29.1458054+08:00 | 0.000 | active | true | none |  |
| 8 | 2026-12-06T08:36:29.1626110+08:00 | 0.000 | active | true | none |  |
| 9 | 2026-12-06T08:36:29.1776689+08:00 | 0.000 | active | true | none |  |
| 10 | 2026-12-06T08:36:29.1936418+08:00 | 0.000 | active | true | none |  |
| 11 | 2026-12-06T08:36:29.2246809+08:00 | 0.000 | active | true | none |  |
| 12 | 2026-12-06T08:36:29.2397215+08:00 | 0.000 | active | true | none |  |
| 13 | 2026-12-06T08:36:29.2557305+08:00 | 0.000 | active | true | none |  |
| 14 | 2026-12-06T08:36:29.2860390+08:00 | 0.000 | active | true | none |  |
| 15 | 2026-12-06T08:36:29.3022057+08:00 | 0.000 | active | true | none |  |
| 16 | 2026-12-06T08:36:29.3175146+08:00 | 0.000 | active | true | none |  |
| 17 | 2026-12-06T08:36:29.3329691+08:00 | 0.000 | active | true | none |  |
| 18 | 2026-12-06T08:36:29.3649035+08:00 | 0.000 | active | true | none |  |
| 19 | 2026-12-06T08:36:29.3812659+08:00 | 0.000 | active | true | none |  |
| 20 | 2026-12-06T08:36:29.3963850+08:00 | 0.000 | active | true | none |  |
| 21 | 2026-12-06T08:36:29.4131491+08:00 | 0.000 | active | true | none |  |
| 22 | 2026-12-06T08:36:29.4428656+08:00 | 0.000 | active | true | none |  |
| 23 | 2026-12-06T08:36:29.4591374+08:00 | 0.000 | active | true | none |  |
| 24 | 2026-12-06T08:36:29.4748853+08:00 | 0.000 | active | true | none |  |
| 25 | 2026-12-06T08:36:29.5067110+08:00 | 0.000 | active | true | none |  |
| 26 | 2026-12-06T08:36:29.5225358+08:00 | 0.000 | active | true | none |  |
| 27 | 2026-12-06T08:36:29.5384751+08:00 | 0.000 | active | true | none |  |
| 28 | 2026-12-06T08:36:29.5549162+08:00 | 0.000 | active | true | none |  |
| 29 | 2026-12-06T08:36:29.5860662+08:00 | 0.000 | active | true | none |  |
| 30 | 2026-12-06T08:36:29.6015011+08:00 | 0.000 | active | true | none |  |
| 31 | 2026-12-06T08:36:29.6171238+08:00 | 0.000 | active | true | none |  |
| 32 | 2026-12-06T08:36:29.6330347+08:00 | 0.000 | active | true | none |  |
| 33 | 2026-12-06T08:36:29.6664629+08:00 | 0.000 | active | true | none |  |
| 34 | 2026-12-06T08:36:29.6879796+08:00 | 0.000 | active | true | none |  |
| 35 | 2026-12-06T08:36:29.6958729+08:00 | 0.000 | active | true | none |  |
| 36 | 2026-12-06T08:36:29.7119125+08:00 | 0.000 | active | true | none |  |
| 37 | 2026-12-06T08:36:29.7436043+08:00 | 0.000 | active | true | none |  |
| 38 | 2026-12-06T08:36:29.7599279+08:00 | 0.000 | active | true | none |  |
| 39 | 2026-12-06T08:36:29.7763937+08:00 | 0.000 | active | true | none |  |
| 40 | 2026-12-06T08:36:29.8079729+08:00 | 0.000 | active | true | none |  |
| 41 | 2026-12-06T08:36:29.8221283+08:00 | 0.000 | active | true | none |  |
| 42 | 2026-12-06T08:36:29.8391050+08:00 | 0.000 | active | true | none |  |
| 43 | 2026-12-06T08:36:29.8530931+08:00 | 0.000 | active | true | none |  |
| 44 | 2026-12-06T08:36:29.8847850+08:00 | 0.000 | active | true | none |  |
| 45 | 2026-12-06T08:36:29.9003282+08:00 | 0.000 | active | true | none |  |
| 46 | 2026-12-06T08:36:29.9152462+08:00 | 66.000 | idle | true | r_m2d_failing_start=failed | r_m2d_failing_start:failed:failed |
| 47 | 2026-12-06T08:36:29.9465399+08:00 | 66.000 | idle | true | none |  |
| 48 | 2026-12-06T08:36:29.9624607+08:00 | 66.000 | idle | true | none |  |
| 49 | 2026-12-06T08:36:29.9788304+08:00 | 66.000 | idle | true | none |  |
| 50 | 2026-12-06T08:36:29.9931857+08:00 | 66.000 | idle | true | none |  |
| 51 | 2026-12-06T08:36:30.0247830+08:00 | 66.000 | idle | true | none |  |
| 52 | 2026-12-06T08:36:30.0405924+08:00 | 66.000 | idle | true | none |  |
| 53 | 2026-12-06T08:36:30.0558492+08:00 | 66.000 | idle | true | none |  |
| 54 | 2026-12-06T08:36:30.0720070+08:00 | 66.000 | idle | true | none |  |
| 55 | 2026-12-06T08:36:30.1039110+08:00 | 66.000 | idle | true | none |  |
| 56 | 2026-12-06T08:36:30.1199724+08:00 | 66.000 | idle | true | none |  |
| 57 | 2026-12-06T08:36:30.1353554+08:00 | 66.000 | idle | true | none |  |
| 58 | 2026-12-06T08:36:30.1660819+08:00 | 66.000 | idle | true | none |  |
| 59 | 2026-12-06T08:36:30.1946528+08:00 | 66.000 | idle | true | none |  |
| 60 | 2026-12-06T08:36:30.1976116+08:00 | 66.000 | idle | true | none |  |
| 61 | 2026-12-06T08:36:30.2277723+08:00 | 66.000 | idle | true | none |  |
| 62 | 2026-12-06T08:36:30.2437336+08:00 | 66.000 | idle | true | none |  |
| 63 | 2026-12-06T08:36:30.2590072+08:00 | 66.000 | idle | true | none |  |
| 64 | 2026-12-06T08:36:30.2900274+08:00 | 66.000 | idle | true | none |  |
| 65 | 2026-12-06T08:36:30.3054734+08:00 | 66.000 | idle | true | none |  |
| 66 | 2026-12-06T08:36:30.3209591+08:00 | 66.000 | idle | true | none |  |
| 67 | 2026-12-06T08:36:30.3368005+08:00 | 66.000 | idle | true | none |  |
| 68 | 2026-12-06T08:36:30.3677723+08:00 | 66.000 | idle | true | none |  |
| 69 | 2026-12-06T08:36:30.3837105+08:00 | 66.000 | idle | true | none |  |
| 70 | 2026-12-06T08:36:30.3993967+08:00 | 66.000 | idle | true | none |  |
| 71 | 2026-12-06T08:36:30.4310005+08:00 | 66.000 | idle | true | none |  |
| 72 | 2026-12-06T08:36:30.4461655+08:00 | 66.000 | idle | true | none |  |
| 73 | 2026-12-06T08:36:30.4610874+08:00 | 66.000 | idle | true | none |  |
| 74 | 2026-12-06T08:36:30.4767408+08:00 | 66.000 | idle | true | none |  |
| 75 | 2026-12-06T08:36:30.5126721+08:00 | 66.000 | idle | true | none |  |
| 76 | 2026-12-06T08:36:30.5241664+08:00 | 66.000 | idle | true | none |  |
| 77 | 2026-12-06T08:36:30.5398177+08:00 | 66.000 | idle | true | none |  |
| 78 | 2026-12-06T08:36:30.5714989+08:00 | 66.000 | idle | true | none |  |
| 79 | 2026-12-06T08:36:30.5873013+08:00 | 66.000 | idle | true | none |  |
| 80 | 2026-12-06T08:36:30.6032987+08:00 | 66.000 | idle | true | none |  |
| 81 | 2026-12-06T08:36:30.6190988+08:00 | 66.000 | idle | true | none |  |
| 82 | 2026-12-06T08:36:30.6507593+08:00 | 66.000 | idle | true | none |  |
| 83 | 2026-12-06T08:36:30.6689810+08:00 | 66.000 | idle | true | none |  |
| 84 | 2026-12-06T08:36:30.6819315+08:00 | 66.000 | idle | true | none |  |
| 85 | 2026-12-06T08:36:30.7047374+08:00 | 66.000 | idle | true | none |  |
| 86 | 2026-12-06T08:36:30.7283042+08:00 | 66.000 | idle | true | none |  |
| 87 | 2026-12-06T08:36:30.7442763+08:00 | 66.000 | idle | true | none |  |
| 88 | 2026-12-06T08:36:30.7592411+08:00 | 66.000 | idle | true | none |  |
| 89 | 2026-12-06T08:36:30.7909958+08:00 | 66.000 | idle | true | none |  |
| 90 | 2026-12-06T08:36:30.8062465+08:00 | 6.000 | active | true | none |  |
| 91 | 2026-12-06T08:36:30.8220601+08:00 | 6.000 | active | true | none |  |
| 92 | 2026-12-06T08:36:30.8374127+08:00 | 6.000 | active | true | none |  |
| 93 | 2026-12-06T08:36:30.8681461+08:00 | 6.000 | active | true | none |  |
| 94 | 2026-12-06T08:36:30.8838116+08:00 | 6.000 | active | true | none |  |
| 95 | 2026-12-06T08:36:30.8986084+08:00 | 6.000 | active | true | none |  |
| 96 | 2026-12-06T08:36:30.9286979+08:00 | 6.000 | active | true | none |  |
| 97 | 2026-12-06T08:36:30.9440602+08:00 | 6.000 | active | true | none |  |
| 98 | 2026-12-06T08:36:30.9595852+08:00 | 6.000 | active | true | none |  |
| 99 | 2026-12-06T08:36:30.9759110+08:00 | 6.000 | active | true | none |  |
| 100 | 2026-12-06T08:36:31.0078723+08:00 | 6.000 | active | true | none |  |
| 101 | 2026-12-06T08:36:31.0235047+08:00 | 6.000 | active | true | none |  |
| 102 | 2026-12-06T08:36:31.0392739+08:00 | 6.000 | active | true | none |  |
| 103 | 2026-12-06T08:36:31.0708383+08:00 | 6.000 | active | true | none |  |
| 104 | 2026-12-06T08:36:31.0858885+08:00 | 6.000 | active | true | none |  |
| 105 | 2026-12-06T08:36:31.1015815+08:00 | 6.000 | active | true | none |  |
| 106 | 2026-12-06T08:36:31.1179546+08:00 | 6.000 | active | true | none |  |
| 107 | 2026-12-06T08:36:31.1498010+08:00 | 6.000 | active | true | none |  |
| 108 | 2026-12-06T08:36:31.1659668+08:00 | 6.000 | active | true | none |  |
| 109 | 2026-12-06T08:36:31.1821858+08:00 | 6.000 | active | true | none |  |
| 110 | 2026-12-06T08:36:31.2044425+08:00 | 66.000 | idle | true | r_m2d_failing_start=failed | r_m2d_failing_start:failed:failed |
| 111 | 2026-12-06T08:36:31.2293314+08:00 | 66.000 | idle | true | none |  |
| 112 | 2026-12-06T08:36:31.2454068+08:00 | 66.000 | idle | true | none |  |
| 113 | 2026-12-06T08:36:31.2612246+08:00 | 66.000 | idle | true | none |  |
| 114 | 2026-12-06T08:36:31.2777614+08:00 | 66.000 | idle | true | none |  |
| 115 | 2026-12-06T08:36:31.3089443+08:00 | 66.000 | idle | true | none |  |
| 116 | 2026-12-06T08:36:31.3249331+08:00 | 66.000 | idle | true | none |  |
| 117 | 2026-12-06T08:36:31.3401205+08:00 | 66.000 | idle | true | none |  |
| 118 | 2026-12-06T08:36:31.3717774+08:00 | 66.000 | idle | true | none |  |
| 119 | 2026-12-06T08:36:31.3879589+08:00 | 66.000 | idle | true | none |  |
| 120 | 2026-12-06T08:36:31.4037286+08:00 | 66.000 | idle | true | none |  |
| 121 | 2026-12-06T08:36:31.4196419+08:00 | 66.000 | idle | true | none |  |
| 122 | 2026-12-06T08:36:31.4357299+08:00 | 66.000 | idle | true | none |  |

## Actual lock observations

Normal unlocked startup (production probe):

```text
state=unlocked
OpenInputDesktop=0x0000000000000310; GetLastError=0; CloseDesktop=true
```

Actual lock request on this host (retained as BLOCKED evidence):

```text
request_succeeded=true
request_error=0
before_state=unlocked
OpenInputDesktop=0x000000000000030C; GetLastError=0; CloseDesktop=true
after_state=unlocked
OpenInputDesktop=0x0000000000000314; GetLastError=0; CloseDesktop=true
input_desktop_name=Default
post_request_wait_seconds=4
```

The separate diagnostic in `evidence/rc-m2d-lock-desktop-diagnostic.txt`
confirms the post-request desktop remained named `Default`. This host could
not enter the locked secure-desktop state needed to produce the required
real ACCESS_DENIED/error-5 observation. V-052 is therefore not claimed PASS.

## D-M2-06 branch regression

| Branch | Observed | Verdict |
|---|---|---|
| Success handle | `unlocked`; returned handle closed successfully | PASS |
| Failure + error 5 | `locked` | PASS |
| Failure + other error (87) | `unknown` | PASS |
| Unknown while unlocked | no action, retry possible | PASS |
| Unknown while locked | canonical state stays locked; no unlock action | PASS |
| Retry unlocks | exactly one unlock action | PASS |
| Actual locked desktop | input desktop remained Default after successful lock request | BLOCKED |

## V-052 regression

`M2 paired trigger transitions` passes the paired state and action path.
`M2 V-052 / D-M2-06 OpenInputDesktop mapping and unknown retry` passes the
success/ACCESS_DENIED/unknown mapping and unknown retry branches. Actual
locked-desktop acceptance remains blocked as described above.

## Build and test results

- Debug solution build: 0 warnings, 0 errors (`evidence/rc-m2d-debug-build.txt`).
- Release solution build: 0 warnings, 0 errors (`evidence/rc-m2d-release-build.txt`).
- Full Release headless suite: AUTOMATED TESTS: 106 passed, 1 failed, 1 deferred foreground
- Unrelated environment failure retained: V-021 clipboard privacy;
  `OpenClipboard` returned `CLIPBRD_E_CANT_OPEN` (out-of-harness Win32 last error 5).
- V-021 failure was reproduced outside the harness as
  `OpenClipboard` Win32 error 5 after the lock attempt; it is unrelated to
  the corrected path and was not waived as a PASS.
- Deferred foreground: M1 WPF smoke (`--headless`).
- Focused matrix: 4 focused test entries passed
  (`evidence/rc-m2d-matrix-rerun.txt`).
- Static verification: PASS: rc-m2d canonical timer/trace, nonblocking dispatch, OpenInputDesktop-only lock mapping, schema 3, frozen docs, and safety contracts
- Changed-file formatter verification: PASS (`dotnet format ... --include`).
- Repository-wide formatter baseline: not clean; hundreds of pre-existing
  whitespace findings remain outside this task and were not mass-rewritten.

Commands:

```powershell
dotnet build CustomTrigger.slnx -c Debug --no-restore
dotnet build CustomTrigger.slnx -c Release --no-restore
dotnet run --project tests/CustomTrigger.Tests/CustomTrigger.Tests.csproj -c Release --no-build -- --headless
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/verify-rc-m2d-static.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/verify-rc-m2d-repro.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/verify-rc-m2d-package.ps1 -BuildCommit <source-commit>
```

## Package

- Path: `dist/CustomTrigger-v1.1.0-rc-m2d`
- Files: **499**
- Package aggregate SHA-256:
  `ef02200c6e9567420704b944f0327ed7559d160281bf01f7d26df4ede1426c7b`
- EXE SHA-256:
  `64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346`
- DLL SHA-256:
  `7d166fdb72eb5661b0c57945d8ba3d902d387956da98d36a9a99656ee8a54675`
- Captures: **8** standard offscreen PNG/TXT pairs with
  `capture-metadata.json`; schema version 3; no data, font, or symbol files.
- Capture metadata build source commit: `b2aed09684800e26535688c6e255759fb12c6480`

| Capture | PNG SHA-256 | Size |
|---|---|---|
| 01-main | `76295d7eb5647d0423eb3493787cfc2d5531c4c331b4da472128a01f990f3ed1` | 1180x760 |
| 02-empty | `a298f1b4734e0ad82c785c96c3a94c9efa5241a78eb7064012cd6314aef56b46` | 1180x760 |
| 03-editor-collapsed | `a8fe8c45e6419097a327e92b5f06f669746bc1cc6c7010dcd2f5e77a5ad36185` | 1180x760 |
| 04-editor-expanded | `f47e7770fc86eb829bd84303b68b8a050de16f3fd31eafab9072b8d5aab57199` | 1180x760 |
| 05-plus-panel | `91359df6b883bde097a93f968930e5bfc179654bd87fc4326ad396646c3969b5` | 1180x760 |
| 06-history | `41f4cae959fda3e833faf1dcf1ecc3453303276455f729b137d5dff23d48fe8e` | 1024x720 |
| 07-dialog | `46d3566b65f6d59364f65fe9ccddca6ab7a9aca5630366fab94e8cc3f75e9051` | 640x400 |
| 08-toast | `7ae217905d0b4cfa0c2ddb6c8d0d4c84326cf564a24b1e0900a58263c6e62c47` | 1180x760 |

Independent reproducibility:

```text
run_a_files=479
run_b_files=479
run_a_aggregate=6294034159face4caf4dae5116597f6f5e28cf70929e9c8a896b991b4a3c3a22
run_b_aggregate=6294034159face4caf4dae5116597f6f5e28cf70929e9c8a896b991b4a3c3a22
run_a_exe_sha256=64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346
run_b_exe_sha256=64410f9193eb1a2ae3e0c0034323df2d8e0546952acf71c4c7ff1143fbc82346
run_a_dll_sha256=7d166fdb72eb5661b0c57945d8ba3d902d387956da98d36a9a99656ee8a54675
run_b_dll_sha256=7d166fdb72eb5661b0c57945d8ba3d902d387956da98d36a9a99656ee8a54675
byte_identical=true
```

## Deferred items

- Actual locked-desktop acceptance for D-M2-06/V-052 is BLOCKED on this host.
- Foreground M1 WPF smoke is deferred by `--headless`.
- V-021 clipboard privacy remains a host clipboard-access failure after the
  lock attempt; it is outside the requested V-051/D-M2-06/V-052 changes.

No tag, GitHub Release, or publication was created.
