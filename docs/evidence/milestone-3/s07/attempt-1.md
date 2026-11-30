# S07 · Controlled model comparison · attempt 1 · implemented and verified

| Field | Recorded value |
|---|---|
| Slice / acceptance | **S07 / M3-07** (controlled model comparison across two routes in separate worktrees within a shared spend cap). Plan revision **M3-plan-r3**. |
| Claim (direct mode) | ZCode, single assistant, no native goals or scheduler on this host — this receipt is the assignment record. Base SHA `d7452ba3eff24b52f2b74fba86876b0f3feda289`. Claimed boundary: `ModelComparisonProtocol.cs`, `ModelComparisonRunner.cs`, `/compare` journal command + persistence, extended `--workflows` contracts, 6th Journey scenario, and denominator mutation guard. |
| Tested revision | **`1658ad47bb5648fb08c4599af993e429f8dc7d14`** ("Implement S07 controlled model comparison with isolated worktrees and /compare"). |
| Entry points | `dotnet run --project tests/ContractTests -- --workflows <fresh-directory>`; `eng/test-acceptance.ps1 -Evidence <fresh-directory>` (6 scenarios); `eng/test-policy-mutations.ps1 -MutationId compare-denominator-includes-failures`. |
| Expected / observed | Expected: run the same pinned baseline commit across two candidate routes in separate disposable Git worktrees within a shared token/spend cap; report sample size, acceptance rate (denominator includes failures), mean elapsed time, retries, human interventions, and cost per accepted result (marking unknown prices and zero-accepted cases without letting a fast failure win); persist via `/compare` across reopen. Observed: `--workflows` **21/21 PASS**; 6-scenario Journey **PASS** (`artifacts/evidence/manual/journey-s07-run.log`); `compare-denominator-includes-failures` mutant **killed** with passing baseline (`artifacts/evidence/M1/s07-mut-compare/policy-mutations.json`). |
| Register | **M3-07 row signed** (`1658ad47bb56` / `1658ad47bb56`). **7/14 M3 rows signed** (M3-05, M3-07, M3-08, M3-09, M3-12, M3-13, M3-14). |
| Next step | Implement **S01–S04 (M3-01..M3-04)** — supervision activation, worker recovery, parallel supervision caps, and crash-safe closure + final delivery drill. |
