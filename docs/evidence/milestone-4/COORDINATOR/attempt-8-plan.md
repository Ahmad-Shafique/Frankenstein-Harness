# Attempt 8 · Linux sequence for Milestone 4

Baseline: clean `main` at `e6114d6`, M4-plan-r7. Planning only. The coordinator authorizes one slice at a time, verifies independently, and integrates. The coding agent leaves a recoverable uncommitted candidate. Use one direct-mode slot of the default two, no quota pacing. Reconcile the current HEAD, receipt, and shared ledger at each handoff.

## Execution and evidence

- Run A → B → C → D → E → F → G. A establishes the mixed review/decision journey used by B and the scrollable states used by C. D checks an independent client boundary. E uses the same desktop runner and established decision state. F isolates real Codex evidence. G runs on the clean coordinator-integrated revision after the source slices. Continue independent slices if F is blocked.
- Paths below are relative to the Git root. Each slice may also write its named receipt under `docs/evidence/milestone-4/COORDINATOR/`. No shared register or ledger edits in worker slices. Logs, captures, larger diffs and archive builds go under ignored `artifacts/m4-attempt-8/` or scratch. No vendor files or fixture mutations in the tracked tree.
- For a behavior change observe the intended failure before fixing it. For characterization first establish the green baseline and run the controls. Apply one mutation at a time in independent scratch copies. A control must fail on the named invariant, with a nonzero exit. Browser or tool startup failures do not count. After two failures from one assumed cause, probe that cause directly.
- Each receipt records base SHA, tested dirty state and patch digest, versions, commands, exits, before/after observations and controls, remaining gaps, and next slice. Compare gate counts to the current coordinator baseline. Stop a failing slice with a reproducible receipt and carry on with independent authorized work.

### Common commands

```bash
export DOTNET="$HOME/.dotnet/dotnet"
export C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome
export C1_BROWSER_NO_SANDBOX=1
ui=integrations/t3/desktop-ui
free -m
git diff --check
bash eng/verify-linux.sh
```

Run jobs serially. The gate must exit 0 with a successful build, 0 warnings/errors, all five suites green, and both `audit-package-drift.sh` and `audit-desktop-package.sh` passing their source and self checks. Latest coordinator baseline is 207 default, 502 M4 contracts, 51 threads, 34 reading, 74 environments. Keep those suites intact.

Coordinator runs CDP tests outside the sandbox. Coding sandbox cannot bind loopback or launch Chromium. For full browser file regressions, copy the candidate tree to a scratch root at its existing relative paths to avoid overwriting the historical screenshot directories. Run `node --test --test-concurrency=1 "$ui"/tests/{viewport-smoke,theme-contract,focus-colors}.test.mjs` there and require 0 failed. For new journeys reuse the viewport file's server, CDP and cleanup. Configure emulation before navigation and wait for the fresh document. Headless desktop reports no pointer, while touch emulation reports coarse/no-hover. Verify actual input behavior through DOM results.

C1/06 already proves light/dark repaint, contrast and persisted dark mode. C1/02 proves narrow offline composer, Retry, draft and one-thread scroll reload. Attempt 7 proves thread details across all groups, hover/focus and first tap, duplicate host names and fixture rename. Keep these checks as regressions throughout.

### Handoff checkpoints

| After | Coordinator readback |
| --- | --- |
| A | Confirm the matrix shows the selected key, pending completion or decision ID, and transcript delta for both rows at every action. |
| B–C | Confirm the visible controls exercise the intended recovery and reading actions and the saved thread state matches the DOM observations. |
| D–E | Confirm Android adoption still passes, and review the paired desktop captures at the tested sizes before accepting the browser evidence. |
| F | Bring forward only native observations emitted by the supported Codex endpoint. Retain the previously verified D1 decision and interrupt receipt. |
| G | Compare the manifest source to the integrated HEAD used for the gate and keep the archive, digest and receipts together. |

## A · M4-03 and M4-11 · Interleaved desktop review and decision

> See Working → Ready for review → Settled → Working. Reading and time cannot clear review. Exercise a newer completion, outstanding approval, duplicate event and child completion. The selected chat keeps focus.

