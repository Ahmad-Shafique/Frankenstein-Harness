# Parallel handoff for F09 and F10

The [expansion register](EXPANSION-STATUS.md) is authoritative for feature status. The November 26 dispatch assigns two Luna Extra High workers. Both may publish verified slices to local `main` through the integration command below. Preserve the tested application package and its separate Milestone 1 sign-off.

| Worker | Worktree under the Harnesses workspace | Branch | Owned outcome |
|---|---|---|---|
| F09 · `LH09-26` | `L9` | `work/luna-f09` | Execution isolation, scoped access, cancellation, checkout integrity and Windows Docker evidence |
| F10 · `LH10-26` | `L10` | `work/luna-f10` | Scoped UI assistance, interruption and takeover, separate-worker continuity, reconnect and evidence |

## Resume points

- **F09.** Begin with the stopped builder’s two-file backend-disappearance patch, preserved at `5275fd5` and carried onto your branch. It is unqualified. Inspect and test it through the isolation contracts. Continue the [F09 acceptance example](CROSS-HARNESS-FEATURES.md) through a real execution boundary. Cover a permitted build, denial outside its grants, cancellation of its process tree, unchanged original checkout and a visible hold when the backend disappears. On 26 November the normal Windows account had a saved `desktop-linux` context, neither the context’s engine pipe nor the default engine pipe was available, the Docker CLI was absent from PATH and the standard install path, and WSL listed zero distributions. The workspace contains an installer. Reprobe when availability changes. Record any remaining real-engine test explicitly and continue other implementation and tests. Host installation and restarts are separate operator decisions.
- **F10.** Start from the merged assistance-session contracts and [F10 checkpoint](checkpoints/F10.md). Exercise a local controlled UI target through the normal assistance flow. Verify that user takeover stops input before the next action, a separate headless coding worker advances, stale observations after navigation are refused, transfers and sends respect explicit scopes, and reconnect restores the same paused interaction. Use disposable local fixtures for these checks. Record actual adapter and UI observations separately from journal-only assertions. F10 can proceed while F09 awaits Docker.

Own the corresponding contracts, adapters, mutation cases, checkpoint, and row of the register. In shared coordinator, journal, desktop, mutation or test registration files, edit only the portions for your feature. Use distinct test output and fixture paths under your own worktree. Keep worker branch history and uncommitted edits recoverable. If interrupted, record the last tested SHA, receipt, working diff, next action, and any external dependency in the feature checkpoint. Retrieve the historical fixtures only when the current evidence leaves an assertion open.

## Qualify and integrate

1. Read `AGENTS.md`, your feature checkpoint, and the feature plan. Test through the product entry point. Use focused red/green checks during implementation, integration and executable acceptance tests for the user journey, and mutation checks for important permissions, takeover, cancellation and replay guards. Keep the original requirements and Milestone 3 scope intact.
2. Commit a recoverable feature slice. Capture the full SHA. Run the pinned suite from the clean candidate, using the candidate’s own verifier. Keep this worktree free of checkpoint edits until it returns. Capture the receipt printed by the verifier.

   ```powershell
   $tested = git rev-parse HEAD
   ./eng/verify.ps1 -Scope Quick -Milestone M1 -ExpectedCommit $tested
   ```

3. Record the tested SHA, assertion and limitations in your checkpoint. For final acceptance, commit the relevant small manifest and outcome evidence under `docs/evidence/expansions/` and update your row in `docs/EXPANSION-STATUS.md`. Docs-only evidence commits can follow the tested SHA. A verified partial slice can be integrated with its row still in progress.
4. From your lane publish the candidate using the clean manifest and the `main-integration` checkout. The script serializes publishers, checks the receipt against the candidate and fast-forwards local `main`. If the other lane has moved `main`, incorporate it in your own branch, resolve overlapping edits there, run the pinned combined check and retry. If the publishing lock is temporarily busy, retry after the other publisher finishes. Preserve both rows and their evidence when resolving docs conflicts.

   ```powershell
   $candidate = git rev-parse HEAD
   ./eng/integrate-expansion.ps1 -Candidate $candidate -Manifest $receipt -MainWorktree ../main-integration
   ```

Use the absolute path of the printed manifest for `$receipt`. Close a row only after its full acceptance example has evidence and its commit is on `main`. Report tested and integrated SHAs, evidence paths, outstanding dependencies and the exact resume point. Update the shared handover by linking the register. Its dated snapshots are historical.
