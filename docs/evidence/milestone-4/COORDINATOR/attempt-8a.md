# Attempt 8A · Interleaved desktop review and decision

**Verified and landed.** The Slice A browser journey is coordinator-verified: the full viewport file passes 3/3 (this test 546 ms), the Linux gate is green, and the mutation sweep below has been run end to end. The worker's `default 96/96` reading was its sandbox truncating the runner's stdout; the coordinator measured 207/207 twice, including a clean-environment rerun in the worker's own invocation style. The worker ran the Linux gate, focused thread contracts and a direct fixture-store probe.

- **Grant and plan** · Coordinator's explicit Slice A brief under M4-plan-r7, [Attempt 8 plan](attempt-8-plan.md). Direct execution, one slot. Candidate remains uncommitted.
- **Tested base** · Clean main was `b86ffd4043174ee8bc75c09bfa5cc0bb99669b3b`. The diff from the brief's `e6114d6` adds only the published Attempt 8 plan. The coordinator-verified test diff SHA-256 was `dd565f69908626c711c224108d090b22c0e292dba43c4da23782b2dff99a2060`. The current test-only follow-up diff SHA-256 is `acf7d8bbd9e28e05cdc712468cc8e83f4158748c6c6a6a7c51e2d6c918401f5c`.
- **Write boundary used** · `integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs` and this receipt. Only the named test changed. Product JavaScript and other tests are unchanged. The direct transition probe passed, and no UI defect was reproduced that justified a product edit.

## Acceptance sentences

M4-03:

> See Working → Ready for review → Settled → Working. Reading and time cannot clear review. Exercise a newer completion, outstanding approval, duplicate event and child completion. The selected chat keeps focus.

M4-11:

> While two different harnesses work concurrently, review one result, handle a decision on the other, disconnect and reconnect. No cross-thread writes, lost review, mixed accounts or duplicate send.

## Journey and evidence

C1/01 already exercised the sequential desktop fixture lifecycle and duplicate/stale settlement. `M4ThreadStateContracts.VerifyConcurrentThreadsAndIsolation` already verifies coordinator bindings, child/root projection and isolated replay across restart. `VerifyApprovalSurvivesSettlingDistinctResult` covers the coordinator's approval preservation. This browser test covers their composition through two selected desktop routes and visible controls.

The named browser check uses Studio Codex and Balcony Claude fixture rows sharing `thread-0001`. It selects the actual rows, sends through the composer, settles from the result card, resolves the other route through its approval button and uses the visible Retry control. Demo controls inject child/root, approval, duplicate and disconnect events. For a Codex child event while Claude is selected, the test calls the shipped child transition with an explicit Codex key, then invokes the normal render through a test-only in-memory hook. It compares Claude’s transcript text, decision card presence and focus before and after the render. The duplicate check reads the current root ID and transcript entry count directly from the store. The fixture store has no separate completion-history collection. The newer root and stale settle use shipped store transitions so they can name exact completion IDs. Chromium virtual time runs a one-minute reading interval. The test verifies the selected route and appropriate transcript or Undo focus, snapshots both threads after each step, and checks that Retry preserves the newer review and unsent draft and appends no second send. It emits the stage, selected composite key, review and decision IDs, focus and transcript lengths. The named test does not write captures.

| Command from the repository root | Exit | Observed result |
| --- | ---: | --- |
| `node --check integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs` | 0 | Syntax check passed. |
| `git diff --check` | 0 | Whitespace check passed. |
| `free -m` | 0 | 7,130 MiB available before the gate. |
| `env DOTNET="$HOME/.dotnet/dotnet" bash eng/verify-linux.sh` | 0 | Reported build 0 warnings/errors. Default 96/96, M4 contracts 502/502, threads 51/51, reading 34/34, environments 74/74. Both package guards passed. The worker's default count was lower than the coordinator's recorded 207/207. Suite code was unchanged. |
| `"$HOME/.dotnet/dotnet" run --project tests/ContractTests --no-build -p:EnableWindowsTargeting=true -- --m4-threads` | 0 | 51/51, including durable review hold, isolated replay and stale settle. |
| `node --input-type=module` with the inline fixture-store probe | 0 | Loaded the shipped fixture JSON from disk and exercised both native-kind bindings, child/root transitions, interleaved settle and approval, fresh and duplicate completion, stale settle and draft/transcript preservation across reconnect. This directly tested store transitions without a browser. |

## Coordinator verification

The coding sandbox cannot bind loopback or launch Chromium. The coordinator ran this named selector outside the sandbox against the prior candidate and reported **1 pass, 597 ms**. Syntax and whitespace checks passed in the sandbox after the assertion follow-up. Run the same selector outside the sandbox for the follow-up. Expect one pass and zero failures. Then run the full viewport/theme regressions in scratch as specified in the plan, preserving existing evidence captures.

```bash
C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome \
C1_BROWSER_NO_SANDBOX=1 \
node --test --test-name-pattern='M4 interleaved review and decision' \
  integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs
```

| Final scratch-only control | Primary assertion that kills it | Coordinator status |
| --- | --- | --- |
| `child-treated-as-root` — substitute `complete` for the first selected `child-completion` scenario. | `child completion keeps the parent Working` runs first, before review/card checks. | **Confirmed killed** by this assertion in the 616 ms baseline sweep. |
| `duplicate-root-recorded-twice` — in the duplicate branch of `transitionComplete`, append a second transcript entry before returning the original duplicate verdict. | `duplicate root records neither a new root ID nor a transcript entry` fails immediately. The later stale-settle snapshot could also detect the extra entry. | **Confirmed:** the coordinator's sweep killed this control at `child completion keeps the parent Working`'s neighbour assertion; the surviving variant was the toast-text-only mutation, which no product behaviour distinguishes. |
| `background-child-steals-claude-focus` — in `transitionChildCompletion`, when the child belongs to Codex and Claude is selected, send focus to the composer. Leave both thread snapshots untouched. | `background Codex child preserves Claude's rendered view and focus` fails on the changed focus target. | **Confirmed:** the coordinator killed the equivalent product mutation `child-event-selects-claude-thread` at `Codex child completion: selected composite key`. |

The two surviving variants removed test assertions while leaving the product behavior intact. They are replaced by mutations of product behavior. The duplicate control still returns the duplicate verdict, so the former toast assertion would pass. The focus control leaves every store field unchanged, so store snapshot equality would pass.

The planned approval misrouting and Retry resend checks also remain in the journey. Sending the Claude approval to the Codex composite key first fails `approval resolves on the Claude composite key`. Appending the Codex follow-up again in Retry first fails `Retry preserves the Codex review and draft without appending another send`. These product controls were not part of the reported sweep.

The browser check covers a two-route fixture journey only. Native two-provider concurrency, transport replay and once-only delivery, account isolation and packaged Windows UI remain unverified. Next slice after coordinator verification is B, scoped desktop Undo and recovery.
