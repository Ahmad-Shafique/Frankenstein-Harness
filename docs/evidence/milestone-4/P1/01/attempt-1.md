# P1 · Selective Android notifications · attempt 01 · qualified (device-side), live push blocked

## 1. Assignment & Worker Takeover Record

| Field | Recorded value |
|---|---|
| Card / attempt | **P1 / 01** (Milestone 4, `M4-plan-r5`, target acceptance row **M4-19**) |
| Assignee & host | ZCode worker 6 (QZ agent), this Windows x64 host, worktree `F:\Harnesses\m4-P1-01` |
| Base SHA | **`45be643`** (`Ledger: H1 integrated at 14b2528; issue P1 attempt 01`) — the issued claim commit. Note: the ledger row for P1/01 cites base `14b2528` because the row was authored by the claim commit `45be643` itself; `45be643` is the base actually issued to this attempt. |
| Contract SHA | **`M4/1` = `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`** (integrated; fixture vectors re-run through the port below) |
| Branch / reserved paths | `m4/P1-01` / `integrations/t3/android/notifications/` + this receipt. Nothing else written; **no imports from `integrations/t3/android/ui/`** (N1 parallel area untouched). |
| Binding inputs | H1 environment registry + connect deployment record (integrated): staleness + tap routing resolve through registry-shaped lookups, never through a live relay. N0 `NOTIFICATIONS.md`: exact channel ids (`agent-alerts` HIGH / `agent-activity` LOW), POST_NOTIFICATIONS flow, native cold-launch tap, 64-entry seen list, ±10 min staleness, force-stop caveat. U1 `core/strings.ts`: exact notification-visible strings. |
| Tested revision | **`e322f65`** (cores + harness, 32/32) and **`953b851`** (simulator + docs); final receipt commit adds docs only. Checks re-run on the final tree below. |
| State | **Device-side qualification complete; real background push BLOCKED** on relay/FCM provisioning (`DELIVERY.md` §4) |

### Worker takeover record

| Record | Details |
|---|---|
| Assignment | P1/01 · ZCode worker 6 · base `45be643` · contract `M4/1` · reserved paths as above · no predecessor |
| Recoverable work | Branch `m4/P1-01`: `e322f65` + `953b851` + receipt commit, all reachable |
| Current result | Harness 32/32 PASS; simulator exit 0 (1 delivered / 3 suppressed of 4 simulated FCM data pushes); M4/1 notifications fixtures reproduced case-for-case by the TS port |
| Runtime state | No durable side effects: harness + simulator are pure node, temp-free, network-free; no account, device, or relay claims held |
| Transfer | Integrator verifies branch, merges, records integrated SHA; N1 adopts per `integrations/t3/android/notifications/README.md` "N1 adoption contract"; E1/F1 consume `DELIVERY.md` |

## 2. Deliverables

| Deliverable | Files | Notes |
|---|---|---|
| Preference model (M4/1 notifications schema) | `core/preferences.ts`, `core/types.ts` | Three independent toggles (`questionsEnabled` / `approvalsEnabled` / `completedWorkEnabled`) + `genericLockScreenPreview`, persisted **per account+device** (`<accountId>/<deviceId>` store key, schema-versioned record, corrupt-record fail-closed to safe defaults) via an injected persistence adapter N1 backs with durable storage |
| Channel + presentation layer | `core/presentation.ts`, `core/deep-link.ts`, `ANDROID-CONFIG.md` | N0 channels exactly (`agent-alerts` HIGH for all three alert categories, `agent-activity` LOW never used by P1); POST_NOTIFICATIONS flow + permission-state matrix; constant generic lock-screen public version; deep link `customharness://thread/<environmentId>/<localThreadId>(?decision=…|completion=…)` with auth gate; suppression: duplicate, stale (H1 lookup), revoked, signed-out, disabled — each yields NO notification (and tap-side refusal/re-auth for still-installed ones) |
| Qualification harness (this host) | `tests/run-tests.mjs` (node:assert only, U1 pattern) | Exact commands + output in §3 |
| Relay-stub simulator (optional deliverable) | `relay-stub/relay-stub-sim.mjs` | Four fake FCM data messages → payload → decision (H1-fixture-bound) → Android spec; defines the data-push contract for the relay (also `DELIVERY.md` §1.7) |
| Delivery record | `DELIVERY.md` | FCM/relay prerequisites 1–7 (H1 §2 + N0), OS permission states matrix (granted/denied/dont-ask × pre-13 × channel-blocked × force-stop), preference→relay-flag mapping, **blocked** real-background-push slot + unblock criteria |
| Module contract for N1 | `README.md` | Typed exports, adoption steps, self-containment guarantee |

