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

## D2 · Claude route (M4-07, pending sign-in completion)

- The provisioned SDK exists at `F:\Tools\t3-claude-sdk` (`@anthropic-ai/claude-agent-sdk@0.3.321` + `claude-agent-sdk-win32-x64`) — the live transport can be wired without a new install.
- Empirical probe (`F:\Tools\t3-claude-sdk\route-probe.cjs`, one tiny `query()` turn) → `PROBE_ERR: Claude Code returned an error result: Not logged in · Please run /login` — reproduces the recorded blocker at SDK level.
- `claude auth login` was started and opened the host browser; the CLI waits for the account owner to complete OAuth. First check once `claude auth status` flips: rerun the probe, then wire and run the D2 live journey.

## Register/ledger state

- M4-08 → **Partial** (live turn, model list, native session identity, native resume with continuity by content, serialization behavior; remainder: ACP wire handshake, hard busy-collision).
- M4-06 stays **Partial** (Codex live pass integrated at `5b68cc0`; UI display remainder). M4-07 stays **Open** pending OAuth completion. E1 still needs a second live route; the D3 route above is a second-route candidate once its acceptance journey runs through the D3 driver binding.