> While two different harnesses work concurrently, review one result, handle a decision on the other, disconnect and reconnect. No cross-thread writes, lost review, mixed accounts or duplicate send.

- **Boundary** · `integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs`, `integrations/t3/desktop-ui/js/main.js`, `integrations/t3/desktop-ui/js/state.js`, `attempt-8a.md`. Change runtime only for a reproduced journey defect. Keep thread identity composite and state transitions in the store.
- **Existing proof** · C1/01 exercised a sequential fixture lifecycle and duplicate/stale settle. `M4ThreadStateContracts.VerifyConcurrentThreadsAndIsolation` already verifies multiple bindings, child/root projection, restart and per-thread replay. The missing browser composition is selecting, reviewing and deciding on different routes without one rendered action or focus update affecting the other.
- **Outcome** · Use the two `thread-0001` rows on Studio and Balcony with Codex and Claude fixtures. Stage both working via their existing actions or fixture hook; use the demo strip only to introduce events. While A is selected, apply a child then a root completion; assert the child leaves A Working, the root leaves A in review and the selected chat stays A. For B request an approval. Return to A, read and advance a deterministic test clock, then settle from the visible result. Verify B's approval survives. Resolve B with its visible decision button, verify A's completion remains settled, then send one follow-up to A. In the same journey stage a fresh A review before A disconnect/Retry and verify the review and draft stay on A, no duplicate local send entry appears and B's transcript does not change. Use distinct root IDs via the existing store transition in event setup where the fixed demo ID cannot represent a newer completion. Verify a duplicate root leaves one review item and a stale settle cannot clear the newer result. Assert selected-thread identity throughout and focus behavior on visible actions, including intentional Undo focus.
- **Check** · `node --test --test-name-pattern='M4 interleaved review and decision' "$ui/tests/viewport-smoke.test.mjs"` → 1 pass. `"$DOTNET" run --project tests/ContractTests --no-build -p:EnableWindowsTargeting=true -- --m4-threads` after the common gate → the existing thread assertions remain green.
- **Controls** · Treat child completion as root → Working changes early. Route approval resolution using the other composite key → B stays pending or A changes. Clear A's review or append a repeated send on Retry → exact review identity or transcript count fails.
- **Limit** · Two fixture bindings, local view behavior, and reconnect UI only. Native two-provider concurrency, transport replay/delivery and mixed-account security require the supported second native route and integrated client. The prior 51 thread checks remain the separate coordinator evidence.

## B · M4-16 · Scoped desktop Undo and recovery

> With one hand, reply, request changes, settle and undo settlement. Review controls have at least 48 dp touch targets on Android. Stop is distinct from ordinary review actions. Undo restores the same completion across devices without restarting work or masking a newer decision.

- **Boundary** · `integrations/t3/desktop-ui/js/main.js`, `integrations/t3/desktop-ui/js/state.js`, `integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs`, `attempt-8b.md`.
- **Existing proof** · R1 reading contracts already check timed Undo and durable recover-review across a local restart. C1/01 showed transient Undo in isolation. The desktop transcript's Reopen review action directly mutates state and the settled result menu currently offers a demo toast. Exercise the normal controls against the same recovery invariant as R1.
- **Outcome** · Capture completion, selected thread, native-turn fixture ID and transcript fingerprint. Settle, verify focus moves to Undo, invoke it and confirm the same completion is back with no additional work. Settle again, expire the chip using a controlled page clock and recover from the Settled transcript/menu. Route both persistent entry points through one guarded transition, including the completion identity and a current-decision check. Show that a newer decision remains visible after a captured stale recovery action; ordinary review actions leave Stop reserved for Working. Use A's helpers, without repeating A's basic lifecycle assertions.
- **Check** · `node --test --test-name-pattern='M4 settled review recovery' "$ui/tests/viewport-smoke.test.mjs"` → 1 pass; after the gate, `"$DOTNET" run --project tests/ContractTests --no-build -p:EnableWindowsTargeting=true -- --m4-reading` → 34/34 or current green baseline.
- **Controls** · Make persistent recovery call Send → transcript/work identity changes. Drop the pending-decision fence → recovery masks newer decision. Leave the settled result-menu action as a toast → no restored result from that entry.
- **Limit** · Desktop fixture controls only. One-handed Android use, 48 dp native hit targets and synchronized Undo are device work.

