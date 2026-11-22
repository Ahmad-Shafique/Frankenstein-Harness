# Implementation workspace

Verify the root with `git rev-parse --show-toplevel`. Read the handover, build state, and latest checkpoint before resuming. Inspect Git status and worktrees. Keep vendor files outside the repository.

Choose one open assertion from `docs/RELEASE-STATUS.md` and run the smallest check that exercises it. From the root, use `eng/verify.ps1 -Scope Focused -Check ProjectPlanning`, `Policy`, or `ContextWindow` for changes covered by those contracts. For other changes run the affected contract or fixture directly. Group related fixes before running the cumulative milestone or broad Quick suite.

At a checkpoint record the assertion exercised, tested commit and dirty state, receipt path, and next open assertion or blocker. On resumption inspect the receipt and working diff. Reuse completed Release automation for the same candidate and package through `eng/release-acceptance.ps1`; the commands are in the README under Verification scopes.

For original-target closeout, read the shared `../handover/RELEASE-CLOSEOUT.md` when available. Start with its designated candidate, next assertion, and latest receipt. Use one clean candidate for the planner launch, broad Release suite, and packaged observations. Run focused checks during fixes. Release includes the broad checks, so a separate Quick pass on the same inputs is unnecessary. Report the change in signed original rows out of 14, supporting artifacts out of 2, and the first failed or pending check. Identify the exact prerequisite and continue independent checks whenever one observation is blocked.
