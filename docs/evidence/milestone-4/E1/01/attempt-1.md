# E1/01 — desktop M4-11 offline fixture

**Disposition:** offline driver and host fixture passed; live M4-11 acceptance remains **Open**.

| Field | Value |
|---|---|
| Plan / contract | M4-plan-r7 / M4/1 `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581` |
| Claim base | `c672fd4f7c12713031a03b4bb5e8dc0987d25353` (claim commit; parent `f440ec6af05a1ba5df743acbcd58517cc02e07eb`) |
| Tested source SHA | `7c8d91a021741694b07815b64b2fef57b9812ba5` |
| Branch / checkout | `m4/E1-01` / `F:\Harnesses\m4-E1-01` |
| Tested source tree | Clean at the tested SHA; generated .NET build output is ignored |
| Reserved files changed | `tests/m4/cross-device/` and this receipt only |

## Offline evidence

The reusable fixture is [`tests/m4/cross-device/`](../../../../../tests/m4/cross-device/README.md). Its shared input uses synthetic IDs and prompts. The Node stage exercises D1's actual `CodexDriver`, D3's actual ACP binding and busy-error mapper, and scripted offline transports. The .NET stage references the production M4 coordinator, sidecar store and reading coordinator. The ACP registry/provider transport and native Codex process are scripted; neither stage is live provider evidence.

| Check | Result |
|---|---|
| Two route stream interleaving and recipient attribution | Pass: 2 concurrent scripted route streams; Codex and DeepSeek deltas remain on their original native sessions |
| D3 profile setup, initialize and model options | Pass: ACP binding selects `dsh --profile acp`; protocol v1 and model configOptions are represented by the scripted adapter |
| D3 busy mapping | Pass: normalized/nested `-32602` maps to `rejected_unavailable`, `effectApplied:false`, retry condition `native_session_idle`, with no automatic retry or second accepted prompt |
| Completion review and other-thread decision | Pass: M4 projects Codex completion as `ready_for_review` and the DeepSeek approval as `approval_needed`; the decision is accepted only on its own thread |
| Disconnect/reconnect with uncertain client acknowledgement | Pass: resumed Codex driver attaches to the same native session and finds the accepted prompt in scripted native history; replaying the persisted M4 command returns the original receipt and does not dispatch again |
| Original recipient, thread and account isolation | Pass: per-route native/profile bindings survive reload; cursor replay returns only its target thread; cross-thread decision and foreign-account review commands have no effect |
| Once-only review acknowledgement | Pass: duplicate settlement returns the same receipt and settlement IDs, `effectApplied:false`, and does not advance the cursor a second time |

## Commands and results

All commands ran on tested source SHA `7c8d91a021741694b07815b64b2fef57b9812ba5` with Node `v26.13.1` and .NET SDK `9.0.300`.

```powershell
& 'F:\Harnesses\m4-E1-01\tests\m4\cross-device\run.ps1'
```

**Exit 0.** Node offline driver stage: **10/10** checks passed. .NET fixture build: **0 warnings, 0 errors**. Actual M4 host sidecar stage: **10/10** checks passed.

```powershell
& 'F:\Tools\node\node.exe' integrations/t3/drivers/codex/run-vector-tests.mjs
```

**Exit 0; 9/9 D1 vectors passed.**

```powershell
& 'F:\Tools\node\node.exe' integrations/t3/drivers/deepseek/run-vector-tests.mjs
```

**Exit 0; 12/12 D3 vectors passed.** `git diff --check` exited 0.

## Live check and blocker

Only a presence check was run in the assigned environment. It returned `DEEPSEEK_API_KEY_PRESENT=false`, `DSH_HOME_PRESENT=false`, and `DSH_COMMAND_PRESENT=false`; the `codex` command is present. No credential value was read or printed, and no provider session or live send was attempted. The user had also reported that provider sign-ins were unavailable. Without an authorized local DSH profile and `dsh` executable, the integrated D1 + D3 live concurrency/reconnect journey cannot run here.

Therefore this receipt does **not** claim T3-bound live ACP model discovery, streaming, native-session continuity, cross-route concurrency, or M4-11 acceptance. The exact remaining live proof is to configure the authorized local DSH session, then exercise both integrated routes together through concurrent streams, the Codex review and DeepSeek decision, disconnect/reconnect after uncertain delivery, same-recipient reconciliation, account/thread isolation, and once-only acknowledgement. Keep M4-11 **Open** until that evidence is recorded.

This attempt covers only the desktop fixture slice. It does not cover the Android/cellular pilot, the full E1 route set, M4-12 package qualification, physical-device or deployment criteria, UI evidence, or the unavailable phone checks.

## Coordinator integration review · 6 December 2026

The tested source commit `7c8d91a021741694b07815b64b2fef57b9812ba5` was restored in an independent detached checkout at `F:\Harnesses\recovery-E1-01`. The exact runner completed with exit 0: Node driver checks **10/10**, .NET fixture build **0 warnings / 0 errors**, and M4 host checks **10/10**. D1 vectors passed **9/9**, D3 vectors **12/12**, and `git diff --check` passed. This reproduces the offline evidence only; no live provider run or M4-11 acceptance is claimed.
