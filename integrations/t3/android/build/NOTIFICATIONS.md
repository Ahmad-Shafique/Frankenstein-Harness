# NOTIFICATIONS — notification registration inventory for the Frankenstein Harness Android client

Card **N0**. What the pinned upstream notification stack needs so P1 can "Reuse T3 Android
alert channels and deep-link routing for three independent preferences". Sources read at the
pin: `apps/mobile/src/features/agent-awareness/*` (notably `androidNotifications.ts`,
`notificationNavigation.ts`, `notificationPayload.ts`, `notificationPermissions.ts`,
`registrationPayload.ts`, `remoteRegistration.ts`), `apps/mobile/modules/t3-agent-notifications/`
(`AgentNotifications.kt` + `build.gradle`), `apps/mobile/app.config.ts`, and
`docs/user/mobile-notifications.md`.

## 1. Android channels (created natively, reused as-is)

`AgentNotifications.kt` `channels()` creates both channels on Android 8+ every configure/receive:

| Channel id | Label | Importance | Use |
|---|---|---|---|
| `agent-alerts` | "Agent alerts" | `IMPORTANCE_HIGH` (heads-up + sound; `PRIORITY_HIGH`, `DEFAULT_ALL`) | Questions, approvals, completion alerts (`postAlert` + grouped summary; grouped threads list up to five 120-char titles) |
| `agent-activity` | "Ongoing agent activity" | `IMPORTANCE_LOW`, silent | Ongoing/finished work card; Android 16+ promoted via `setRequestPromotedOngoing` (Live Updates); Android 7 gets an `AlarmManager` expiry fallback |

Also relevant: `VISIBILITY_PRIVATE` (generic lock-screen preview — the P-runbook case), 
`alert_id`-keyed dedupe with a bounded 64-entry seen list, `updated_at` staleness checks
(±10 min freshness, late pushes dropped), and suppression of alerts for the thread already on
screen (`setThreadOnScreen` fed by `notificationNavigation.ts`).

The JS side also (re)creates `agent-alerts` with HIGH importance through expo-notifications at
permission-request time (`notificationPermissions.ts`) — keep that exact id when P1 adds
preference-scoped channels.

## 2. Runtime permission

- Android 13+ requires `POST_NOTIFICATIONS`. Upstream requests it via
  `Notifications.requestPermissionsAsync()` (`notificationPermissions.ts`), gated by the mobile
  setting "Device Notifications" (`SettingsNotificationsRouteScreen.tsx`). No manifest change is
  needed beyond expo-notifications' own defaults.
- The read path treats a **blocked channel** as alerts-disabled
  (`getNotificationChannel("agent-alerts").importance != IMPORTANCE_NONE`), which is how
  "the inbox works when alerts are disabled" is satisfied: registration and the inbox
  (`notificationsEnabled: false`) stay alive while silent.
- `app.config.ts` blocks `android.permission.ACTIVITY_RECOGNITION` (expo-sensors pedometer) —
  keep that in the overlay; it is unrelated but proves the blocked-permissions mechanism.

## 3. Push credential / relay prerequisites (from `docs/user/mobile-notifications.md` + code)

1. **FCM token:** `Notifications.getDevicePushTokenAsync()` returns the Firebase token on
   Android. This requires the **google-services plugin setup**: `t3-agent-notifications/build.gradle`
   depends on `com.google.firebase:firebase-messaging:25.0.1`, and `app.config.ts` accepts
   `T3CODE_ANDROID_GOOGLE_SERVICES_FILE` → `android.googleServicesFile`. **Frankenstein Harness must
   register `com.frankensteinharness.mobile` (+ `.dev`) in its own Firebase project and supply that
   `google-services.json` at prebuild**, otherwise the build succeeds but token fetch fails and
   only local-channel notifications work.
