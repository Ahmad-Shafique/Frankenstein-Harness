# D2 attempt 2 · offline Claude driver journey verified

- **Date:** 4 December 2026 (continuation of the same D2/01 claim; successor to the [recovery checkpoint](attempt-1.md), which is linked as its predecessor).
- **Mode/owner:** ZCode direct mode, integration owner resuming this ZCode-side claim directly on this host (`F:\Harnesses`). Per the user's directive no executor threads were dispatched and other workers' active claims (C1/02, N1/02) were not touched.
- **Plan revision:** M4-plan-r7. **Contract:** `M4/1`, manifest SHA-256 `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`.
- **Branch / base:** `m4/D2-01` at predecessor `3e462a5` (contract/mapping/native-ids committed; `driver.ts` + `transport.ts` preserved untracked per the recovery receipt).
- **Worktree:** `F:\Harnesses\m4-D2-01`.

## What this checkpoint adds

The recovery receipt named the first unfinished check: "the offline Claude driver journey … exercise start, submit and resume, then assert the native binding survives and a permission request returns to the originating thread. Record the test command and receipt." This checkpoint delivers exactly that.

- `integrations/t3/drivers/claude/run-vector-tests.mjs` — plain-Node offline vector runner (D1 runner pattern; `node:assert` only, no dependencies).
- `integrations/t3/drivers/claude/src/driver.ts`, `src/transport.ts` — the two preserved untracked sources, now committed unchanged (bytes preserved from the recovery capture; blobs `1e0d52e7…` / `c5ddb937…` per the predecessor receipt).

## Vectors (6, all against `ScriptedClaudeTransport`)

| Vector | Proves |
|---|---|
| identifiers | `resolveIdentity` binds the native session id and instance-scoped storage key; duplicate friendly names disambiguate; rename preserves ids; cross-account and revoked viewers are refused before any native id resolves |
| capabilities | instance descriptor's unavailable entries all carry reasons (`cross_harness_handoff` → `no_cross_harness_handoff_protocol`); route selection accepts a cataloged available model, refuses an uncataloged model (`model_not_in_catalog`), refuses a cancelled mid-run switch while keeping the in-flight recipient, and refuses revoked viewers — never silent substitution |
| cursor | `submitTurn` assigns strictly monotonic per-thread sequences from the caller's cursor; replay returns only the unseen suffix and is page-idempotent; a retention gap yields `resync_required` with `preserveLocalDraft: true` and no cursor advance |
| idempotency | the scripted permission request carries the originating thread key; first decision applies (`approval_granted` on the same thread); a retry of the same `commandId` replays the original receipt with zero second effect; acting on a cleared `decisionId` is a `stale_fence` rejection that leaves the request open |
| resume-by-native-id | a second adapter over the same native scope resumes by native session id (ownership `managed`, new segment, binding survives); a foreign session attaches as `attached_desktop`; a follow-up turn completes on the resumed session with one native turn id across the stream |
| interrupt | the `interrupt` command envelope applies through the shared path (group → `working`, cursor-advancing); an interrupted stream projects as `needs_attention` / `recovery_decision` |

## Commands and results

| Check | Command (cwd `F:\Harnesses\m4-D2-01`) | Result |
|---|---|---|
| Offline vectors | `F:\Tools\node\node.exe integrations/t3/drivers/claude/run-vector-tests.mjs` | **6 passed, 0 failed** |
| Mutation: replay claims effect | temporarily set `deduplicated: false, effectApplied: true` on the settled-replay receipt in `src/mapping.ts`, rerun | idempotency vector FAILS (`false == true`) — mutant killed; file restored via `git checkout --`, baseline re-verified 6/6 |
| TypeScript parse of the two previously untracked files | recovery receipt's `stripTypeScriptTypes` + `SourceTextModule` snippet | pass (predecessor recorded; sources are imported directly by the runner above on Node 26.13.1 type stripping, which re-proves parsing on the committed bytes) |

Node: v26.13.1 (`F:\Tools\node\node.exe`).

## Live-route readiness (checked this checkpoint)

- **Claude Code CLI is installed on this host:** `@anthropic-ai/claude-code@2.1.336` under `F:\Tools\node` (global prefix `F:\Tools\node\node-v26.13.1-win-x64`; `claude --version` → `2.1.336 (Claude Code)`).
- **It is not signed in:** `claude auth status` → `{"loggedIn": false, "authMethod": "none", "apiProvider": "firstParty"}` (4 December 2026). This reproduces exactly the live blocker recorded in `transport.ts` (OAuth browser wall). No credentials file exists under `C:\Users\Daemon\.claude`.
- **Exact unblock:** a one-time interactive `claude` sign-in on this host by the account owner (browser OAuth), then retry: `createClaudeAgentSdkTransport` (SDK rides the CLI's credentials) → start one short tagged native session, resolve one permission request, interrupt, resume by the native session UUID, verify the selected model on the next eligible turn. That journey signs M4-07; this receipt does not.

## Blockers and next check

- **Blocked (external):** Claude account sign-in for the live journey (above). Retry when the user signs the CLI in.
- **Unblocked (independent):** the offline binding is now vector-proven and ready to integrate. On integration, run this runner against the merged tip (command above). No dotnet surfaces are touched — the directory is plain Node sources with no solution registration.
- Two-device/read-position scenarios remain R1/N1 consumers of this binding and are not re-tested here.

## State for handback

- **Ready to integrate** at the tested commit below; reserved path `integrations/t3/drivers/claude/` has no main-side drift since `65bcee5` (verified 4 December). Predecessor: [attempt-1.md](attempt-1.md) (recovery checkpoint + bundle).
