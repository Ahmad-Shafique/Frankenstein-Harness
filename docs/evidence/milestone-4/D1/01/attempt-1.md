# D1 attempt 1 · Codex driver binding — offline stage verified

- **Date:** 4 December 2026 (checkpoint continuation of the `0a75804` claim).
- **Mode/owner:** ZCode direct mode, integration owner executing this card directly on this host (`F:\Harnesses`). No executor threads were dispatched for this attempt; per the user's directive this coordinator does not capture other workers' active claims (C1/02 and N1/02 were left untouched).
- **Plan revision:** M4-plan-r7. **Contract:** `M4/1`, manifest SHA-256 `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`.
- **Branch / base:** `m4/D1-01`, claim base `057a9df`; predecessor stage 3–4 commit `a96eaff` (Codex M4/1 driver adapter, offline app-server stub, 8/8 offline vectors).
- **Worktree:** `F:\Harnesses\m4-D1-01`. Clean before this checkpoint except this attempt's own edits (see below).

## Scope of this checkpoint

The ledger row D1/01 recorded committed stage 3–4 sources with "no attempt receipt or native live pass yet; next: review/run vectors, checkpoint receipt". This checkpoint does exactly that: reviews the binding, reruns and extends the offline vectors, and records the attempt receipt. The live Codex journey remains open with a precise prerequisite.

## Source provenance

- `integrations/t3/drivers/codex/codex-driver.ts` (649 lines) — JSON-RPC over stdio binding for `codex app-server`: start/attach by native id, idempotent `submitTurn` by `commandId`, per-thread cursor + replay pages, approval-request mapping (never auto-approves), `interrupt()` via `turn/interrupt`, model catalog with mandatory unavailability reasons, instance descriptor per K0 capabilities.
- `integrations/t3/drivers/codex/codex-app-server-stub.ts` — scripted offline stub speaking the same framing/method surface.
- `integrations/t3/drivers/codex/m4-types.ts` — M4/1 envelope types (thread binding, driver event, turn receipt, model/instance descriptors).
- `integrations/t3/drivers/codex/run-vector-tests.mjs` — plain-Node K0 vector runner (no dependencies, `node:assert` only; U1/P1 runner pattern).
- Wire provenance: method names verified against the pinned T3 checkout at `F:\Harnesses\vendor\t3code` (pin `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb`), `packages/effect-codex-app-server/src/_generated/meta.gen.ts`: `thread/start`, `thread/resume`, `thread/read`, `turn/start`, `turn/interrupt`, `turn/completed`, `model/list`, `item/agentMessage/delta`, `item/completed`, `item/{commandExecution,fileChange,permissions}/requestApproval` all exist upstream at the pin; framing is newline-delimited JSON-RPC per `packages/effect-codex-app-server/src/protocol.ts`.

## Change in this checkpoint

- Added a ninth offline vector `interrupt: turn/interrupt records an M4 interruption and the thread stays usable` to `run-vector-tests.mjs`. The runbook D1 journey is start → approve → interrupt → resume; interrupt was the only journey step without a vector. The vector asserts exactly one `turn_interrupted` event ordered after prior events, and that the thread keeps accepting turns afterwards with no duplicate interruption events.

## Commands and results

| Check | Command (cwd `F:\Harnesses\m4-D1-01`) | Result |
|---|---|---|
| Offline vectors (as committed at `a96eaff`) | `F:\Tools\node\node.exe integrations/t3/drivers/codex/run-vector-tests.mjs` | 8 passed, 0 failed (reproduced before this checkpoint's edit) |
| Offline vectors (with interrupt vector) | same command | **9 passed, 0 failed** |

Node: v26.13.1 (`F:\Tools\node\node.exe`). No build step required (Node type stripping; package declares no runtime dependencies).

## Native and device observations

- **None live.** All results are against the scripted offline stub; no real `codex` process, account, or native session/turn correlation was exercised in this checkpoint.

## Blockers and exact next check

- **Live Codex app-server round trip is blocked on the binary.** `codex` is not on `PATH`; targeted checks of `C:\Program Files`, `C:\Program Files\WindowsApps`, `C:\Users\Daemon\AppData\Local\Programs`, `C:\Users\Daemon\.local\bin`, WinGet links and npm globals found no `codex` executable. The host does have `C:\Users\Daemon\.codex` with `auth.json` (present; contents never read by this attempt) plus session state, so an authenticated instance likely existed on this host.
- **Exact next check:** obtain/locate the Codex CLI (install under `F:\Tools` per the F:-drive dependency rule), run `codex app-server`, then exercise the runbook D1 journey through this driver: start thread, send one short tagged turn, resolve one approval decision, interrupt, resume by native id; compare displayed route and returned native thread/turn IDs with the live session. Record harness/version, profile mode, account alias (opaque), advertised models, native IDs, ordered events and final user-visible result in the acceptance evidence for M4-06.
- A supported desktop bridge row stays open until that journey lands; offline readiness does not sign M4-06.

## State for handback

- **Ready to integrate** once this commit is tested: merge `m4/D1-01` into local `main`; reserved path `integrations/t3/drivers/codex/` has no main-side drift since the claim base (verified 4 December). No shared-file grants needed; the directory is self-contained (no dotnet/solution registration required — plain Node sources).
- Predecessor context: ledger row D1/01; contract `docs/contracts/m4/` (M4/1). This receipt links no successor; D1/01 remains the single attempt.