## 3. Test results (this host, `F:\Tools\node` v26.13.1)

| Command (cwd `F:\Harnesses\m4-P1-01`) | Result |
|---|---|
| `set PATH=F:\Tools\node;%PATH%` then `node integrations\t3\android\notifications\tests\run-tests.mjs` | **32 passed, 0 failed** (exit 0) |
| `node integrations\t3\android\notifications\relay-stub\relay-stub-sim.mjs` | exit 0 — `delivered 1 of 4`: approval delivered; duplicate retry `suppress_duplicate`; settled-completion push `suppress_stale` via the H1 registry lookup; revoked-device push `suppress_revoked`; lock screen printed as the constant generic string |

Coverage summary of the 32 checks: **M4/1 fixture parity** (all five `notifications/*.json` files reproduced case-for-case, canonical deep-equal — the port is behaviorally identical to `M4ContractRules.EvaluateNotification`); preference defaults/independence/per-account+device isolation/persistence round-trip + corrupt-record fail-closed; per-preference allowed/denied incl. recovery-decision riding approvals; constant generic lock-screen content (exact strings, leak scan with a hostile `containsProjectDetailsInLockScreen: true` payload, per-category fixture bodies project-free); stale completion/decision/unknown-thread through the **H1 registry lookup** (and the static-context M4/1 path); duplicate dedupeKey; revoked/signed-out/foreign-account suppression; cold-launch routing against `fixtures/registry-fixture.json` (authorized current-state open, offline host → last-confirmed cached state `lastStateConfirmed: false`, revoked → refuse, pending → require re-auth, signed-out → sign-in, foreign account → refuse without revealing, unknown env → inbox degrade); strict deep-link grammar + builder matching the M4/1 URI pattern; exact N0 channel ids; U1 exact strings parity.

## 4. Decisions (K0 open questions + P1 policy)

