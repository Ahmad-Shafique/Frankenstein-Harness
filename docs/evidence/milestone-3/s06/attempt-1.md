# S06 · Per-task environment readiness · attempt 1 · claimed

| Field | Recorded value |
|---|---|
| Slice / acceptance | **S06 / M3-06** (per-task environment readiness). Plan revision **M3-plan-r3**. |
| Base SHA | `641afeb…` (local `main`, clean tree; M3-05 and M3-13 signed). |
| Assignee | ZCode, **direct mode**, single assistant, no native goals on this host — this receipt is the claim record. |
| Claimed boundary | Readiness/admission contracts and probe adapters; the `/doctor` command over planned tasks; a journey scenario exercising Docker-down plus a healthy disposable pipe. The affected Docker qualification ("restore Docker and repeat the failed probe") stays **blocked** until Docker Desktop exists on this host — recorded, not worked around. |
| Design notes | Probes are harmless (engine query, in-process disposable named-pipe round trip), run under the coordinator's identity (recorded as user@machine), never install or change host state, and redact credential material and host paths from receipts. A failed required-isolation probe holds only its own task while independent tasks stay runnable, with an explicit retry condition. |
| Status | **claimed — implementation in progress.** |
| Next check | `dotnet run --project tests/ContractTests -- --doctor <fresh-directory>` after build. |
