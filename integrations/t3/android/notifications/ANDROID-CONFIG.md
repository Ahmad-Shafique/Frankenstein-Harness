# ANDROID-CONFIG — notification channel, permission, and presentation spec for N1

Card **P1** owns this file. N1 (`integrations/t3/android/ui/`) implements the client side
from it; this module (`integrations/t3/android/notifications/core/`) is the decision layer N1
binds. Upstream channel/permission inventory: N0's
[../build/NOTIFICATIONS.md](../build/NOTIFICATIONS.md). Contract: **M4/1**
(`ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`, area `notifications`).

## 1. Channels (create natively on every configure/receive — N0 §1)

| Channel id | Importance | Used by P1 for |
|---|---|---|
| `agent-alerts` | `IMPORTANCE_HIGH` (heads-up + sound, `PRIORITY_HIGH`, `DEFAULT_ALL`) | Questions, approvals (incl. recovery decisions), completed-work alerts — every P1 `deliver` |
| `agent-activity` | `IMPORTANCE_LOW`, silent | Ongoing/finished work card only — **never** a P1 alert (M4-19 alerts are the three preferences) |

- `VISIBILITY_PRIVATE` on the posted notification; the lock screen shows the **public
  version** only (§3).
- Grouped alerts: one group per thread (`groupKey = <environmentId>/<localThreadId>`),
  summary lists up to five 120-char titles (N0 `postAlert` grouped summary behavior).
- Dedupe on device: `alert_id` = the M4/1 `dedupeKey`
  (`<environmentId>/<localThreadId>/<decisionId|completionId>`); keep N0's bounded 64-entry
  seen list and the ±10 min `updated_at` staleness check (late pushes dropped silently).
- A blocked `agent-alerts` channel (user disabled it in OS settings) is treated as
  **alerts-disabled for all three preferences** — registration and the inbox stay alive
  (N0: "the inbox works when alerts are disabled").

## 2. POST_NOTIFICATIONS permission flow (Android 13+)

1. Request via `Notifications.requestPermissionsAsync()` at first enable of ANY of the three
   preferences (M4-19 opt-in) — not at app start.
2. Store the grant result with the preferences record; re-register on permission change
   (upstream `remoteRegistration.ts` signature pattern — N0 §4).
3. The read path treats a blocked channel as alerts-disabled; do not loop re-prompting.
4. Force-stop caveat (N0, quoted): force-stopping the app in system settings pauses push
   delivery until reopen — surface once in settings copy.

## 3. Lock-screen privacy (M4-19: "a locked phone can show a generic preview with project details hidden")

- Main notification: `visibility = PRIVATE`, so the lock screen shows the public version.
- Public version (`setPublicVersion`): `visibility = PUBLIC`, and the strings are the
  module constants — title **`Frankenstein Harness`**, body **`A thread needs your attention.`**
  and nothing else. Never build public-version strings from payload fields; the constant is
  the guarantee (tests: `lock screen: no project, host, workspace, or id detail can leak`).
- Unlocked content comes from the payload's `unlockedTitle`/`unlockedBody`, or from
  `composeUnlockedStrings` (U1's exact strings) when the app composes from a synced event.

## 4. Tap → deep link (M4-19: "Opening a notification resolves the current authorized host/thread")

- Content intent: launch intent + `ACTION_VIEW` with data
  `customharness://thread/<environmentId>/<localThreadId>(?decision=…|&completion=…)` — a
  `PendingIntent` on the launch intent so **cold start** delivers the URI (N0 §6).
- Authentication happens through the app's normal signed-in flow BEFORE the route resolves;
  the route itself is resolved by `resolveTap(uri, session, lookup)`:
  signed-out → `require_reauth` (sign-in screen), revoked viewer → `refuse_denied`,
  pending-approval viewer → `require_reauth` (approval screen), authorized → open the
  CURRENT thread state (`staleTarget` taps open current state only).
- The lookup N1 binds is the H1 environment registry bridge
  (core/registry-fixture-adapter.ts documents the exact result shape; offline hosts resolve
  their last-confirmed cached state with `lastStateConfirmed: false`).
- A tap NEVER advances the unread anchor (R1 owns read mutations); foreground taps on the
  on-screen thread are suppressed by `setThreadOnScreen` (N0).

## 5. Device registration payload (P1 preferences → relay)

Upstream hard-codes all four relay flags to `true` (`registrationPayload.ts`, N0 §5).
Frankenstein Harness replaces them with the three stored preferences (+ upstream's
`notifyOnFailure` tied to completed-work, see the receipt decision):

| Frankenstein Harness preference | Relay field |
|---|---|
| Approvals (incl. recovery decisions) | `notifyOnApproval` |
| Questions | `notifyOnInput` |
| Completed work (incl. failure outcome) | `notifyOnCompletion` (+ `notifyOnFailure` kept, surfaced with it) |

Re-register on every preference change (registration-signature change triggers it — no
extra scheduling). The relay records the flags; **the device-side decision function is the
last authority**: the relay may mis-send, the device still suppresses per preference,
duplicate, stale, revoked, signed-out (M4-19 "Duplicate, stale, revoked, and disabled alerts
cause no duplicate action").
