# S09 · Explain visible desktop activity · attempt 1 · implemented and verified

| Field | Recorded value |
|---|---|
| Slice / acceptance | **S09 / M3-09** (explain visible desktop activity, takeover/reconnect, optional redacted playback, and PID/start-time run-owned cleanup). Plan revision **M3-plan-r3**. |
| Claim (direct mode) | ZCode, single assistant, no native goals or scheduler on this host — this receipt is the assignment record. Base SHA `0609785afaef715fc1dd4a76dc7e7f65a2061aab`. Claimed boundary: `DesktopActivityProtocol.cs`, `OwnedProcessTracker.cs`, journal activity projection + `/activity`, extended `--assistance-runtime` contracts, and cleanup mutation guard. |
| Tested revision | **`fecee0f3338b692fd098d1d46ff5a5e0f2c8be49`** ("Implement S09 visible desktop activity projection and PID/start-time cleanup"). |
| Entry points | `eng/verify.ps1 -Scope Focused -Check Assistance`; `eng/verify.ps1 -Scope Focused -Check AssistanceRuntime`; `eng/test-policy-mutations.ps1 -MutationId owned-process-cleanup-guard`. |
| Expected / observed | Expected: announce worker, requirement, app, reason, control owner, and authority scope before opening target; distinguish feature testing from cleanup; takeover and reconnect; optional redacted playback (masked secrets/paths, refused when disabled); real OS PID + creation-time verification terminating only run-owned processes on success and interruption while a user-owned sibling process survives. Observed: Focused `Assistance` **11/11 PASS** (`artifacts/evidence/M0/d40e58cb579c40d8aa372926af066072/manifest.json`); Focused `AssistanceRuntime` **15/15 PASS** (`artifacts/evidence/M0/57affa90604949e4bd417f07477dd371/manifest.json`); `owned-process-cleanup-guard` mutant **killed** with passing baseline (`artifacts/evidence/M1/s09-mut-cleanup/policy-mutations.json`). |
| Register | **M3-09 row signed** (`fecee0f3338b` / `fecee0f3338b`). **6/14 M3 rows signed** (M3-05, M3-08, M3-09, M3-12, M3-13, M3-14). |
| Next step | Implement **S07 (M3-07)** — controlled model comparison `/compare` across two routes in separate worktrees within a shared spend cap. |
