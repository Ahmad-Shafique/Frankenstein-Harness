# DELIVERY — P1 notification delivery record (M4-19)

Card **P1**, attempt 01. This record is what E1/F1 and the M4-19 live leg need. The
device-side qualification (preferences, decision function, presentation, routing) is
complete and runs on this host; the **real background push is blocked** on relay/FCM
provisioning (§4).

## 1. Exact FCM/relay prerequisites (from H1's `integrations/t3/connect/README.md` §2 + N0 `NOTIFICATIONS.md` §3)

| # | Prerequisite | Owner / status |
|---|---|---|
| 1 | Relay deployment (`infra/relay` Cloudflare/Alchemy stack) with a public **`T3CODE_RELAY_URL`** | H1 record; **not provisioned** |
| 2 | Relay secret **`FCM_SERVICE_ACCOUNT`** = Firebase service-account JSON (FCM HTTP v1; `APNS_ENABLED=false` for an Android-only stage) | Integrator; **not provisioned** |
| 3 | Firebase project with **`com.frankensteinharness.mobile`** (+ `.dev`) registered; project `google-services.json` supplied at prebuild via `T3CODE_ANDROID_GOOGLE_SERVICES_FILE` (N0 APP-IDENTITY §5 row 12) | N1/F1 build input; **not provisioned** |
| 4 | Client build env: `T3CODE_CLERK_PUBLISHABLE_KEY`, `T3CODE_CLERK_JWT_TEMPLATE`, `T3CODE_CLERK_CLI_OAUTH_CLIENT_ID` (identity realm per H1 §2) | H1 record; **not provisioned** |
| 5 | Host-side: signed-in T3 Connect account on the host with **Publish agent activity** enabled (Settings → Sharing & access) — push only flows for linked, publishing environments | M4-13 unblock |
| 6 | Device: Android 7.0+ **with Google Play services** (FCM-capable), app installed, signed in to the same account; POST_NOTIFICATIONS granted (§2) | Physical-device day |
| 7 | Relay → device data-push contract: data-only FCM message carrying the M4/1 payload fields as strings (`notificationId, dedupeKey, category, environmentId, localThreadId, accountId, eventSequence, lockScreenTitle, lockScreenBody, unlockedTitle, unlockedBody, containsProjectDetailsInLockScreen, deepLinkUri, issuedAt, target*Id`) — demonstrated by `relay-stub/relay-stub-sim.mjs` | P1 spec (this area) |

Device credentials (FCM token via `Notifications.getDevicePushTokenAsync()`) register with
the relay per N0 §3.4/§5 — data pushes are consumed natively (`FirebaseMessagingService` in
the `t3-agent-notifications` module), so delivery needs no running JS bridge; the payload
must carry `device_id` and `user_hash = SHA-256("<userId>:<deviceId>")` (relay-side rule).

## 2. OS permission states matrix

| State | Android behavior | P1 behavior (spec for N1) |
|---|---|---|
| `granted` (POST_NOTIFICATIONS) | Alerts post to `agent-alerts` | Full alert flow: deliver per decision; lock screen shows the generic public version; inbox unaffected |
| `denied` (user refused) | No alerts posted; no system re-prompt (Android 13+: second request goes to settings) | Registration and inbox stay alive (`notificationsEnabled: false` at the relay); preferences remain editable; settings row offers an "open system settings" action — no loop re-prompting |
| `dont-ask` / permanently denied | Only the app-settings deep link can grant | Same as `denied` plus the settings deep link; never blocks thread content |
| Pre-Android 13 | No runtime permission | Alerts follow the three preferences + channel state only |
| Channel `agent-alerts` blocked by user | Channel importance `NONE` | Treated as **alerts-disabled for all three preferences** (N0 read path); inbox works; preferences UI stays enabled |
| App force-stopped | FCM delivery paused until relaunch (N0 quoted caveat) | Documented once in settings copy; no data loss — thread state syncs on reopen |

## 3. Preference ↔ relay flag mapping (replaces upstream's hard-coded `true`s)

`questions` → `notifyOnInput` · `approvals` (incl. recovery decisions) → `notifyOnApproval`
· `completed_work` (incl. failure outcome) → `notifyOnCompletion` + `notifyOnFailure`.
Registration re-fires on every preference change (signature change), permission change,
token rotation, and app/bundle change (N0 §4). Defaults are opt-in (all OFF) — a fresh
device registers with `notificationsEnabled: pushAvailable && input.notificationsEnabled`
and the three flags `false`.

## 4. Real background push — evidence slot: **BLOCKED**

| Item | Value |
|---|---|
| Required evidence | A real background push over cellular on the physical device day: host posts an approval while the app is backgrounded, the device shows the generic lock-screen preview, tap (after auth) resolves the exact thread via the H1 registry, and the duplicate/stale/revoked/signed-out device-side suppressions are each observed once (M4-19) |
| Status | **BLOCKED** — prerequisites §1.1–1.4 (relay stage, `FCM_SERVICE_ACCOUNT` for `com.frankensteinharness.mobile`, project `google-services.json`, identity realm) and a signed-in linked host + provisioned device |
| Device-side substitute qualification (done, this host) | `node integrations\t3\android\notifications\tests\run-tests.mjs` → 32/32 PASS incl. full M4/1 fixture parity; `node integrations\t3\android\notifications\relay-stub\relay-stub-sim.mjs` → 1 delivered / 3 suppressed of 4 simulated FCM data pushes with the generic public version |
| **Unblock criteria** | (a) relay stage live with `T3CODE_RELAY_URL` recorded in the ledger, (b) `FCM_SERVICE_ACCOUNT` + project `google-services.json` for `com.frankensteinharness.mobile` wired into the relay and the prebuild, (c) identity realm configured so a device can sign in, (d) linked publishing host + provisioned Android device with the signed APK installed. Then run the evidence steps above and record the capture in this slot |
