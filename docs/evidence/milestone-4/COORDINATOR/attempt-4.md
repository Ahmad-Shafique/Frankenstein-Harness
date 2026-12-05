# M4 coordinator checkpoint, attempt 4

- **Date:** 5 December 2026.
- **Owner/mode:** this ZCode thread, direct coordinator on local `main`; continues the live-route qualification lane of [attempt 2](attempt-2.md). The Codex coordinator's [attempt 3](attempt-3.md) and third-resumption reconciliation are interleaved and preserved. No executor threads dispatched; C1/02 and N1/02 untouched. Contract `M4/1` (`ab5716fd…`).
- **User inputs this attempt:** a DeepSeek API key (delivered via chat; used only as a process environment variable, never stored in the repository, receipts, or transcripts) and a Claude sign-in initiated in the host browser (completion pending at publication — `claude auth status` still `loggedIn: false` when checked).

## D3 · DeepSeek Harness live route (M4-08 → Partial)

Runtime installed per-user (recorded in [attempt 2](attempt-2.md)) and now exercised **live**:

| Check | Command (PowerShell; `DSH_HOME=C:\Users\Daemon\.dsh`, key in `DEEPSEEK_API_KEY` process env only) | Result |
|---|---|---|
| Live one-shot turn | `dsh.cmd headless "Reply with exactly this sentence and nothing else: D3 route ready."` | stdout `D3 route ready.`; stderr `model listing from https://api.deepseek.com/models loaded 2 model(s), skipped 0 row(s)` |
| Native session identity | session store | `C:\Users\Daemon\.dsh\sessions\--F-Harnesses--\session-6f9b3923-07c7-49df-9ebc-dbf09e333834\session.v4.jsonl.zstd` (zstd-compressed JSONL per `dsh-session-persistence-jsonl`) |
| Native resume + continuity | `dsh.cmd headless --json --session-id session-6f9b3923-07c7-49df-9ebc-dbf09e333834 "What exact sentence did my first message in this session ask you to reply with? Reply with only that sentence."` | `{"type":"session","sessionId":"session-6f9b3923-…","cwd":"F:\\Harnesses"}` → `turn: 2` → final text **`D3 route ready.`** — the exact turn-1 sentence; usage events (`inputTokens`/`cacheReadTokens`/`totalTokens`) and completion reason `{"kind":"completed"}` on the machine-readable stream |
| Busy-session behavior | long counting task on the same session id; second submit 12 s later | second task completed as `turn: 4` with consistent per-session turn numbering (turn 3 = first task), no cross-turn corruption, no rejection — **serialization observed**; task 1 had likely finished during the 12 s head start, so a hard busy-collision rejection remains unproven |
| Auth gate (pre-key, kept for the record) | `dsh headless "…"` without key | `dsh: MISSING_CREDENTIAL: llm-deepseek: no API key for provider route "deepseek-official"; store DEEPSEEK_API_KEY through the credentials service (the web Models page writes it), or export DEEPSEEK_API_KEY in the launching environment` |

Identified surface: the `acp` profile is shipped (`@deepseek-ai/dsh-acp-app`, plugin `@deepseek-ai/dsh-acp`, `provider: deepseek-official`, `model: deepseek-v4-flash`) and matches D3's binding; the headless profile exposes `--json` run events, `--session-id` native resume, `--permission-mode` presets (`read-only` / `workspace-write` / `danger-full-access`) and `--approval-policy ask|never` — approval routing exists as configured presets. **Remainder for M4-08:** ACP wire negotiation (`dsh --profile acp` JSON-RPC handshake — coordinator probes via the shim stayed silent; the owner should drive it with the shapes its driver expects) and a hard busy-collision case. Secret handling: the API key was passed as a process environment variable only and appears nowhere in this repository.

## D3 · ACP wire negotiation and busy behavior (completes the live surface)

