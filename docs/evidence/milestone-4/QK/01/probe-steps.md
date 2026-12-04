# QK → D4 · Disposable-task test steps for the Kimi desktop round-trip

**Precondition (unblocked):** a Kimi account with a membership tier that includes Kimi Code benefits has been signed in once on this host's Kimi desktop, and the user has approved that sign-in. Everything below is disposable and reversible. Install/probe facts this builds on: product is the Kimi Work desktop client ("Kimi" 3.2.29), per-user install at `C:\Users\Daemon\AppData\Local\Programs\Kimi`, silent install via `/S /D=<dir>`, disposable state via `--user-data-dir=<empty dir>`, remote control enabled by default with persistent `installationId`, deep links `kimi://` and `kimi-work://` registered.

Run the steps on the **interactive desktop** (the automation shell cannot pixel-capture the Electron window — see attempt-1.md blocker 3). Record: version (`Kimi.exe` FileVersionInfo must still be 3.2.29.x — the auto-updater was fetching 3.2.30), window titles, process names/paths, native task IDs, and screenshots of every labeled capture point (CP-n).

## Phase 0 · Clean probe state (5 min)

1. Quit any running Kimi instance (tray → Quit; then verify `tasklist` shows no `Kimi.exe`).
2. Choose a fresh state dir for the session: `F:\Harnesses\kimi-d4-state\` (must be empty; `--user-data-dir` isolation is proven). Delete it afterwards for cleanup.
3. Launch: `C:\Users\Daemon\AppData\Local\Programs\Kimi\Kimi.exe --user-data-dir=F:\Harnesses\kimi-d4-state\` and complete the one-time **sign-in** with the user-provided account (this is the only authorized interactive step). Confirm signed-in state in `F:\Harnesses\kimi-d4-state\logs\main.log` (no more `session=logged_out`; `TokenStore` acquires a refresh token). **CP-0:** screenshot of the signed-in home.

## Phase 1 · Create the disposable task in the desktop (10 min)

4. In the desktop app, create a new **project** named `m4-d4-disposable` and inside it one **task** with a trivially safe goal, e.g. "Summarize the three most recently modified files in F:\Harnesses\kimi-d4-state (read-only). Do not modify anything." Approvals set to **always ask** so an approval decision becomes the outstanding-decision fixture.
5. Record the **native task identity**: pick the task row, open its details; copy the task/conversation ID from the UI details or the local state (`kimi-d4-state\kimi-agent\`, `remote-control\`, or `session-history.json` may expose it; also search `main.log` for the task GUID after creation). Save as `native-task-id` in the D4 evidence sheet. **CP-1:** screenshot of the task + its ID.

## Phase 2 · Pair our client as the remote controller (10 min)

6. Desktop app: **Settings → Remote Control** (already `enabled:true` by default). Copy the displayed **access link** and/or screenshot the **QR code**. **CP-2.** Record the `installationId` from `kimi-d4-state\remote-control\store.json` and note that `devices` now gains an entry after pairing.
7. Open the access link in a browser **signed in to the same Kimi account** (this is the vendor's documented pairing requirement). Confirm the desktop's sessions/tasks are visible in the remote page — this browser page is the reference implementation of the "other client"; our client must eventually do the same over the same relay. **CP-3:** remote page showing the desktop's task list.

## Phase 3 · Round-trip, both directions (15 min)

8. **Desktop → remote:** in the desktop, start the disposable task from Phase 1 and let it hit the scripted approval point (it touches a file under the state dir with approvals always-on). Verify the **same** task appears in the remote page with the approval pending, and the native ID matches `native-task-id`. **CP-4.**
9. **Remote → desktop:** from the remote page, **approve** the pending action, then send a follow-up message on the same conversation ("add one line summarizing file count"). Verify in the desktop app that the approval landed and the follow-up appears in the same task conversation. Record both message identities. **CP-5:** both windows side by side.
10. Record the outstanding-decision case separately: create a second disposable task that asks the agent a question requiring user choice (e.g. "ask me whether to include hidden files"); confirm it surfaces as a question on the remote page and answering it unblocks the desktop task.

## Phase 4 · Disconnect / reconnect (10 min)

11. Close the remote browser tab while the follow-up runs. Verify the task keeps running on the desktop (vendor doc: closing the remote page does not stop work).
12. Reopen the access link (same account), confirm the remote page reconnects to the **same** `installationId`/task, that state converges, and the desktop's Remote device list shows one renamed device (rename it `m4-d4-controller` in Settings → Remote Control → device management, then revoke it at the end). **CP-6.**

## Phase 5 · Our-client mapping (for D4 engineering)

13. While the remote page is open, capture its network surface (devtools → Network, or a proxy): identify the relay endpoint (expect the Claw/agent WS family `wss://www.kimi.com/api-claw/bots/agent-ws` seen in `main.log`, or a dedicated remote-control relay) and the auth token shape. This is the transport D4 binds; record endpoints, message frames (task create/follow-up/approve/stop) and IDs.
14. Test one `kimi://` / `kimi-work://` deep link issued by the desktop UI (copy a real share/pair link if the UI offers one, else try `kimi://` bare) and record what the desktop does — candidate client→desktop opener route.

## Phase 6 · Cleanup and evidence

15. Desktop: stop/finish both disposable tasks, revoke the `m4-d4-controller` device, turn Remote Control off (or restore default), quit the app.
16. Delete `F:\Harnesses\kimi-d4-state\`. Uninstall is optional (keep if D4 continues): `"C:\Users\Daemon\AppData\Local\Programs\Kimi\Uninstall Kimi.exe"`.
17. Write the D4 receipt: native task IDs, pairing ID, transport endpoints/frames, both-direction evidence (CP-1…CP-6), reconnect behavior, and the M4-09 verdict (desktop edition, session identity, round-trip proven/missing).

**Success criteria:** the same native task ID is observable in both surfaces; a follow-up sent remotely appears in the desktop conversation and vice versa; an approval decision resolves remotely and unblocks the desktop; reconnect after killing the remote client restores the same task. Any failure mode (membership gate on remote page, no task list in remote page, IDs not correlatable) → record as the new exact blocker with its observed error.
