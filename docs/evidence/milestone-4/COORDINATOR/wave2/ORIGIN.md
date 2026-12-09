# Wave 2 lane origins (shared by all four managers)

Base: `main` `0cfaf88` (2026-12-09). Four lanes in parallel, one branch each,
one code manager each. Hermes coordinates only: it will not review diffs or run
your gate; your receipt is the record.

| Lane | Finding | Manager (model / effort) | Worker | Worktree | Branch | Write boundary |
|---|---|---|---|---|---|---|
| af07 | AF-07 receipts O(1), clone outside lock, command registry, multi-instance server | Codex Sol `gpt-6.2-sol` / high | `gpt-6-luna` / xhigh | /home/dev/work/af07 | m4/af07 | `src/Infrastructure/FixtureJournal/**`, `src/Coordinator/FixtureServer.cs`, FixtureJournal contract tests, that fix's guide |
| af16 | AF-16 ContractTests to xUnit, drop PASS scraping, no double M4 run, temp leaks | Codex Sol `gpt-6.2-sol` / high | `gpt-6-luna` / xhigh | /home/dev/work/af16 | m4/af16 | `tests/ContractTests/**`, `tests/M4ContractTests/**` (shared helpers only), `eng/verify-all.sh`, `eng/verify-linux.sh`, `Harness.sln`, test lines of `.github/workflows/ci.yml` |
| af21 | AF-21 evidence bloat, duplicate PNGs, attempt-log consolidation | Antigravity Neon High | Hydrogen Medium | /home/dev/work/af21 | m4/af21 | `docs/**` (non-code), `.gitignore`, `eng/check-evidence.sh` |
| af23 | AF-23 stale worktrees, `artifacts/`, `custom-harness` slugs | Antigravity Neon High | Hydrogen Medium | /home/dev/work/af23 | m4/af23 | worktree metadata, `artifacts/` (gitignored), `tests/ContractTests/SupervisorContracts.cs` only, `.gitignore` |

Rules for every manager:

- Prove your own binding from your startup receipt (`model:` / `reasoning
  effort:`); a tiered Antigravity id carries its own effort.
- Plan outside the repo first; the worker executes the plan and leaves changes
  uncommitted; you commit on your lane with a body (what / why / gate with exit
  codes), merge `--no-ff` into `main` only when your gate is green on the merged
  tree, push, write your receipt to
  `docs/evidence/milestone-4/COORDINATOR/wave2/<lane>.md` on the lane before
  merging.
- `main` moves concurrently. Rebase onto current `main` and re-run the gate on
  the rebased tree before merging. Never force-push.
- Never delete another lane's uncommitted work. Never touch files outside your
  boundary. If blocked on Windows/accounts/device, park that part and say so.
- Cross-lane file contacts to expect: af16 and af23 both touch
  `tests/ContractTests/SupervisorContracts.cs`; af07 and af16 both change what
  the gate prints/parses. Land af07 before af16 where possible; if af16 is
  ready first, keep its gate change compatible with af07's existing output.
- Finish with the handback block from your brief. No log streaming.
