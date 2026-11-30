# S13 · Inspect Git changes in context · attempt 1 · claimed

| Field | Recorded value |
|---|---|
| Slice / acceptance | **S13 / M3-13** (inspect Git changes in context). Plan revision **M3-plan-r3**. |
| Base SHA | `594b5ef…` (local `main`, clean tree; S05/M3-05 signed at `fb9d857…`). |
| Assignee | ZCode, **direct mode**, single assistant, no native goals on this host — this receipt is the claim record. |
| Claimed boundary | Read-only worktree query, bounded result, and the real two-worktree Git fixture in Infrastructure/ContractTests; `/changes` command for the selected project scope. WPF consumption of scope/paths/status/patch is **not claimed** here — S14b is the sole integration owner for WPF Changes bindings (runbook S13/S14b boundary). |
| Design notes | Query runs every git invocation under `--no-optional-locks` so inspection cannot touch the index or refs; scope identity = worktree root, branch (or detached HEAD label), HEAD commit; the patch is one whole-worktree comparison vs HEAD and is labelled as such (T3 adaptation row); results are bounded (entry cap + diff byte cap with truncation note); unsupported scopes (task worktrees) reply as unsupported, not silently. |
| Status | **claimed — implementation in progress.** |
| Next check | `dotnet run --project tests/ContractTests -- --git-changes <fresh-directory>` after build. |