2. **Device requirements** (quoted from `docs/user/mobile-notifications.md`): sign-in to
   **T3 Connect** on both phone and host machine ("direct/Tailscale connections alone do not
   deliver background push notifications"), **Publish agent activity** enabled on the host
   (Settings → Sharing & access), **Device Notifications** enabled on mobile, "Android requires
   Android 7.0+ and **Google Play services**" (i.e. FCM-capable devices only).
   `minSdkVersion: 24` in the build config matches the Android 7.0 floor.
3. **Relay deployment:** the phone registers with a relay
   (`packages/contracts/src/relay.ts` `RelayDeviceRegistrationRequest`): `deviceId`, `pushToken`,
   `bundleId`, `platform: "android"` + `androidApiLevel`, `appVersion`, `label`,
   `notificationPermissionGranted`, and the preference flags below. Which relay deployment
   accepts this client is H1's card ("Verify whether an authorized T3 service accepts this
   client. Otherwise qualify the upstream Connect stack under the custom app's own
   configuration"); N0 only records the client-side contract.
4. **Native push validation:** data pushes are consumed natively (`FirebaseMessagingService`
   in `t3-agent-notifications`) so delivery does not need a running JS bridge. The payload must
   carry `device_id` and `user_hash = SHA-256("<userId>:<deviceId>")` — the relay sends the
   hash instead of the account id because FCM would see it. A wrong pairing, stale
   (>±10 min) `updated_at`, or unregistered state silently drops the push.
5. **Force-stop caveat** (quoted): "Force-stopping T3 Code in Android system Settings pauses
   push delivery until you reopen the app" — same applies to Frankenstein Harness; document it for
   the user.

## 4. Registration flow inventory (what the app does and when)

- `configureAndroidAgentNotifications(deviceId, userId, scheme, ongoingEnabled)` is called with
  the mobile device id (`loadOrCreateAgentAwarenessDeviceId`), the signed-in user id, the
  **app scheme from config** (`Constants.expoConfig?.scheme` → our `customharness` /
  `customharness-dev` — identity swap is config-only), and the ongoing-activity preference.
- `remoteRegistration.ts` re-registers on: sign-in/out, push-token rotations
  (`addPushTokenListener`), permission changes, preference changes (registration signature
  includes the four `notifyOn*` flags — §5), and app version/bundle changes. Registration is
  deduplicated by that signature; statuses land in "Device Notifications" settings UI.
- Environment linking (`linkEnvironment.ts`) turns on host-side agent-activity publishing
  (`publishAgentActivity: true`) and commits the environment link with
  `notificationsEnabled: true` + `deviceId` before the device registration can deliver
  anything.

## 5. The three independent user preferences — mapping

Upstream `registrationPayload.ts` currently **hard-codes all four relay flags to `true`**:

```ts
preferences: {
  liveActivitiesEnabled,
  notificationsEnabled: pushAvailable && input.notificationsEnabled,
  notifyOnApproval: true,   // → Frankenstein Harness "approvals"
  notifyOnInput: true,      // → Frankenstein Harness "questions"
  notifyOnCompletion: true, // → Frankenstein Harness "completed work"
  notifyOnFailure: true,
}
```

The relay contract (`packages/contracts/src/relay.ts`) already carries these four booleans on
both the request and the stored registration, and `remoteRegistration.ts`'s registration
signature includes them — **so per-preference toggles are a payload change, not a contract
change**. P1's mapping:

| Frankenstein Harness preference (M4 runbook P) | Relay field | Notes |
|---|---|---|
| Approvals | `notifyOnApproval` | Permission requests from the agent on the host |
| Questions | `notifyOnInput` | Agent asks the user something |
| Completed work | `notifyOnCompletion` (+ recommend keeping `notifyOnFailure` tied to it as a fourth, separately-togglable default) | Finished review alerts; upstream has a distinct `notifyOnFailure` flag the project should surface rather than merge |

Implementation shape for P1 (recorded here for N0 completeness): store the three flags in the
mobile preferences store, feed them into `makeRelayDeviceRegistrationRequest` (replacing the
hard-coded `true`s), and re-register on change (the signature change triggers it). The native
side needs **no** change — channel routing is server-side; if the project later wants separate
Android channels per preference, mirror `agent-alerts` per flag and update the native `postAlert`
routing, which is a `t3-agent-notifications` (project copy) change.

## 6. Deep-link routing inventory (tap → exact thread)

- **Payload:** notification data contains either `deepLink` (`/threads/<environmentId>/<threadId>`,
  normalized strictly: no query/fragment/double-slash) or `environmentId` + `threadId`
  (`notificationPayload.ts` encodes both components with `encodeURIComponent`).
- **Native content intent** (`AgentNotifications.kt contentIntent`): launch intent +
  `ACTION_VIEW` with data `"$scheme:/$route"` where `route` must start `/threads/` and contain
  no `?`/`#` (otherwise `/`). Works on cold start because it is a PendingIntent on the launch
  intent — Android opens the app and delivers the URL; authentication happens through the
  app's normal signed-in flow before the route resolves (Clerk session), satisfying "Tapping
  opens the exact thread after authentication".
- **JS routing** (`notificationNavigation.ts`): `installAgentNotificationRouting(navigate)` sets
  the foreground handler (suppresses the on-screen thread), subscribes to tap responses, and
  consumes the **cold-start tap** via `Notifications.getLastNotificationResponseAsync()` with
  dedupe by response id (`handledResponseIds` + `consumeLastAgentNotificationResponse`) so a
  cold-start tap delivered both natively and through expo-notifications routes exactly once.
  `setAgentNotificationPathname(pathname)` feeds the on-screen thread path back to the native
  module for foreground suppression.
- **Scheme mapping:** with the project scheme (`customharness://`), none of the code above
  changes — `appScheme()` reads config. The K0-level path format
  `/threads/<environmentId>/<threadId>` is preserved.

## 7. What is specified here vs. owned elsewhere

| Item | Owner |
|---|---|
| Channels, permission flow, native push validation, deep-link routing | **Reused from the pin unchanged** (P1 exercises) |
| `google-services.json` for `com.frankensteinharness.mobile` | N0 spec (this file §3.1); N1/F1 supply the Firebase project + file |
| Relay deployment that accepts our device registrations | H1 |
| Three independent preference toggles (UI + payload wiring) | P1, on the mapping in §5 |
| Foreground duplicate / stale target / cold-launch-from-alert live checks | P1 + N0's cold-launch baseline ([COLD-LAUNCH.md](COLD-LAUNCH.md)) |
