# QK attempt 2 · Kimi Desktop paired-state probe (Remote Control armed)

- **Date:** 5 December 2026.
- **Mode/owner:** ZCode direct mode, integration owner on local `main`; continues the QK probe card after the user installed/signed in Kimi Work Desktop and paired their mobile. No executor threads dispatched; no other claims touched. Contract `M4/1`.
- **Predecessor:** [QK attempt 1](../01/attempt-1.md) (signed-out probe; blocker was account + membership + pairing).

## Product state observed (5 December, ~10:28–10:47 local)

| Item | Observed |
|---|---|
| Product / edition | Kimi Work desktop, **version 3.2.31** (`x-msh-version` on all gateway traffic; newer than attempt 1's 3.2.29), Windows, packaged |
| Sign-in | **Signed in** — `authPresent: present` on every `www.kimi.ai` / `www.kimi.com` gateway call; `ownerUserId` recorded in Remote Control store; `kimi_work_login_success` tracked; membership tier reads **Free** (telemetry `membership: "Free"`) — RC enrolled anyway |
| Remote Control | **Enabled and cloud-registered** (`remote-control\store.json`: `enabled: true`, `installationId e0825967-…`, `serverId 1a24476a-…`); gateway surface `kimi.gateway.work.v1.RemoteControlService` — `EnrollServer`, `RefreshDeviceToken`, `ListClients`, `RemoveServer` observed in `main.log` |
| Local control daemon | `kimi-webbridge` **v2.0.40** (self-upgraded from v2.0.39) listening on `127.0.0.1:10086`; `GET /status` → `{"extension_connected":false,…,"skills":[],"running":true}`; identity file holds `device_id` only |
| Pairing | User paired their **mobile** at our request. The desktop's local `devices` list stayed empty (server-side pairing), so verification is by behavior, below |

## Live round trip (mobile → desktop, observed on the desktop's own records)

The user sent `[D4-PROBE] Reply with exactly this sentence and nothing else: D4 round trip ready.` from the paired phone. The desktop's `logs/main.log` recorded the full arrival and execution ([redacted excerpt](rc-log-excerpt.log)):

1. `10:42:44` — `kimi_work_send_message_attempt` ×2 → `[DaimonHost] notif conversations.changed` ×3 (inbound message materialized) → **`[KAgent:user] send_message` with native key `agent:main:main:conversation:67b7d56f-c7fe-4134-a976-853cc556d035`**, operationId `08e6834c-de96-4fed-a4c4-f51b58894862`, `len: 2`, mode `act-without-as…`
2. `10:42:53` — `AgentService/CreateConversation` at `www.kimi.ai` (cloud conversation created for the desktop-run task); `conversations.list` → `sessions=1 conversations=2`
3. Agent activity on the desktop: `workspaceTrust.get`, `skills.list`, `workspace.listProjects` — the task executed **on the desktop host**
4. `10:45:51` — **`notify_turn_complete`** for conversation `agent:main:main:conversation:aa03a13f-5481-4030-93ec-f4473c3173fe`, `turnId 9034876b-cdeb-4f31-9903-4dbfd4be6709`, turn-attribution `terminal=complete`, `kimi_work_segment_complete`, and `open_conversation_from_notification` (desktop opened the conversation from the mobile-originated notification)

**Native session identity (M4-09 requirement):** desktop edition Kimi Work **3.2.31** Windows packaged; conversation keys in the `agent:main:main:conversation:<uuid>` namespace with per-turn `turnId` uuids; a second turn/conversation (`aa03a13f-…` / `9034876b-…`) completed after the first (`67b7d56f-…`), consistent with the probe being sent twice.

## What this proves and what remains

- **Proven:** the paired-mobile → desktop control channel works end to end; the desktop executes mobile-initiated tasks as native conversations with observable ids, turn completion, and notification-driven opens; the RC gateway service and its four operations (`EnrollServer` / `RefreshDeviceToken` / `ListClients` / `RemoveServer`) are named in the product's own logs — the frame mapping that [D4's assessment](../../../integrations/t3/drivers/kimi-desktop/README.md) said was missing is now substantially captured.
- **Remains for M4-09's full journey:** (1) confirm the assistant's reply text (`D4 round trip ready.`) — message bodies are not logged and the desktop UI was on another surface at capture time; the user can confirm on phone/desktop; (2) the reverse direction — **the custom harness acting as the controller** — needs the D4 driver to speak the captured RC surface (`RemoteControlService` + pairing identity) or the local `control.v1`; that is a driver-binding card like D3/02; (3) reconnect/repeat demonstration after the binding exists.
- Secret handling: log excerpt redacted (telemetry appkey stripped); identity/token stores were read for presence only and their values are not reproduced here.
