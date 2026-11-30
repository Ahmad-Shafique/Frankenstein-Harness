# S01 · Observe and activate supervision · attempt 1 · implemented and verified

| Field | Recorded value |
|---|---|
| Slice / acceptance | **S01 / M3-01** (profile activation, two-job readback verification, observation-only mode, duplicate-wake zero-call guard). Plan revision **M3-plan-r3**. |
| Claim (direct mode) | ZCode, single assistant, no native goals or scheduler on this host — this receipt is the assignment record. Base SHA `149ae0268177053bcdbaa942c652…`. Claimed boundary: `SupervisorProtocol.cs` activation & observation-only policy, `SupervisionStore.cs` + `MockSchedulerHost`, `--supervisor-s01` contracts. |
| Tested revision | **`10e7b5e8476e74cb2f5352f66f72fb2561632a2d`** ("Implement S01-S04 unattended supervision, worker recovery, parallel caps, and crash-safe closure"). |
| Entry points | `eng/verify.ps1 -Scope Focused -Check SupervisorS01`. |
| Expected / observed | Expected: declining starts 0 jobs/workers/calls; rejecting one-job configuration; binding mismatch holds in `initializing`; half-setup interruption reconciles to exactly 2 verified jobs (5-hour Astra High strategist + 30-minute Luna Extra High launcher); corrupt readback holds until clean readback; observation-only and duplicate/paused wakes cost 0 model calls and 0 worker starts. Observed: **8/8 PASS**; Focused manifest `artifacts/evidence/M0/1086f8677c20413bb0e83f841702b2be/manifest.json`. |
| Fixture / adapter / packaged | **Fixture + disposable two-job mock scheduler.** Codex live-host binding qualification requires a Codex host. |
| Register | **M3-01 row signed** (`10e7b5e8476e` / `10e7b5e8476e`). |
