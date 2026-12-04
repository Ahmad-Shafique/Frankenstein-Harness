# D1 attempt 1 · Codex driver binding — offline stage verified

> **Live stage added 5 December 2026 — see [Live Codex journey](#live-codex-journey-5-december-2026) below.** The complete runbook journey ran against the real authenticated `codex app-server` (start, tagged turns, a denied execution approval, interrupt, resume by native id with continuity proven by content). Native ids, models and the transcript are recorded there.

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

## Live Codex journey (5 December 2026)

**Unblock applied this attempt.** The Codex CLI is now installed on this host under the F:-drive toolchain: `@openai/codex@0.174.0` via `npm install -g` (global prefix `F:\Tools\node\node-v26.13.1-win-x64`, native binary at `node_modules\@openai\codex\node_modules\@openai\codex-win32-x64\vendor\x86_64-pc-windows-msvc\bin\codex.exe`). `codex login status` → **Logged in using ChatGPT** using the pre-existing `C:\Users\Daemon\.codex` credentials (contents never read by this attempt).

**Wire drift surfaced by the live pass, fixed in this attempt's driver commit** (offline vectors re-verified 9/9 after each change; scripted stub shapes unchanged):

| Drift | Observed live | Fix |
|---|---|---|
| Handshake | every method answered `Not initialized` before `initialize` | driver sends `initialize` with `clientInfo` after spawn (shape per the pinned T3 `effect-codex-app-server` client tests); server returns a `userAgent` |
| Thread id | `thread/start` nests the thread: `{ thread: { id, model, … } }` | binding reads nested id + model |
| Model catalog | `model/list` returns `{ data: [...] }` | catalog reads `models` or `data` |
| Notifications | live notifications nest objects (`thread.id`, `turn.id`) | tolerant flat-or-nested readers |
| Interrupt | live `turn/interrupt` **requires** `turnId` | driver resolves the turn id from its own submit bookkeeping and sends `{ threadId, turnId }`; refuses to interrupt an unknown turn |

**Journey results** (`integrations/t3/drivers/codex/live-journey.mjs`; transcript [live/live-journey-transcript.json](live/live-journey-transcript.json), native journal `C:\Users\Daemon\.codex\sessions\2026\12\05\rollout-2026-12-05T04-20-31-01a24325-0a47-77b3-bfc5-6bd207e4d331.jsonl`):

- **Harness/version:** native user agent `custom-harness-m4-codex-driver/0.174.0 (Windows 10.0.26300; x86_64) …`; profile: ChatGPT first-party sign-in; working directory `F:\Harnesses\m4-D1-01` (recorded by the native thread environments).
- **Models:** 8 advertised — `gpt-6.2-sol` (GPT-6.2-Sol, **default**), `gpt-6.2-astra`, `gpt-6.1-terra`, `gpt-6.1-sol`, `gpt-6-astra`, `gpt-6-sol`, `gpt-6-luna`, `gpt-5.6-luna`, all available; the thread was created on `gpt-6-luna` (provider selection).
- **Thread:** native id `01a24325-0a47-77b3-bfc5-6bd207e4d331`, ownership `managed`.
- **Turn 1 (start):** applied; native turn `01a24325-0bf7-7441-b168-4009b732781e`; assistant final answer verbatim `M4 live route ready.`
- **Decision:** a live `item/commandExecution/requestApproval` (kind `exec_approval`) surfaced for the `echo d1-approval-probe` probe and was **denied** through the driver decision path (never auto-approves). Observation recorded honestly: after the denial no terminal `turn/completed`/`turn_failed` arrived within 90 s (native commentary "I'll run the requested command from the workspace." precedes the denial in the journal); the next submitted turn proceeded normally.
- **Interrupt:** turn `01a24325-15f7-7853-bc4b-740646c50a55` interrupted mid-stream via `turn/interrupt {threadId, turnId}`; M4 stream recorded the `turn_interrupted` event; the native side followed with its own `turn/completed` (post-abort terminal notice).
- **Resume:** driver B re-attached by the native thread id (ownership `managed`, new segment `seg-thread-live-d1-j226eiv1-r1`). **Noted limitation:** live threads use `historyMode: "paginated"` and `thread/resume` carried no inline items, so inline history renumbering stays empty here; the bridge should page `thread/turns/list` on attach (driver iteration recorded for the integrator).
- **Continuity proven by content:** the first turn on the resumed thread asked for the exact sentence of the thread's first instruction; the assistant answered `M4 live route ready.` (journal `AgentMessage`, turn `01a24326-a987-7ce1-a780-c2f30363b70b`), proving the native session context survived the stop/resume.
- **Safety/quota:** four tiny turns on the provider-selected model; prompts tagged; no file writes requested; the single command probe (`echo`) was denied. No tokens or credentials in any artifact (transcript contains only probe content).

**M4-06 disposition:** the runbook journey (start, decision, interrupt, resume on real authenticated Codex) is demonstrated live and reproducible via the committed script. Remaining for full acceptance: compare the *displayed* route/thread ids in the desktop UI on a live turn (E1/C1 integration surface) — recorded in the register row.
