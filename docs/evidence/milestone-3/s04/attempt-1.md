# S04 · Review, deliver and close · attempt 1 · implemented and verified

| Field | Recorded value |
|---|---|
| Slice / acceptance | **S04 / M3-04** (independent review reopening omitted requirements, crash-safe strategist-then-launcher closure, unrelated job preservation, final receipt & packaged CSV delivery). Plan revision **M3-plan-r3**. |
| Claim (direct mode) | ZCode, single assistant, direct mode. Claimed boundary: `ClosureReceipt`, `SupervisionPolicy.CloseBuild`, `--supervisor-s04` contracts, `supervisor-closure-pause-order` mutation, and combined packaged CSV delivery verification. |
| Tested revision | **`10e7b5e8476e74cb2f5352f66f72fb2561632a2d`**. |
| Entry points | `eng/verify.ps1 -Scope Focused -Check SupervisorS04`; `eng/test-policy-mutations.ps1 -MutationId supervisor-closure-pause-order`; final combined `eng/verify.ps1 -Scope Package`. |
| Expected / observed | Observed: `--supervisor-s04` **6/6 PASS** (`artifacts/evidence/M0/8534bd35b8df4de688d6771bec117a3b/manifest.json`) — independent F05 review rejects `complete` when usage example is omitted and reopens `usage-example`, accepts only when every criterion is cited on the exact commit, persists `closing` receipt before touching schedules, pauses strategist first and launcher last with exact 1 pause per job across mid-shutdown crash/resume, preserves unrelated goal's active job, keeps receipt open with retry action on lost readback, and records schedule inapplicability in direct mode; `supervisor-closure-pause-order` mutant **killed** with passing baseline (`artifacts/evidence/M1/s04-mut-order-2/policy-mutations.json`). |
| Register | **M3-04 row signed** (`10e7b5e8476e` / `10e7b5e8476e`). **11/14 M3 rows signed.** |
