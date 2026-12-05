# D3/02 attempt 1 — DeepSeek ACP driver binding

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
[`COORDINATOR/attempt-4.md`](../../COORDINATOR/attempt-4.md),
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