## C · M4-17 · Scrolled streaming transcript and explicit return

> Scroll back during streaming, use **Jump to latest** to return, and hear each significant transition once with TalkBack.

> Reconnect preserves the read position and suppresses repeats.

- **Boundary** · `integrations/t3/desktop-ui/js/main.js`, `integrations/t3/desktop-ui/js/announce.js`, `integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs`, `attempt-8c.md`. Touch the announcer only for a reproduced duplicate or dropped significant transition; reuse the current live region.
- **Existing proof** · C1/02 reload restores a static scrolled position. R1 verifies read and replay contracts; U1/N1 verify announcement logic. None drives the shipped desktop scroll, rerender and focus together during simulated active updates.
- **Outcome** · Seed a long Working transcript through the fixture world with identifiable lines. Scroll to more than 240 px from the tail. Append a child update through the existing demo event and exercise disconnect/Retry. Verify the same visible anchor, no repeat child announcement, and that Retry does not advance reading. Click Jump to latest and measure tail distance ≤1 px, hidden jump button and focus on the last rendered item. Then introduce one distinct root event plus its duplicate and record actual live-region text changes after flushing timers. Count the root once. If re-render replaces the transcript and clamps scroll, restore the current thread's saved offset after rendering and refresh the affordance from the new layout. Keep a second thread's saved position separate.
- **Check** · `node --test --test-name-pattern='M4 streaming reading position' "$ui/tests/viewport-smoke.test.mjs"` → 1 pass and a log of offsets, focus and live-region mutations. `node integrations/t3/accessibility/tests/run-tests.mjs` → exit 0 with no failures.
- **Controls** · Force scroll to tail on every render → held anchor fails. Remove focus from Jump → active-element assertion fails. Announce duplicate completion as new → live-region mutation count fails.
- **Limit** · Browser layout, focus, replay-like UI inputs and DOM announcements. No TalkBack speech, real transport reconnect or second device.

## D · M4-17 and M4-19 · Notification landing at the actual first unseen item

> Reopen on the other device at the first unseen update under **Since you last looked**.

> Opening a notification resolves the current authorized host/thread.

- **Boundary** · `integrations/t3/android/ui/src/model/notificationTap.ts`, `integrations/t3/android/ui/src/components/PhoneReviewScreen.tsx`, `integrations/t3/android/ui/tests/p1Adoption.test.ts`, `attempt-8d.md`. Reuse `deepLinkOpenSequence` from `readPosition.ts` and pass the resolved thread's transcript, limited to a matching thread key. Check component call site against type changes.
- **Existing proof** · P1 tests already verify preference isolation, generic public preview payload, dedupe, stale/revoked/disabled routing, and signed-out behavior. N1 adoption already checks an explicit unseen anchor and stale tap routing. Missing case: the model currently falls back to the last read sequence when the unseen anchor is absent even when the current transcript has later items.
- **Outcome** · Resolve notification taps through existing authorization. For an authorized stale-target tap with sparse sequences 4, 9, 15 and read cursor 4 without explicit anchor, land at 9. Repeat after re-resolution and preserve the original read position. When a tap targets another thread with the same local ID, assert the selected screen’s read anchor and items are never used for that target. Preserve explicit anchors, tail fallback when local items are unavailable, and deny revoked targets. Reuse shared read logic; no new notification route, persistence scheme or FCM stub.
- **Check** · `node --test --test-name-pattern='tap: derives first unseen from current transcript' integrations/t3/android/ui/tests/p1Adoption.test.ts` → 1 pass. `npm --prefix integrations/t3/android/ui test`, then `node integrations/t3/android/notifications/tests/run-tests.mjs` → exit 0, N1 suite plus new case and all 32 notification checks green.
- **Controls** · Fall back directly to last read → 4 instead of 9. Pick cursor+1 rather than the next transcript item → 5 instead of 9. Drop the composite key guard → different-host same-local-ID tap lands at the selected screen’s anchor.
- **Limit** · Local typed navigation intent. Physical lock-screen privacy, FCM, enrolled cross-device convergence and native navigation remain device/deployment evidence.

