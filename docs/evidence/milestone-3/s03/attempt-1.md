# S03 · Supervise parallel work · attempt 1 · implemented and verified

| Field | Recorded value |
|---|---|
| Slice / acceptance | **S03 / M3-03** (worker caps 1..20, pending/productive/blocked separation, overlapping wakes, competing worktrees, budget cap, quota reset). Plan revision **M3-plan-r3**. |
| Claim (direct mode) | ZCode, single assistant, direct mode. Claimed boundary: `SupervisionPolicy.Wake` / `ConfirmWorkerSetup`, `--supervisor-s03` contracts, `supervisor-budget-cap-gate` mutation. |
| Tested revision | **`10e7b5e8476e74cb2f5352f66f72fb2561632a2d`** (eng-only mutation warning fix at `6a64adb…`, product source identical). |
| Entry points | `eng/verify.ps1 -Scope Focused -Check SupervisorS03`; `eng/test-policy-mutations.ps1 -MutationId supervisor-budget-cap-gate`. |
| Expected / observed | Observed: `--supervisor-s03` **7/7 PASS** (`artifacts/evidence/M0/ffc56d2df51249909cd88ec804bdd2e5/manifest.json`) — cap 1 admits 1, cap 20 admits 20 (`PeakWorkers == 20`), overlapping wakes produce 0 duplicates, productive/pending/blocked counts reported separately, competing exclusive resources serialize while independent tasks advance, budget cap blocks over-budget admission, quota exhaustion parks until reset and resumes once; `supervisor-budget-cap-gate` mutant **killed** with passing baseline (`artifacts/evidence/M1/s03-mut-budget-2/policy-mutations.json`). |
| Register | **M3-03 row signed** (`10e7b5e8476e` / `10e7b5e8476e`). |
