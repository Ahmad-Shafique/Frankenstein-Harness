# Attempt 8B · Scoped desktop Undo and recovery

**Partial handback.** Slice B of [Attempt 8](attempt-8-plan.md), coordinator-authorized direct execution. The worker verified fixture state and UI handler wiring without Chromium. The coordinator owns browser verification, mutation results, integration and publication.

- **Lane and tested base** · `m4/lane-b` at `7140b85`. Clean at entry, with the three UI files modified for verification. Uncommitted candidate. UI patch SHA-256 from `git diff --binary -- integrations/t3/desktop-ui`: `f74173eacf794189cfb910e2db07f59449373dfdb48a05b28ec3c59d30d7d263`.
- **Write boundary** · `integrations/t3/desktop-ui/js/main.js`, `integrations/t3/desktop-ui/js/state.js`, `integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs`, and this receipt. No captures.

## Acceptance and finding

M4-16:

> With one hand, reply, request changes, settle and undo settlement. Review controls have at least 48 dp touch targets on Android. Stop is distinct from ordinary review actions. Undo restores the same completion across devices without restarting work or masking a newer decision.

R1's `VerifyUndoHardExpiryAndReceiptReplay`, `VerifyUndoBarsNewerCompletionAndDecision` and `VerifyRecoverReviewPersistentAction` already exercise host authority and durable recovery. C1/01 exercised transient Undo. Slice A owns the basic lifecycle, duplicate event, child/root, stale settle and cross-thread cases. This slice exercises both persistent recovery controls and the stale-handle decision fence.

Before changing product code, a Node probe executed the shipped `renderTranscript` handler with a minimal document stub. Settled rendered only Reopen review, with no route to the overflow menu. Clicking that captured Reopen after adding a newer pending decision changed the review reason and cleared the settlement record. A direct probe of the shipped fixture store also showed transient Undo accepting while a newer decision was pending on the last confirmed settlement. These were product behaviors, observable independently of the test selectors.

Both persistent entry points now capture the rendered completion ID and call one guarded transition. It refuses mismatched completion IDs and pending decisions and preserves the settlement record and existing work. The settled row exposes the overflow control for a recoverable completion. Historical settled rows with no completion payload have no reopen control. Transient Undo also refuses the newer-decision overlay. The test verifies focus on Undo, the same completion and native-turn fixture after recovery, and absence of Stop during review. It expires Undo twice using Chromium virtual time, covers the direct button and menu separately, and invokes captured stale controls against a newer visible approval. The test-local server exposes the normal render using Slice A's approach for the independently staged decision overlay.

## Verification

| Worker check | Exit | Observed |
| --- | ---: | --- |
| `node --check integrations/t3/desktop-ui/js/main.js`, `node --check integrations/t3/desktop-ui/js/state.js`, `node --check integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs`, `git diff --check` | 0 each | Syntax and whitespace passed. |
| `free -m`, then `env DOTNET="$HOME/.dotnet/dotnet" bash eng/verify-linux.sh` | 0 each | 7,105 MiB available before the gate. Build reported 0 warnings/errors. Default 96/96 in the worker environment, M4 contracts 502/502, threads 51/51, reading 34/34, environments 74/74 and both package guards passed. |
| `"$HOME/.dotnet/dotnet" run --project tests/ContractTests --no-build -p:EnableWindowsTargeting=true -- --m4-reading` | 0 | All 34 reading checks passed. |
| `node --input-type=module` inline fixture-store and handler probes | 0 | Reproduced the base defects. The corrected probe observed Undo, both recovery entries, preservation of settlement and work, refusal for an older completion and refusal with a pending decision. DOM layout, focus, and timer behavior were outside the probe. |

The sandbox cannot bind loopback or launch Chromium. The coordinator runs the exact selector below, expecting one pass. Repeat with each product mutation in its own scratch copy. The browser test and all three browser mutation results are pending.

```bash
C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome \
C1_BROWSER_NO_SANDBOX=1 \
node --test --test-name-pattern='M4 settled review recovery' \
  integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs
```

| Product mutation in scratch | First assertion expected to fail |
| --- | --- |
| In `transitionRecoverReview`, call `transitionSendTurn(store, threadKey, "Unexpected restart")` immediately before restoring the review. Continue normal recovery so the review renders. | `persistent recovery preserves work identity and transcript` |
| Remove only the pending-decision check from `transitionRecoverReview`. The captured completion and settlement still match during the new approval overlay. | `stale recovery leaves the newer decision as the only action card` |
| Keep the settled menu item and label, but replace its callback with a toast. The transcript's direct button still works. | `settled menu reopens review after Undo expires` |

This slice covers desktop fixture controls. One-handed Android use, native 48 dp hit targets, cross-device Undo and actual native work continuity remain unverified.

## Coordinator verification (browser + mutations + gate)

Run by the integration coordinator outside the worker sandbox, on `m4/lane-b` at `7140b85`.

| Check | Result |
| --- | --- |
| `node --test --test-name-pattern='M4 settled review recovery' …/viewport-smoke.test.mjs` | `✔ 1 pass` (495 ms) |
| whole `viewport-smoke.test.mjs` | 4/4 pass |
| `theme-contract.test.mjs` | 1/1 pass |
| `node integrations/t3/accessibility/tests/run-tests.mjs` | 37 passed, 0 failed |
| `./eng/verify-linux.sh` | exit 0 — `default 207/207`, `m4-contracts 502/502`, `m4-threads 51/51`, `m4-reading 34/34`, `m4-environments 74/74`, both package guards |

The worker's `default 96/96` is the same sandbox stdout truncation seen in slice A; the coordinator
measured 207/207. Nothing was lost — the missing assertions simply never reached the worker's pipe.

All three named controls were run as product mutations, each on its own scratch copy, plus a fourth
the worker did not propose:

| Mutation | Outcome |
| --- | --- |
| recovery rewrites the completion identity | **killed** — `persistent recovery preserves work identity and transcript` |
| pending-decision fence removed from `transitionRecoverReview` | **killed** — `stale recovery leaves the newer decision as the only action card` |
| settled menu callback replaced by a toast | **killed** — `settled menu reopens review after Undo expires` |
| pending-decision fence removed from `transitionUndoSettle` | **killed** — `stale Undo leaves the newer decision as the only action card` |

4/4 killed, so every asserted property is load-bearing.

One worker fix was required mid-verification and it was in the test: the menu item was located with
`.popover [role="menuitem"]:last-child`, but `openMenu` renders each item as `li > button[role=menuitem]`,
so every button is a `:last-child` and `querySelector` returned the first. The selector could never
reach the third item; the product was already correct. It now selects the last `li` structurally.
