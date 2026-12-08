# Selective Android notifications (card P1)

**Owner:** card P1, attempt 01 · branch `m4/P1-01` · base `45be643` · contract **M4/1** =
`ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581` · target acceptance row
**M4-19**. Self-contained module for **N1** (`integrations/t3/android/ui/`): typed exports
only, zero imports from `android/ui`, plain-Node testable (same pattern as U1).

```
core/types.ts                     M4/1 notifications-area type mirror (contract surface)
core/preferences.ts               three independent toggles, per account+device, opt-in defaults
core/decision.ts                  M4/1 EvaluateNotification port + P1 signed-out / H1-lookup extensions
core/presentation.ts              N0 channels, constant generic lock screen, U1 exact strings, dedupe key
core/deep-link.ts                 strict deep-link grammar + cold-launch tap routing (auth gate first)
core/registry-fixture-adapter.ts  H1-registry-shaped lookup built from fixtures/registry-fixture.json
tests/run-tests.mjs               node:assert qualification harness (32 checks)
relay-stub/relay-stub-sim.mjs     end-to-end fake FCM data push → decision → Android spec
ANDROID-CONFIG.md                 channel/permission/presentation spec N1 implements
DELIVERY.md                       FCM/relay prerequisites, permission matrix, BLOCKED live push slot
```

## N1 adoption contract

1. **Preferences**: `createPreferenceStore(persistence)` with a durable adapter
   (AsyncStorage/SharedPreferences); render three independent toggles (M4-19) from
   `defaultPreferences()` (all OFF — opt-in) + `genericLockScreenPreview: true`; re-register
   with the relay on every change (ANDROID-CONFIG §5).
2. **Incoming push** (native `FirebaseMessagingService` → JS or handled natively): build the
   M4/1 payload, call `evaluateNotification({ context, payload })` with
   `resolveCurrentState` bound to the H1 registry bridge — post only on `deliver`, using
   `buildAndroidNotification` (channel `agent-alerts`, PRIVATE visibility + constant generic
   public version, `dedupeKey` as alert id).
3. **Tap**: `resolveTap(uri, { signedInAccountId, viewerTokenId }, lookup)` — follow its
   action (`open_thread_current_state` / `require_reauth` / `refuse_denied`); a tap never
   advances the read anchor.
4. **Strings**: compose local notifications only via `composeUnlockedStrings` (U1's exact
   strings) — never at call sites.

## Decisions (full rationale in the receipt)

- Recovery decisions ride the **approval** preference/channel (no fourth category — M4/1 has
  exactly three); failure surfaces inside completed_work as the body's outcome; signed-out
  reuses the M4/1 `suppress_revoked` action with `suppressReason: "signed_out"`.
- Lock-screen public version is the constant **"Frankenstein Harness / A thread needs your
  attention."** (exactly; defense in depth: payload flag + constant + leak scan).
- dedupeKey grammar **confirmed**: `<environmentId>/<localThreadId>/<decisionId|completionId>`.

## Tests (this host)

```bat
set PATH=F:\Tools\node;%PATH%
node integrations\t3\android\notifications\tests\run-tests.mjs
:: expected: 32 passed, 0 failed (exit 0)
node integrations\t3\android\notifications\relay-stub\relay-stub-sim.mjs
:: expected: delivered 1 of 4; exit 0
```
