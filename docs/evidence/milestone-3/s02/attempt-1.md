# S02 · Recover an interrupted worker · attempt 1 · implemented and verified

| Field | Recorded value |
|---|---|
| Slice / acceptance | **S02 / M3-02** (durable worker leases, before-commit & after-commit recovery, surviving verifier adoption, stale generation refusal). Plan revision **M3-plan-r3**. |
| Claim (direct mode) | ZCode, single assistant, direct mode. Claimed boundary: `WorkerLeaseRecord`, `SupervisionPolicy.RecoverDeadWorker` / `AcceptWorkerResult`, `--supervisor-s02` contracts, `ProjectRecovery` regression, `supervisor-stale-generation-fence` mutation. |
| Tested revision | **`10e7b5e8476e74cb2f5352f66f72fb2561632a2d`**. |
| Entry points | `eng/verify.ps1 -Scope Focused -Check SupervisorS02`; `eng/verify.ps1 -Scope Focused -Check ProjectRecovery`; `eng/test-policy-mutations.ps1 -MutationId supervisor-stale-generation-fence`. |
| Expected / observed | Observed: `--supervisor-s02` **6/6 PASS** (`artifacts/evidence/M0/3b7ef16592804accab4a7d1b90336df2/manifest.json`) — real Git worktree before-commit crash preserves uncommitted file on disk across generation 1->2, supervisor-interruption replay is idempotent, returning stale generation-1 publication is refused, after-commit crash adopts surviving passing verifier receipt directly, unexcludable writer quarantines into fresh worktree; Focused `ProjectRecovery` **5/5 PASS** (`artifacts/evidence/M0/28a5ce0e1c1a41bf9ab7a33f50d9cae2/manifest.json`); `supervisor-stale-generation-fence` mutant **killed** with passing baseline (`artifacts/evidence/M1/s02-mut-gen/policy-mutations.json`). |
| Register | **M3-02 row signed** (`10e7b5e8476e` / `10e7b5e8476e`). |