## E · M4-18 and M4-05 · Browser large-text question and picker

> At 200% Android text size and comparable web zoom, read the full question and host, use stacked actions, open the model sheet and send with the keyboard visible.

> Toggle and restart in each theme.

- **Boundary** · `integrations/t3/desktop-ui/styles/app.css`, `integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs`, `attempt-8e.md`. Keep font and motion tokens. Style narrow question actions and long text only where the reproduction shows clipping, overlap or missing stacking.
- **Existing proof** · C1/02 covers large-text composer and a reduced visual height in isolation; C1/06 covers theme/contrast and dark reload. Combine those conditions with a long question and its execution host plus the actual model picker. Compare the same completed thread and picker in both themes and add explicit light-restart evidence that C1/06 lacks.
- **Outcome** · At a browser zoom proxy for 200% (half CSS viewport dimensions at 2× raster scale), show the full long question including an unbroken code span and the host, with stacked actions and no horizontal clipping. Capture the same picker and completed thread in both themes and after each theme reload. Under emulated reduced motion, open the actual picker, dismiss with Escape and check focus returns to its invoker. Focus the composer, reduce visual height using the existing C1/02 technique, and verify a single submit using the normal form. Assert layout and clipping, record exact emulation settings and captures. The reduced visual height is a browser layout proxy.
- **Check** · `node --test --test-name-pattern='M4 large-text question and picker' "$ui/tests/viewport-smoke.test.mjs"` → 1 pass; whole viewport and theme files green in scratch.
- **Controls** · Force question actions onto an unwrapped row → stack/overflow assertion fails. Clip long inline code or the question at fixed height → full readable geometry fails. Disable picker focus return → active-element assertion fails.
- **Limit** · Browser rendering, simulated input and software visual height. Android text scaling, native keyboard, real keyboard, TalkBack, Android Back, OS high contrast and packaged screenshot pairing remain blocked.

## F · M4-02, M4-04 and M4-06 · Two native Codex sessions, existing sign-in only

> Two active threads keep distinct native bindings, drafts and replay cursors across restart.

> Verify the effective route on a real turn and feedback for an unavailable choice.

> Run the shared connection journey on real **Codex**, including native resume, a decision and interrupt.

- **Boundary** · New `integrations/t3/drivers/codex/live-two-thread.mjs`, and `attempt-8f.md`. Keep driver and Windows-specific D1 runner intact. A driver defect requires its own brief if the bounded probe cannot demonstrate the observation. No new credentials, arbitrary remote endpoint, or approval of tool execution.
- **Existing proof** · D1 already demonstrated one native resume, decision and interrupt. The driver vectors cover cursor semantics and unavailable capabilities; B1 already covers durable coordinator replay and legacy archives. A second repeat of the single-thread D1 journey adds little. This slice adds real two-session resume, with a supported model selected from the live catalog and a wire-level model observation when available.
- **Outcome** · Resolve the installed `codex` from PATH and use existing authenticated app-server. In an empty temporary working directory, start distinct native threads from two local IDs. Send separate harmless no-tool prompts with different random continuity markers. Stop the driver, start a new one and attach both recorded native IDs. Request each earlier marker without restating it. Assert each result belongs to its original native thread and contains only its own marker. Record redacted native IDs, observed native turns and native model from the server response if exposed. A requested model echoed by the adapter is insufficient proof of effective model. Keep phase-local cursors distinct, with no claim that driver buffer sequences persist through restart. Lack of usable existing sign-in or a supported app-server is a blocker for this slice.
- **Check** · `command -v codex` and `codex --version` → installed CLI. `node integrations/t3/drivers/codex/run-vector-tests.mjs` → 9/9. Coordinator runs `CODEX_EXE="$(command -v codex)" node integrations/t3/drivers/codex/live-two-thread.mjs` → two distinct starts and reattachments, two continuity results and a redacted route observation or explicit unavailable telemetry. Cap waits and own process shutdown.
- **Controls** · In the offline-stub exercise of the new probe, interchange the persisted native IDs → marker/thread correlation fails. Reuse the same native ID twice → distinct-bindings assertion fails before a follow-up. If server model telemetry is available, mutate the observed model field → route comparison fails. Use `node integrations/t3/drivers/codex/live-two-thread.mjs --offline-self-test` for the same validators and all applicable controls without extra live requests.
- **Limit** · No UI-to-native binding, model-picker send, unavailable native selection, retained user drafts or durable driver buffers across restart. M4-04/M4-06 still need displayed integrated route and native feedback. One provider and one account supply this evidence.

