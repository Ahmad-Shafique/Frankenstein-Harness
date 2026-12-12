# Why Frankenstein Harness stalled before alpha

**12 December 2026 · `a2eb30d` · Not ready for alpha**

The team split the work by component and let each component finish against a different substitute for its neighbors. The one assignment responsible for joining them could only edit tests. Keep the coordinator, review store and shared UI. Give one team responsibility for taking a real project from the ordinary composer to a result the owner can review once, even after losing the connection.

I tried the [README’s first task](../../../README.md#install-and-try-it). In the shared UI running on Linux, I sent `/goal audit-probe`. The app put a result in **Needs attention** and offered **Mark reviewed & settle**. I asked the same coordinator for `/status`. It replied **“No fixture run.”** Sending the identical text through its command interface immediately created a run.

That command is supposed to start the account-free fixture. The review item came from a separate local responder. A user following the instructions can settle a result for a run that never existed.

Both Linux gates passed here, including 973 contract checks. The [audit register](../../AUDIT-FINDINGS.md#summary-register) lists 25 of 30 findings as verified fixed. The [M4 register](../../MILESTONE-4.md#acceptance-register) has **1 accepted, 16 partial and 3 open**. Across 102 first-parent commits since `59ba5eb` signed M4-08, M4-11 moved from open to partial and the accepted set stayed the same. The checks measure component behavior and the audit counts repairs. The register measures delivery of the promised journeys.

My [recovery plan](#how-to-reach-alpha) starts with one desktop route and proposes a two-route private alpha across devices. The [discipline review](#what-to-add-to-ai-engineering-discipline) covers five changes to how work is assigned and accepted. The [offline reproducer](#reproduce-the-lost-reply-offline) shows why connecting a real worker also requires a change to retry handling.

## Where the user journey breaks

### 1. The connection to the coordinator works. Execution takes a different path.

The [composer](../../../integrations/t3/desktop-ui/js/main.js) selects live mode when a host bridge exists and demo mode is off (lines 218–221). In that mode it disables both pickers (1093–1100) and sends the text as a prompt (1227–1268). The [bridge](../../../src/M4Bridge/M4BridgeCore.cs) carries `turn.send` to [FixtureServer](../../../src/Coordinator/FixtureServer.cs#L191). Its M4 branch returns before the ordinary command dispatcher. The [project planner and execution workflow](../../../src/Coordinator/FixtureServer.cs#L358) still exist separately.

The [gateway](../../../src/Coordinator/M4/LocalGateway/M4LocalGateway.cs#L234) binds a synthetic owner, local session and fixed model. It stores the harness kind as Codex while advertising “Local deterministic”. The [only turn producer here](../../../src/Coordinator/M4/LocalGateway/M4LocalTurnProvider.cs) formats three strings from the prompt. The gateway records a successful root completion with zero files and artifacts. There is no project execution or native driver call in that path. The earlier description of a status-only bridge is also obsolete. `decision.resolve` and `turn.interrupt` reach local handlers. Their effect on a native approval or running agent remains unproved.

The [Linux journey](../../../tests/m4/linux-host/linux-bridge-journey.test.mjs#L237) requires exactly three deterministic deltas. It proves real Chromium, bridge, pipe, coordinator and review plumbing. It reloads settled thread A, then tests Undo on thread B. The [test guide](../../../tests/m4/linux-host/README.md) discloses that limit. The [restart scenario](../../../eng/test-acceptance.ps1#L312) drives the pipe directly. No combination of these observations proves the same native job survives a coordinator restart and is still actionable in the installed app.

### 2. A lost reply can turn one command into two turns

I ran the nine Codex vectors successfully. Then I used the repository’s offline transport and dropped just the first `turn/start` reply while delivering its events. After the 30-second timeout I retried the same command ID and prompt.

| Observation | First call | Retry | Distinct completed turns |
|---|---|---|---|
| Reply delivered | applied | replayed | 1 |
| Reply lost | rejected_unavailable, effectApplied false | applied | **2** |

[The driver](../../../integrations/t3/drivers/codex/codex-driver.ts#L446) remembers the command as settled only after the reply. Its catch block clears the pending command and reports no effect. The [duplicate vector](../../../integrations/t3/drivers/codex/run-vector-tests.mjs#L139) waits for success before retrying. [E1](../../../tests/m4/cross-device/desktop-two-route.test.mjs#L285) models a later disconnect, after acknowledgement at the driver. Both can pass while this failure survives.

This is a reproduced adapter failure with a scripted peer. I deliberately issued the retry. I have no evidence of an automatic retry, a duplicate live charge or a user’s files being changed. Fix it before connecting a worker that can make edits.

### 3. The phone evidence is stronger than the summary and weaker than the product needs

[The second N1/02 receipt](../../evidence/milestone-4/N1/02/attempt-2.md) records a clean physical Galaxy A53 install, matching APK hashes, two cold starts and recovery after process death. It reached “No environments connected”. That build used `com.customharness.mobile` and lacked usable identity and relay configuration. The [current identity patch](../../../integrations/t3/android/build/frankenstein-harness-identity.patch) specifies `com.frankensteinharness.mobile`. Availability of that phone today is unknown.

All **52 Node tests for the Android UI** passed here. TypeScript 6.0.3 reported **34 errors** using the checked-in project. Some concern missing environment types. Others include [reviewProjection.ts](../../../integrations/t3/android/ui/src/model/reviewProjection.ts#L21) importing two types from a module that does not export them and an unresolved import in [motion.ts](../../../integrations/t3/android/ui/src/motion.ts#L16). The [configuration](../../../integrations/t3/android/ui/tsconfig.json) excludes the component directory. Zero of its ten TSX files appeared in the compiler inventory.

The [build overlay](../../../integrations/t3/android/build/apply-frankenstein-harness-overlay.ps1) handles identity, signing and an Expo workaround. I found no production mount for `PhoneReviewScreen` or the project notification policy. The [Connect record](../../../integrations/t3/connect/README.md#2-deployment-owner-decision) assigns deployment to the project. Supplying a phone and credentials alone would still leave client and host integration work.

### 4. Each native route has a different remaining risk

[The matrix check](../../../eng/route-matrix-check.sh) printed `5/5 routes PASS`. It validates five descriptions, including blocked entries. The [matrix](../../contracts/m4/route-capability.json) and M4 rows use different units of proof.

| Route | Best evidence and the next decision |
|---|---|
| Codex · M4-06 partial | [D1](../../evidence/milestone-4/D1/01/attempt-1.md#live-codex-journey-5-december-2026) exercised authenticated send, denial, interrupt and resume by ID. No terminal event followed denial within 90 seconds, and resumed history was paginated. Prove the displayed route, native outcome and recovered transcript from the composer. Start here. |
| DeepSeek Harness · M4-08 accepted | Preserve [the signed runtime result](../../evidence/milestone-4/COORDINATOR/LOG.md#attempt-4). The [D3 probe](../../../integrations/t3/drivers/deepseek/live-driver-journey.mjs#L185) spawns the process directly and recreates adapter error normalization. [Wire resume timed out](../../evidence/milestone-4/D3/02/attempt-1.md) across three shutdown methods. Qualify resume through the actual shipping adapter before relying on this as the second reconnectable route. |
| Claude Code · M4-07 open | The [ledger](../../checkpoints/M4-ASSIGNMENTS.md#next-review) records missing account entitlement. The [live constructor](../../../integrations/t3/drivers/claude/src/transport.ts#L258) also throws unconditionally after SDK loading. I reproduced that with a successful injected loader. Implement the transport, then exercise a real permission and resume. |
| Kimi Desktop · M4-09 partial | [Kimi’s paired mobile client](../../evidence/milestone-4/QK/02/attempt-1.md) reached Kimi Work. The [local code](../../../integrations/t3/drivers/kimi-desktop/route-assessment.mjs) assesses readiness. Require a supported way for this harness to control the same existing task and reconnect. Kimi CLI is a separate product path. |
| ZCode · M4-10 open | [Discovery](../../evidence/milestone-4/QZ/01/attempt-1.md) establishes the target. There is no ZCode implementation directory among the [drivers](../../../integrations/t3/drivers). Obtain an authorized account and pairing, prove supported programmatic control and contention recovery, then commit to the adapter. |

## How the work got here

**The plan identified the hard part, then allowed it to move downstream.** [Slice A](../../MILESTONE-4-RUNBOOK.md#implementation-order-on-a-future-build) asked for actual pinned T3 components and a native round trip in the package. [A0](../../evidence/milestone-4/A0/01/attempt-1.md) explicitly reported a markup spike and driver inspection. The [ledger](../../checkpoints/M4-ASSIGNMENTS.md) recorded that handback as integrated. The [card graph](../../MILESTONE-4-PARALLEL.md#work-cards-and-dependency-graph) let the driver, state and host lanes proceed against K0, while E1 inherited nine prerequisites and a write area of `tests/m4/cross-device/`. Its [actual output](../../evidence/milestone-4/E1/01/attempt-1.md) was a useful scripted fixture. Nobody could complete the missing production wiring inside that reservation.

I would have kept design exploration and vendor discovery parallel, given one owner the UI, bridge, dispatch and packaging changes for one thread, and made downstream teams consume that running example. A spike could merge while its unmet dependency stayed open. The first signed phone build should have displayed that thread, even with a controlled host, before investing in more screens.

**Verification rewarded local progress while the main dependency stayed open.** [Audit 2](../../AUDIT-FINDINGS.md#second-independent-audit-1f9f7a9-2026-12-08) found 13 of 21 previous fix claims incomplete. Later work genuinely improved authorization, journal behavior, failure reporting and packaging. [W3](../../demo/W3.md) and [W4](../../demo/W4.md) delivered the [authorized Linux work](../../BUILD-DECISIONS.md), including the best automated route through the shared UI. Both report zero M4 rows moved. Across 38 commits from `3da43c7` to HEAD there was no net change in `src/Coordinator/M4`, `src/Core/M4`, `integrations/t3/drivers` or `integrations/t3/android`. The cost was leaving the same dependency unresolved while more surfaces came to depend on it. Put the first native turn ahead of expanding parity and reuse Linux to test it on every change.

**The durable record itself lost progress.** `eafc858` added the Galaxy result. `32d9e57` preserved it. In `7140b85`, a change titled M4-03/M4-11 also rewrote M4-05, M4-12 and M4-15. It dropped the phone link and displaced newer Windows evidence. [C1/05](../../evidence/milestone-4/C1/05/attempt-1.md) did observe packaged **demo** reload continuity. [C1/09](../../evidence/milestone-4/C1/09/attempt-1.md) saw a window but could not verify Tab. The current [product brief](../../PRODUCT.md) joins the live Codex probe to the inbox and still lists missing local handlers. The README cites W2 and 928 checks while [build state](../../BUILD-STATE.md) reports 973. A link checker cannot detect a true observation disappearing or two true observations being joined incorrectly.

## How to reach alpha

I found no agreed alpha definition. The [product brief](../../PRODUCT.md#owner-decisions-still-open) leaves the first audience and packaging threshold open. **I recommend a private alpha for one owner, one enrolled Windows host, the responsive browser, a physical Android phone and two real harnesses.** This exercises both differentiators, parallel supervision and review anywhere. A single-route desktop build is the first internal pilot. It would be valuable even if the mobile service is delayed.

This is a proposed release sequence. [D05–D09 and D13](../../BUILD-DECISIONS.md) and the 20 M4 criteria stand. A narrower invitation requires the owner’s explicit decision and a visible list of unavailable features. Without that decision keep the five-route goal and all outstanding checks. Preserve Linux parity as a distinct commitment with its own desktop qualification.

### Work in this order

1. **Restore the first user action.** The integration owner should make the `/goal` comparison above a failing test in the Linux browser journey. Make the documented fixture start exactly one observable fixture run. Keep deterministic replies behind explicit demo/test selection.

   For real work, give the user a distinct project action backed by the existing [plan, approve and execute workflow](../../OPERATIONS.md#planning-estimates-and-dispatch). Show the selected project and base revision. Bind its run and task IDs to the thread so status, Activity, Changes and the result agree. Keep chat text separate from privileged project commands. Disconnect the backend and require a preserved draft with no successful review.

2. **Finish Codex end to end (AF-01, M4-01–06).** Give one delivery owner permission to change both sides of [the local protocol](../../../src/Core/M4/LocalGateway/M4LocalProtocol.cs). Keep .NET responsible for authorization, dispatch intent, bindings and durable review. Package the pinned T3 runtime and drive one instance through a supervised adapter. Verify actual imports, driver execution and notices against [the manifest](../../../integrations/t3/host/MODULE-MANIFEST.md). Record an owner decision for any departure from the promised upstream UI or runtime reuse. Match the displayed account alias, effective model, native session and turn IDs to an independent provider observation. Require streamed output, a real decision and Stop, a reviewable diff, request changes, settlement and reopen after a coordinator restart. Denial, interrupt and failure must remain distinguishable from success.

   Before dispatch, persist the command ID, recipient and payload fingerprint. Treat an unconfirmed outcome as unknown, block repeat execution and reconcile native history. Keep it visibly unresolved if the peer cannot disambiguate. Reuse the precedent in [the journal](../../../src/Infrastructure/FixtureJournal/Attempts.cs#L183). Require the lost-reply test below to pass through the integrated path, including process death.

3. **Prove parallel supervision (M4-02–04, M4-11).** Add DeepSeek after its resume check or use another qualified route. On one disposable project, have the planner give two workers disjoint tasks with a real project check. Hold a decision on B while A completes. Read A without settling it, request a revision, reject a late settle for the old result, decide B and reconnect both. Require correct diffs, unchanged user edits, independent drafts and cursors, and one effective acknowledgement. Verify the next-turn model change and a cancelled handoff. No cross-thread write, duplicate dispatch or lost review is acceptable.

4. **Take that result to the phone (AF-10, M4-13–19).** Start Android compiler repairs and service provisioning in parallel with step 1. Separate Node fixture dependencies from native code, include all components in type checking, and mount the actual inbox and notification handlers in the pinned app. Have a deployment owner enroll a host and prove discovery, account isolation and revocation in a fresh browser first. Keep native credentials on the host. Build the signed APK with the intended identity and relay settings. With Windows in the tray, switch from Wi-Fi to cellular, answer a question, retain a draft offline, resume, settle and undo the same completion. Have the browser and phone settle concurrently. Confirm one effect and convergence after process death. Test opt-in FCM, generic locked previews, stale and revoked taps, and the journey with alerts off.

5. **Qualify the candidate (AF-08/11/15, M4-05, M4-12, M4-20).** Run the Linux gates and Windows `./eng/verify.ps1 -Scope All` plus `-Scope Package -ExpectedCommit <sha>` on one clean revision. Record the Windows ZIP and signed APK hashes, browser version, service configuration identity and supported routes. Install away from the build tree. Recheck tray, archived sessions, scoped Changes, dark/light restart, keyboard, contrast, scaling, narrow actions, 200% phone text, IME, TalkBack and one-handed targets. Observe an uncoached reviewer identify the host, inspect the change, request a revision, settle on the phone and find it on desktop. Fix and repeat failed steps. For Linux, [the relocated smoke](../../evidence/milestone-5/LX-05.md) reached a demo handshake. Require a real desktop session before claiming window and tray parity.

**Make the release check stricter than the build check.** Add Android type checking and the lost-reply case to ordinary CI. Keep the deterministic tests. Add a separate candidate check that rejects a demo route, mismatched native IDs or an unavailable required service. Report each missing observation as pending even when the build passes. Block invitations on misrouting, repeated work, unauthorized access, lost state, skipped required tests or a walkthrough needing coaching.

**Release and rollback.** Keep the prior verified package and a tested way back to its saved state. [The rename](../../../README.md#install-and-try-it) changed pipes, data directories and Android identity. Test upgrade or clearly require a fresh profile before asking anyone to trust existing work. For full M4, run all five native desktop and Android journeys on the combined candidate, retain the [M3 regressions](../../MILESTONE-3.md#acceptance-register), and close all 20 rows. If a vendor offers no supported controller, document the failed operation and take a scope decision. Leave that row open.

## What to add to AI Engineering Discipline

I compared the 23 disciplines and checklist at `85bb47bc732ee9269f8981543df3b780a77b7445` in `/home/dev/projects/AI-Engineering-Discipline`. Receipts (03), failing controls (04–05), clean packages and real devices (07–08), test levels (14), authorization (16), boundary tests (17), audit closure (18), serialized integration (19) and owner demos (23) cover much of this history. Keep applying them. The [withdrawal of the picker fix claim](../../evidence/milestone-4/COORDINATOR/LOG.md#attempt-8c-8e-coordinator-note) after the base also passed is a good example.

I would add these specific checks. The first is a planning rule. The others fit existing pages.

| Proposed discipline | Failure that earned it | Review question and enforcement |
|---|---|---|
| Give unfinished integration a capacity limit | A0’s missing round trip survived successive waves. E1 was assigned the outcome with a tests-only boundary. | Who can change the producer, consumer and packaging today? Allow one unfinished critical journey at a time. If it survives a wave without advancing, direct the next available capacity to its first failing step or an owner decision. Keep unrelated vendor discovery bounded. Track the age of that step separately from worker utilization. |
| Require evidence to refer to the same event (03, 17, 23) | A native Codex receipt and a working deterministic inbox were combined into a demo claim. Reload and Undo used different threads. | Can the reviewer follow one candidate, host, thread, command, native turn and completion from independent observations? Deliberately swap in a second valid run’s receipt. The combined claim must fail even though both receipts pass individually. Label simulation at the point where it enters the path. |
| Test loss on both sides of each acknowledgement (14, 17) | The client-disconnect check passes while loss of the provider reply duplicates work. | For each irreversible send, drop the request before acceptance, then drop the reply after acceptance, then restart before persistence or before client acknowledgement. Count effects at the receiver. Require zero or one as appropriate, or explicit uncertainty with retry blocked. The [runbook](../../MILESTONE-4-RUNBOOK.md#shared-contracts) already calls for reconciliation. The addition is testing every point where a different party can lose certainty. |
| Preserve facts and expire their applicability separately (03, 09, 18) | The physical install fell out of M4-15, yet a renamed APK could also inherit undeserved credit. | Keep an indexed observation with its build, package identity, environment and supersession reason. Reject an unrelated row edit that removes an observation. Change the package ID in a test and require the old install to stay visible as historical while current qualification becomes pending. Generate current counts and summary links from that index. |
| Compare the effects of advertised entry points (10, 14) | `/goal` worked on the pipe and produced an unrelated review in the composer. | Execute each getting-started example through the documented control and its authoritative command on fresh equivalent state. Compare run creation, recipient, effects and failure behavior. A success message without the promised state change fails the example. |

At the next review, open the installed product, give it a new task and ask **“Which real run produced this result, and what happens if I lose the reply?”** Let the first missing answer decide the next assignment.

## Verification record

This file is the audit receipt. I inspected `/home/dev/work/retro-codex` at detached HEAD `a2eb30d2e3a9fadd64ab14b601b1489eea9e0de2`, matching local `main`, one worktree, clean tracked files and pre-existing untracked `BRIEF.md`. Reference checkout was clean on `main`. I reviewed the repository directly and resumed no assignments. I ran builds and probes with the checkout mounted read-only in Bubblewrap, a private temporary filesystem, .NET SDK 9.0.300, Node 26.14.0 and Chromium via `C1_BROWSER_PATH`. The two gates ran before writing this report.

| Check run from the root | Exit | Observation |
|---|---:|---|
| `bash eng/verify-linux.sh` | 0 | 297 / 503 / 58 / 37 / 78, 61 desktop assets, package and demo guards passed |
| `bash eng/verify-all.sh` | 0 | 23 named suites including 21 desktop tests and one Linux host journey. The Windows CSV branch explicitly skipped even though the summary said `pending=none`. |
| `bash eng/route-matrix-check.sh` | 0 | Five valid entries |
| `node --test integrations/t3/android/ui/tests/` and `node integrations/t3/drivers/codex/run-vector-tests.mjs` | 0 each | 52 and 9 passed respectively |
| `tsc --noEmit --listFilesOnly -p integrations/t3/android/ui` then `tsc --noEmit -p integrations/t3/android/ui` | 0, 2 | Inventory excludes the screens. Compilation produced 34 diagnostics. |
| `node --input-type=module` with injected successful `loadSdk` for `createClaudeAgentSdkTransport` | 1 | Probe caught “live transport not wired” after loading |
| `node --input-type=module` with the [Linux journey’s harness](../../../tests/m4/linux-host/linux-bridge-journey.test.mjs) | 1 | Custom parity assertion failed. Start fresh Coordinator and LinuxHost without demo, confirm coordinator echo, click New thread, send `/goal audit-probe`, wait for attention, query `/status`, then send the same text as `Command.Text`. Only the latter created a run. |
| `git diff --exit-code 3da43c7..HEAD -- src/Coordinator/M4 src/Core/M4 integrations/t3/drivers integrations/t3/android` and `git diff 7140b85^ 7140b85 -- docs/MILESTONE-4.md` | 0 each | Unchanged subtrees and the unrelated evidence edits, respectively |
| `bash eng/check-evidence.sh` and `bash eng/check-links.sh` after writing | 0 each | Evidence policy and local links passed |

### Reproduce the lost reply offline

Run once as shown (exit 0), then with `DROP=1` (exit 1 after timeout). The probe uses only the in-memory stub and writes no fixture files.

```bash
DROP=0 node --input-type=module <<'JS'
import { CodexDriver } from './integrations/t3/drivers/codex/codex-driver.ts'
import { CodexOfflineStub } from './integrations/t3/drivers/codex/codex-app-server-stub.ts'
const stub = new CodexOfflineStub()
const attach = stub.attachClient.bind(stub)
let drop = process.env.DROP === '1'
stub.attachClient = client => attach({ send(line) {
  if (drop && JSON.parse(line).result?.turnId) { drop = false; return }
  client.send(line)
}})
const d = new CodexDriver({ environmentId:'audit', codexExe:'unused', offlineStub:stub })
await d.start()
d.enableEventMapping()
const { nativeThreadId:id } = await d.startThread('review')
for (let i = 0; i < 2; i++) console.log((await d.submitTurn(id, 'cmd', 'once')).outcome)
const done = d.streamEvents(id, 0).filter(e => e.eventKind === 'turn_completed')
console.log(done.map(e => e.nativeTurnId))
if (done.length !== 1) process.exitCode = 1
JS
```

I did not run Windows, Electron desktop, APK, device, account, relay, FCM or live provider checks. Historical receipts establish only their recorded conditions. The immediate blocker is local and reproducible. Make the documented start action create the intended run, then prove a single native effect under reply loss before trusting its review item.
