# D3/02 attempt 1 — DeepSeek ACP driver binding

> **Live binding verification added 5 December (integration owner, per the handback check).** The journey below ran the integrated binding's own settings against the real `dsh --profile acp` wire with credentials present only in the process environment. See [Live driver journey](#live-driver-journey--5-december-integration-owner).

- **Plan:** M4-plan-r7; D3/02.
- **Date:** 5 December 2026.
- **Assignee/mode:** Codex executor 1, direct mode; default worker settings.
- **Worktree/branch:** `F:\Harnesses\m4-D3-02`, `m4/D3-02`.
- **Claim base:** `e1c20e6b0759032a4b7ed20499321360fea27096`.
- **Attempt base:** `6bfa40c5255ef26817c51124c63555bc438624a7`.
- **Contract:** M4/1, manifest SHA-256 `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`.
- **Tested source SHA:** `b19d945db732471829a06cbc9bae19d556a02e43`; clean at test time.
- **T3 source pin:** `F:\Harnesses\vendor\t3code`, commit `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb` (read only).

## Binding and mapping

The DeepSeek provider instance remains configured through T3's
`AcpRegistryAdapterV2Driver` with local `dsh --profile acp` settings. The
binding keeps the executable and argv separate, forwards the per-instance
environment, and does not copy credentials into settings or logs. T3 owns ACP
initialize, session creation/load, model config options, prompt event
streaming, native session identity and resume.

The pinned registry adapter converts ACP `AcpRequestError` into a provider
failure, preserving its code and message. Its built-in busy retry only matches
messages beginning `Agent is already processing`; DSH's observed
`session/prompt` rejection is instead code `-32602` with the exact message
`Invalid params: a prompt is already in flight for this session`. The new
`mapDeepSeekAcpPromptFailure` matches that exact tagged error or T3's normalized
provider failure. It returns M4/1 `rejected_unavailable`,
`deduplicated: false`, `effectApplied: false`, reason
`acp_session_prompt_in_flight`, and retry condition `native_session_idle`.
There is no automatic retry or resend. The caller retains the draft and may
retry after the already-running native turn settles.

## Checks

Run from `integrations/t3/drivers/deepseek` on the tested source SHA:

```powershell
& 'F:\Tools\node\node.exe' --check deepseek-acp-driver.ts
```

**Exit 0.**

```powershell
& 'F:\Tools\node\node.exe' --check run-vector-tests.mjs
```

**Exit 0.**

```powershell
& 'F:\Tools\node\node.exe' run-vector-tests.mjs
```

**Exit 0; 12/12 D3 profile vectors passed.** The added vectors cover the raw
ACP error, T3's normalized error and nested causes, rejection of nearby
`-32602` errors, fixed/redacted M4/1 receipt fields, and the no-automatic-retry
condition.

From the worktree root, `git diff --check` exited 0. The source commit was
clean when the checks above were rerun against `b19d945db732471829a06cbc9bae19d556a02e43`.

## Live evidence and blocker

