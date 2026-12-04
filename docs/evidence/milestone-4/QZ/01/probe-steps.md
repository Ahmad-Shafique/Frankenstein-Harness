# QZ / D5 · Disposable-Task Live Probe Steps (ZCode 4.1.2)

Execute this procedure **only after** the blockers in [`attempt-1.md`](attempt-1.md#53-blockers--exact-unblock-criteria) are cleared:
1. User explicitly authorizes a live probe window on the host running **ZCode 4.1.2 (`4.1.2.11125`)** (`F:\Users\Daemon\AppData\Local\Programs\ZCode\ZCode.exe`).
2. User provides/approves an authenticated **Z.ai account** (same account & matching region — Global or China — on desktop and controller).
3. The integration owner confirms the target driving path (Primary: **Remote Control**; Optional comparative fallback: **Bot Channel**).

**Safety rules during the live probe:**
- Use a **separate disposable folder/workspace** and a **separate disposable ZCode task** — never touch the user's live development tasks or repositories.
- Never commit or paste raw OAuth links, QR codes, bot tokens, bind codes, or `C:\Users\Daemon\.zcode\v2\credentials.json` / `provider_config.json` / `bot-config.v3.json` contents into receipts. Redact all secrets and account emails/IDs to non-secret aliases.
- Do not terminate unrelated ZCode tasks; stop only the disposable test task if needed.

---

## Pre-Flight: Create Isolated Disposable Desktop Task

1. Create an empty disposable directory outside the main repo, e.g., `F:\Temp\zcode-d5-probe-<YYYYMMDD>\`, with one tiny fixture file (`probe-note.txt` containing `baseline: 0`).
2. Open that disposable folder as a separate project in ZCode desktop (`4.1.2.11125`).
3. Ensure the disposable task permission mode is set to **Ask before changes** (so approval-card routing can be observed cleanly on Remote Control; record the active model name).
4. Start a **new desktop task** in that disposable project with a uniquely tagged seed prompt:
   - Prompt: `M4-D5-PROBE-SEED [id=<unique-tag>]: Read probe-note.txt and reply with its exact contents. Do not edit any files yet.`
5. Wait for the seed reply to finish in ZCode desktop.
6. Right-click the disposable task in the ZCode desktop sidebar -> copy **session ID** (documented in `zcode.z.ai/en/docs/task-management`). Record the opaque session ID (or a deterministic redacted prefix/suffix if sensitive) and the exact task title as `desktop_session_id`.

---

## Path A (Primary): Official ZCode Remote Control Probe

### Step A1 · Enable & Pair Remote Control
1. In ZCode desktop, click the bottom-left phone icon -> **Mobile remote control** (sign in if prompted; confirm account region matches).
2. Confirm connection status reads online. Click **Copy link** (do **not** record the raw link in any receipt or log).
3. Open the copied link in the authorized controller surface (browser / approved test client under D5).
4. Complete **"Sign In To Continue"** -> select matching Account region -> **"Authorize in browser"** OAuth flow with the same Z.ai account.
5. On **"Choose a computer"**, verify the host machine appears under **Online** and select it.
6. **Record:** whether the hosted web surface exposes any documented/usable transport or task identifier, and whether the host friendly name / connection identifier is visible.

### Step A2 · Existing Task Discovery & Identity Correlation
1. In **Task Home**, locate the disposable project via **By project** filter view (or **Search** for `<unique-tag>`).
2. Confirm the disposable desktop task appears with its title and state, and open it.
3. Verify that selecting the disposable task in Remote Control does **not** force-switch the active task shown in the ZCode desktop window (confirming documented behavior).
4. **Record:** exact task identifier exposed to the remote client (URL slug, session ID, or opaque handle) and confirm whether it matches `desktop_session_id`. Verify the seed reply from Step Pre-Flight.5 is visible verbatim.

### Step A3 · Tagged Follow-Up & Bidirectional Observation
1. From our controller / Remote Control composer, send a tagged follow-up on the **same existing task**:
   - Prompt: `M4-D5-PROBE-FOLLOWUP-1 [id=<unique-tag>]: Reply with "ACK-FOLLOWUP-1 <unique-tag>" and confirm the current model name. Do not edit files.`
2. Observe streaming progress and final reply **in both** the remote controller and the ZCode desktop task transcript.
3. **Record:** timestamp sent, whether the follow-up landed on the exact same `desktop_session_id` (no duplicate/forked task created), effective model reported, and side-by-side confirmation in both clients.

### Step A4 · Model Picker & Permission/Approval Card Check
1. Inspect the model picker and settings available on Remote Control for this task/new draft; record the exact list of models exposed vs ZCode desktop.
2. Send a harmless approval-triggering follow-up in the disposable folder (while in **Ask before changes** mode):
   - Prompt: `M4-D5-PROBE-APPROVAL [id=<unique-tag>]: Append one line "approved: <unique-tag>" to probe-note.txt.`
3. Verify a **Permission required** card appears in Remote Control (and shows waiting state in desktop).
4. Approve (or Deny, then retry with Allow) from the remote controller and verify:
   - Action resolves in both clients without duplicate prompts.
   - `probe-note.txt` reflects the decision.
   - Open the Remote Control **Review** side drawer and confirm the diff for `probe-note.txt` is visible.
5. **Record:** supported approval actions (`Allow`, `Deny`, etc.), any missing desktop controls, and diff visibility.

### Step A5 · Disconnect & Reconnect Recovery
1. Verify remote control remains active when closing the desktop **Mobile remote control** panel (panel hides without disconnecting — do **not** click **Stop** yet).
2. Simulate a **client-side network disconnect** (e.g., toggle offline/airplane mode or close and reopen the remote controller session) for 15–30 seconds, then reconnect.
3. Verify the remote controller reconnects/resyncs to the **same computer** and **same `desktop_session_id`** without losing prior transcript turns or creating a duplicate task.
4. Send a post-reconnect tagged follow-up:
   - Prompt: `M4-D5-PROBE-RECONNECT [id=<unique-tag>]: Reply with "ACK-RECONNECT <unique-tag>".`
5. Confirm `"ACK-RECONNECT <unique-tag>"` appears in both Remote Control and ZCode desktop on the original `desktop_session_id`.
6. *(Optional — only when user confirms ZCode desktop can be restarted outside live work)* Restart ZCode desktop while Remote Control was left enabled, verify documented **auto-restore** after sign-in and workspace restore, and verify the same `desktop_session_id` resumes.

### Step A6 · Controller Contention Scenario
1. With Controller #1 attached to the disposable task, open the same host's Remote Control link in a **second browser tab / second device** (Controller #2) signed into the same Z.ai account.
2. Select the same online host computer in Controller #2 so it takes over the single-controller slot.
3. Observe Controller #1's exact error/eviction state (vendor docs specify: *"One connection keeps one phone controller at a time. Close the extra pages, then retry on the page you want to use."*).
4. Attempt a read or send from Controller #1 while evicted; confirm no silent drop or duplicate send occurs and record the exact user-visible error/status.
5. Close Controller #2, then retry/reconnect on Controller #1.
6. Send a post-contention tagged follow-up from Controller #1:
   - Prompt: `M4-D5-PROBE-CONTENTION-RECOVERY [id=<unique-tag>]: Reply with "ACK-CONTENTION <unique-tag>".`
7. Confirm Controller #1 cleanly regains control of the same `desktop_session_id` and both clients display `"ACK-CONTENTION <unique-tag>"`.

### Step A7 · Clean Teardown
1. In ZCode desktop -> **Mobile remote control**, click **Stop** (verify remote access ends and auto-restore intent clears; verify Controller #1 can no longer send).
2. Archive or delete the disposable ZCode task and remove `F:\Temp\zcode-d5-probe-<YYYYMMDD>\`.

---

## Path B (Comparative / Fallback Only): Official Bot Channel Probe (Telegram or Feishu/Lark)

Run only if the integration owner explicitly evaluates Bot Channel as a fallback and accepts its documented **locked `yolo` mode** (no approval prompts) and chat-platform intermediary requirements.

1. **Restrict scope first:** In ZCode desktop -> **Mobile remote control -> Manage bots -> New bot**, bind a disposable test bot (Telegram via `@BotFather` HTTP token + `/bind <6-char-code>` in private chat, or Feishu/Lark via QR + private `/bind`). Immediately configure **Project access -> Selected projects** and allow **ONLY** the disposable probe directory `F:\Temp\zcode-d5-probe-<YYYYMMDD>\` (critical safety guard because Bot Channel runs locked in `yolo` / Full access mode).
2. **Select existing desktop task:**
   - Send `/status` -> record output format (check whether `desktop_session_id` or task title appears).
   - Send `/project` -> select the disposable probe workspace.
   - Send `/task` -> confirm the pre-existing desktop task (`M4-D5-PROBE-SEED`) appears in the recent task list and select it.
3. **Tagged follow-up & reply granularity:**
   - Send `/reply` -> set `Full` (on Telegram/WeChat) to verify tool-call progress visibility.
   - Send `M4-D5-BOT-FOLLOWUP [id=<unique-tag>]: Reply with "ACK-BOT <unique-tag>".`
   - Verify the reply appears in both chat and the original ZCode desktop task.
4. **Verify documented limits:**
   - Send `/mode` -> confirm locked `yolo` notice is returned (record verbatim).
   - Send `/model` -> verify provider/model listing matches desktop settings (do not mutate live desktop defaults).
   - Start a short multi-step prompt and immediately send a second plain message (and `/model`) while running -> verify exact contention rejection `"The current task is still running"` (confirm not queued) and test `/stop`.
5. **Teardown:** Click **Unbind** in ZCode desktop (takes effect immediately), delete the disposable test bot/token at the chat provider, and remove the disposable task/folder.

---

## Required Evidence Output for D5 / M4-10 Receipt

Record all items below in `docs/evidence/milestone-4/D5/<attempt>/attempt-1.md` (with all credentials, tokens, pairing URLs, and personal identifiers redacted):
- Actual ZCode desktop version (`4.1.2.11125` or newer if updated) and selected surface (Remote Control vs Bot Channel).
- Exact `desktop_session_id` vs remote/bot task handle correlation proof.
- Ordered transcript timestamps proving seed (desktop) -> tagged follow-up (our client) -> bidirectional observation -> approval/question outcome -> disconnect/reconnect follow-up -> contention eviction & recovery follow-up, all on the same task identity.
- Exact model catalog exposed, unsupported actions, and approval/permission behavior observed.
- Confirmation of clean teardown (Remote Control stopped / test bot unbound / disposable workspace removed).