## G · M4-12 and M4-01 · Final candidate's Windows archive bytes exercised in Chromium

> One clean source revision supplies the Windows package and signed Android APK.

> Record reused source, notices, footprint and recovery after bridge restart.

- **Boundary** · `attempt-8g.md` and ignored archive/capture artifacts. No source or gate edits. Coordinator executes after integrating prior slices in a clean checkout. Use existing package tools.
- **Existing proof** · Attempt 6 content-verified the archive from `515e7ec`. The two source audits already catch missing groups, transitive assets and wrong launcher flag. The new evidence is the final candidate's archive and actual extracted UI exercised with the current browser tests.
- **Outcome and commands** · From the clean coordinator checkout run the common gate then the following. Record manifest source, T3 provenance from the pinned register, archive footprint and exact archive digest. All commands should exit 0, with package content and serial browser checks green.
```bash
pkg="$PWD/artifacts/m4-attempt-8/package"
bash eng/package-linux.sh --evidence-dir "$pkg"
archive="$pkg/CustomHarness-0.1.0-preview.1-windows.zip"
bash eng/verify-package-contents.sh "$archive"
sha256sum "$archive"
scratch=$(mktemp -d /tmp/m4-archive-browser.XXXXXX)
unzip -q "$archive" -d "$scratch"
cp -a "$ui/tests" "$scratch/desktop/$ui/tests"
node --test --test-concurrency=1 "$scratch/desktop/$ui"/tests/{viewport-smoke,theme-contract,focus-colors}.test.mjs
```
- **Controls** · Remove `js/announce.js` from a scratch ZIP and remove its manifest entry, leaving other hashes intact → closure verifier rejects. Change packaged `styles/app.css` without updating manifest → hash verifier rejects. These are archive-level controls and do not duplicate the source audits.
- **Limit** · Windows artifact bytes and extracted desktop UI only. The Windows shell, native bridge, runtime recovery and signed APK from the same revision remain open. No Windows-launch conclusion from the extracted UI.

## Blocked closure and stopping point

| Register rows | Blocker after the Linux sequence |
| --- | --- |
| M4-01, M4-04, M4-06 | Windows packaged WebView2 bridge with integrated native send, displayed route/IDs and recovery. No new fixture-only bridge or live Codex rerun as a substitute. |
| M4-02, M4-03, M4-11 | Integrated native client restart with durable drafts/cursors and real review/decision/reconnect across two supported live harnesses. DeepSeek ACP resume remains unresolved and no second authenticated route is assumed. |
| M4-05, M4-12, M4-18 | Real Windows packaged visuals, scaling, keyboard and high contrast plus Android picker, native IME, TalkBack and same-source signed APK/device walkthrough. |
| M4-07, M4-09, M4-10 | Claude plan entitlement, supported Kimi Work controller with pairing, and paired authorized ZCode with supported control respectively. No credential acquisition or reverse engineering. |
| M4-08 | Already accepted. Retain D3 evidence. |
| M4-13, M4-15, M4-19, M4-20 | Enrolled accounts, deployed identity/relay, FCM where applicable, physical Android on cellular, and an uncoached participant on the final candidate. Existing registry, signing and notification simulations stand. |
| M4-14 | Attempt 7 already proves the browser portion. Real host rename, remote identity, keyboard and physical touch remain platform/device observations. |
| M4-16, M4-17 | Physical one-handed review, native hit targets, cross-device Undo/read convergence and TalkBack. |

If only one slice can be done, do **A**. It exercises the highest-risk remaining browser composition through normal controls, supplies reusable setup for recovery and reading, and keeps the native E1 evidence boundary explicit.