A hand-driven ACP client (probe kept at `F:\Tools\dsh-acp-probe.mjs`, outside the repository) spawned `dsh --profile acp` exactly as the product's own shim does (`DeepSeek Harness.exe --expose-internals <app.asar>\dsh\node_modules\@deepseek-ai\dsh-desktop-host\lib\cli.js --profile acp`, `ELECTRON_RUN_AS_NODE=1`) and drove the wire. Request shapes follow T3's pinned `packages/effect-acp` v2 client (`initialize` with `protocolVersion: 2, info, capabilities`; `session/new` with `cwd, mcpServers`; `session/prompt` with `sessionId, prompt: [{type:"text",…}]`). Full transcripts: [d3-live/acp-negotiation-transcript.log](d3-live/acp-negotiation-transcript.log), [d3-live/acp-busy-transcript.log](d3-live/acp-busy-transcript.log), [d3-live/headless-turn-transcript.log](d3-live/headless-turn-transcript.log).

| Wire stage | Observed |
|---|---|
| `initialize` | server negotiated **down to protocolVersion 1** (compat layer), `agentInfo {"name":"deepseek-harness-acp","version":"0.0.1"}`, `agentCapabilities` (mcp http, prompt caps, **sessionCapabilities: close/list/resume**), `authMethods: []` |
| `session/new` | `sessionId 6ac0ab13-da2f-4127-9f75-d2a94040c3c7`; **model catalog delivered as `configOptions`** — a `model` select, current `["deepseek-official","deepseek-v4-flash"]`, grouped provider options |
| `session/prompt` | streamed `session/update` notifications (`agent_thought_chunk`, `agent_message_chunk` **"D3 ACP route ready."**, `usage_update` 6625/1,000,000 tokens) → `{stopReason:"end_turn"}` |
| **Busy session** | second `session/prompt` fired on the same session while the first streamed → rejected immediately with **`{"code":-32602,"message":"Invalid params: a prompt is already in flight for this session"}`**; the in-flight prompt completed normally (`stopReason: end_turn`) — explicit in-flight rejection, no queueing, no corruption |

M4-08's four agreed checks — real DeepSeek Harness, ACP/SDK profile, runtime ownership, busy-session behavior — now have direct live evidence, plus native resume with continuity by content (headless `--session-id`, above). **M4-08 → Accepted** with this receipt as the portable record. Wire-shape notes for the D3 owner's live binding: the server speaks v1-wire compat, `session/new` carries the model selector, and the busy rejection is `-32602` with that exact message (map it to the M4/1 retry condition).

## D2 · Claude route (M4-07, blocked by plan tier — precise)

- The provisioned SDK exists at `F:\Tools\t3-claude-sdk` (`@anthropic-ai/claude-agent-sdk@0.3.321` + `claude-agent-sdk-win32-x64`) — no install needed for the live wiring.
- Empirical probe (`F:\Tools\t3-claude-sdk\route-probe.cjs`, one tiny `query()` turn) → `PROBE_ERR: Claude Code returned an error result: Not logged in · Please run /login`.
- `claude auth login` was staged twice (browser OAuth opened; the user reports their claude.ai account is a **free plan without Claude Code access**, so the authorize cannot complete). Unblock options, in preference order: (a) a paid claude.ai plan (Pro/Max) completing the same OAuth, or (b) an Anthropic Console **API key** used via `ANTHROPIC_API_KEY` (the SDK/CLI runtime is identical; billing differs). Until one lands, M4-07 stays **Open** and E1's second live route falls to **D3/DeepSeek**, which the E1 card explicitly permits by substituting two live integrated drivers (D1/Codex + D3/DeepSeek) with their card IDs recorded.

## Register/ledger state

- **M4-08 → Accepted** (this receipt; wire negotiation, model catalog, native session + resume with continuity, busy rejection all live-qualified on the installed `0.2.2-rc.5` runtime).
- M4-06 stays **Partial** (Codex live pass integrated at `5b68cc0`; UI display remainder). M4-07 stays **Open** (plan-tier blocker above). E1 has **two live routes to work with** (Codex + DeepSeek) once its claim conditions are met; the phone leg of its pilot remains externally blocked.