Coordinator attempt 4 contains prior direct DSH ACP evidence: initialize
negotiated protocol v1; `session/new` returned a native ID and model catalog in
`configOptions`; `session/prompt` streamed updates and completed with
`stopReason: end_turn`; and a concurrent prompt was rejected with the `-32602`
busy message. The same attempt separately records continuity via headless
`--session-id` resume; that resume was not exercised through T3's ACP adapter.
See
[`COORDINATOR/LOG.md#attempt-4`](../../COORDINATOR/LOG.md#attempt-4),
[`acp-negotiation-transcript.log`](../../COORDINATOR/d3-live/acp-negotiation-transcript.log),
[`acp-busy-transcript.log`](../../COORDINATOR/d3-live/acp-busy-transcript.log),
and [`headless-turn-transcript.log`](../../COORDINATOR/d3-live/headless-turn-transcript.log).
The ACP observations exercised DSH directly, not this bound T3 adapter.

This executor's environment had no `DEEPSEEK_API_KEY`, no `DSH_HOME`, and no
`dsh` command on `PATH`. The installed `dsh.cmd` candidate and default `.dsh`
directory exist, but no credential contents were inspected and no live command
was run. Therefore this attempt does **not** claim integrated live proof that
T3 surfaces the model options, streamed events, native resume, or the mapped
busy result. Attachment to an already-open desktop-owned session also remains
unverified.

## Next check

With an authorized credential available only in the live process environment,
run this local binding through the pinned T3 driver using the installed
`dsh.cmd` path. Capture the returned `configOptions`, native session ID,
streamed prompt events and completion; resume that ID and verify continuity;
then issue a second prompt during an active turn and verify T3's normalized
failure maps to the M4/1 unavailable receipt with no duplicate send. Retry the
rejected command only after the first native turn settles. Record desktop
session attachment as a separate live check.

## Live driver journey — 5 December (integration owner)

The check above was executed by the integration owner with `DEEPSEEK_API_KEY`
present **only in the live process environment** (never written to the
repository). Script: [`live-driver-journey.mjs`](../../../../../integrations/t3/drivers/deepseek/live-driver-journey.mjs)
in this module; transcript: [`live/live-driver-transcript.log`](live/live-driver-transcript.log).

| Stage | Result |
|---|---|
| Binding spawn | `makeDeepSeekAcpSettings(<resolved dsh.cmd path>)` produced `commandArgs: ["--profile","acp"]`; the shim was resolved to its underlying executable (`DeepSeek Harness.exe --expose-internals <cli.js>`) so the spawn stays argv-array and shell-free, exactly as T3's adapter spawns |
| `initialize` | negotiated **protocolVersion 1**; `agentInfo deepseek-harness-acp/0.0.1`; `sessionCapabilities: close/list/resume` |
| `session/new` | native session `4490b4e5-…` / `6f347eec-…` (two runs); **model catalog delivered as `configOptions`** (select, current `["deepseek-official","deepseek-v4-flash"]`, group `deepseek-official`) |
| Tagged prompt | streamed `session/update` events; completed `stopReason: end_turn` |
| **Busy mapping (live)** | a real second `session/prompt` on the streaming session returned `{"code":-32602,"message":"Invalid params: a prompt is already in flight for this session"}`; after T3's adapter-normalized shape (`class:"provider_error"`), `mapDeepSeekAcpPromptFailure` produced the full M4/1 receipt: `rejected_unavailable`, `reasonCode acp_session_prompt_in_flight`, `retryCondition native_session_idle`, `automaticRetry false`, `effectApplied/deduplicated false` — and the in-flight prompt completed normally (`end_turn`) |
| Wire resume | **Finding:** `session/resume {sessionId, cwd, mcpServers}` did not reply within 180 s across three first-agent shutdown styles (`child.kill()`, `taskkill /F /T`, graceful stdin EOF with exit 0). Runtime-level resume with continuity by content is separately proven via headless `--session-id` (coordinator attempt 4). Vendor question for the D3 owner: the resume method shape/handshake dsh `0.2.2-rc.5` expects on the v1 wire (T3's compat registers `session/resume`; v1 also carries `session/load`) |

Spawn lessons recorded for the binding's live use: Node rejects `.cmd` shims
without a shell (`EINVAL`), so the adapter must resolve the shim to its target
executable (the journey includes `resolveSpawnTarget` doing exactly that), and
`child.kill()` does not terminate the Electron-as-node agent on Windows — use a
forced tree kill or graceful stdin EOF before `session/resume`.

**Disposition:** the D3/02 binding's settings, spawn shape, and busy mapping are
live-verified; M4-08's accepted evidence stands. The remaining narrow item is
the wire-level `session/resume` handshake (vendor question above); the
runtime-level native resume journey is proven and receipted.