| # | Decision | Rationale |
|---|---|---|
| 1 | **`recovery_decision` maps onto the approval channel/toggle** — no fourth Android category; delivered iff `approvalsEnabled`, channel `agent-alerts`; presented with U1's exact recovery string ("… needs a decision.") | K0 asked whether Android needs a fourth notification category. M4/1's schema has exactly three categories (`common.schema.json#/$defs/NotificationCategory`); adding a fourth would be an incompatible contract change for a presentation concern. Recovery decisions are user-blocking decisions in the same urgency class as approvals (U1 announcer ranks them together at priority 3), so the same toggle + channel is the simplest consistent choice; the U1 string keeps them distinguishable to the user. |
| 2 | **Failures surface inside `completed_work`** as completed-with-outcome (the unlocked body carries the outcome, e.g. "… failed."); exactly three toggles kept; relay `notifyOnFailure` is registered alongside `notifyOnCompletion` so the relay forwards failures, but the device presents them as completed-work alerts | The M4/1 category enum is fixed at three; a fourth toggle would change the contract. Grouping failure into completed-work matches the MILESTONE-4 M4-19 wording ("questions, approvals and completed-work alerts" — three independent opt-ins) and upstream's flag layout; the body text preserves the outcome information. |
| 3 | **dedupeKey grammar confirmed**: `<environmentId>/<localThreadId>/<decisionId|completionId>` | K0-proposed format; byte-identical in all five M4/1 notifications fixtures (e.g. `env-studio-7f3a/thread-0001/dec-0101`); enforced by `dedupeKeyFor` and used as the Android `alert_id`/tag. |
| 4 | **Signed-out** reuses the M4/1 action `suppress_revoked` with `suppressReason: "signed_out"`; a tap resolves to the M4/1 action `require_reauth` | M4-19 adds the signed-out case but the M4/1 action enum is closed; both reuse existing enum values (no incompatible schema change) while the reason string preserves the distinct observable semantics: no delivery, no thread data revealed, tap → sign-in gate. |
| 5 | **Defaults are opt-in** (all three alerts OFF) with `genericLockScreenPreview: true` ON | M4-19: "Opt into questions, approvals and completed-work alerts independently" — opt-in semantics; privacy default fails closed. The inbox works unchanged when alerts are off (N0 read path). |
| 6 | **Lock-screen public version is a module constant**: exactly `"Custom Harness"` / `"A thread needs your attention."` (assignment text), PUBLIC visibility only there; main notification PRIVATE | Structural guarantee beats validation: no payload field can reach the lock screen. Defense in depth: the M4/1 payload-level `containsProjectDetailsInLockScreen` flag is still evaluated (reported as `lockScreenPrivacyPreserved=false`), and `lockScreenPrivacyScan` proves zero leaks even for hostile payloads. The K0 fixture per-category generic bodies ("A thread needs your approval." etc.) remain the contract-level `lockScreenBody` and are verified project-detail-free. |
| 7 | **Staleness resolves through the H1 registry** (`resolveCurrentState` / `resolveTap` lookup), not through static relay context | M4-19: "already settled on desktop" must reflect the host-authoritative state; the integrated H1 registry (`src/Coordinator/M4/Environments/`) owns enrollment/account/viewer/offline truth. An unknown thread suppresses as stale (`thread_not_found`); an offline host's tap resolves the last-confirmed cached state (`lastStateConfirmed: false` — never implies live). |
| 8 | **Unlocked strings = U1's exact strings** (`composeUnlockedStrings` mirrors `renderAnnouncement`) | Notification text equals what TalkBack announces — one voice for the same event (U1 §2 strings taken verbatim, including the host-context form "… on Studio PC is ready for review."). |

## 5. Blocked live leg & unblock criteria

The **real background push over cellular** (M4-19's delivery leg) is **BLOCKED**: no relay
stage, no `FCM_SERVICE_ACCOUNT` for `com.customharness.mobile`, no project
`google-services.json`, no identity realm, and no provisioned device/link exist yet
(prerequisites and owners: `DELIVERY.md` §1, per H1 `integrations/t3/connect/README.md` §2/§5
and N0 `NOTIFICATIONS.md` §3).

**Unblock criteria** (then record evidence in `DELIVERY.md` §4): (a) relay stage live with
`T3CODE_RELAY_URL` in the ledger; (b) `FCM_SERVICE_ACCOUNT` + project `google-services.json`
wired into the relay and the N1 prebuild; (c) identity realm configured for device sign-in;
(d) linked publishing host + Android 7.0+ Play-services device with the signed APK. The
required evidence: host posts an approval while the app is backgrounded → generic
lock-screen preview shown → tap after auth resolves the exact thread through the H1
registry → duplicate, stale, revoked, and signed-out suppressions each observed once on the
device. Everything else in M4-19 (three independent opt-ins, generic preview content, no
duplicate/stale/revoked/disabled action) is already qualified device-side by the harness.

## 6. Evidence index (relative to Git root)

- `integrations/t3/android/notifications/core/` — types, preferences, decision, presentation, deep-link, registry-fixture adapter
- `integrations/t3/android/notifications/fixtures/registry-fixture.json` — H1-registry-shaped fixture
- `integrations/t3/android/notifications/tests/run-tests.mjs` — 32-check qualification harness
- `integrations/t3/android/notifications/relay-stub/relay-stub-sim.mjs` — end-to-end fake push simulator
- `integrations/t3/android/notifications/ANDROID-CONFIG.md` · `DELIVERY.md` · `README.md`
- Binding inputs (read-only): `docs/contracts/m4/schemas/notifications.schema.json`, `tests/fixtures/m4/contracts/notifications/*.json`, `src/Coordinator/M4/Environments/`, `integrations/t3/connect/README.md`, `integrations/t3/android/build/NOTIFICATIONS.md`, `integrations/t3/accessibility/core/strings.ts`
