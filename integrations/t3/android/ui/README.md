# Frankenstein Harness Android UI (N1)

Inbox, reply/composer, model sheet, host details and thumb-zone review for the Frankenstein Harness
Android companion. Built against:

- **Contract:** `M4/1` — manifest SHA-256 `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581` (K0, integrated). Fixtures are read-only at `tests/fixtures/m4/contracts/`.
- **Design (V0, binding):** `docs/design/milestone-4/workflow/references-n1.md` (+ `references-u1.md`, `states.md`, `tokens.md`).
- **Build config (N0, integrated):** `integrations/t3/android/build/` — app identity (`com.frankensteinharness.mobile`, `customharness://`), signing, toolchain, cold-launch baseline.
- **Upstream reuse:** component structure is adapted from the pinned T3 mobile sources (`apps/mobile` at `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb`, read-only): the sidebar family (`WorkspaceThreadSidebar.tsx` → `ThreadNavigationSidebar`) for the drawer/list structure, the composer family (`ThreadComposer.tsx`) for the pill input + trailing send + chips, and the conversation/result-block structure from the mobile thread views — restyled with V0 `--ch-*` tokens (no raw hex in components; `src/tokens.ts` is the only value table).

## Layout

```
package.json              zero-dependency; "test" runs node --test tests/
tsconfig.json             strict; RN components excluded from the pure-type check scope
src/
  tokens.ts               V0 token objects (light/dark), sp/dp scales, radii, status labels
  motion.ts               reduced-motion resolver (all durations 0 except opacity ≤120 ms)
  accessibility/
    announcements.ts      U1 §2 exact strings + per-thread dedupe + plain-language reasons
    focusReturn.ts        U1 §4 focus-return registry (overlays → invoker; settle → Undo chip)
  contract/
    types.ts              typed M4/1 envelopes (snake_case as serialized)
    fixtures.ts           read-only loader (fs for tests; loadFixturesFromRecords for RN)
  model/                  PURE state — unit-tested with plain node
    inboxModel.ts         sections/counts, rows, display labels (+ suffix derivation),
                          row/section semantics strings, host-details field order
    reviewProjection.ts   UI-local projection over M4/1 review fixtures (B1/R1 remain
                          authoritative; components render projections only)
    readPosition.ts       since-you-last-looked divider, deep-link anchor, replay-invariant
    draftStore.ts         draft + reading-position recovery state machine (the acceptance
                          demonstration: keyboard dismissal / background / overlay / process death)
    modelSelection.ts     model sheet VM + selection rules (never substitutes silently)
  components/             React Native markup (reviewable; not unit-run)
    ThreadHeader.tsx      back · title · device line · overflow (48 dp targets)
    InboxDrawer.tsx       Needs attention / Working / Settled with counts; long-press → host details
    Transcript.tsx        bubbles, result block, question/approval card, divider, Jump to latest
    ReviewStack.tsx       route line + settle/outlined request-changes + Undo chip (no Stop)
    ReplyComposer.tsx     pill composer, send inside right, model chip reachable w/ keyboard
    ModelSheet.tsx        grab handle, harness·device header, search, one clay checkmark,
                          on-row unavailable reason, footnote, focus return to model chip
    HostDetailsSheet.tsx  device name → workspace → harness/model → status (+ native id, mono)
    PhoneReviewScreen.tsx composition root: draft store + focus registry + announcements
    demo/FixtureDrivenDemo.tsx   fixture → screen wiring example (typed integration point)
tests/                    node:test suites (32 passing) — no RN imports, run in milliseconds
```

## Run the checks

```
cd integrations/t3/android/ui
node --test tests/          # requires Node 26.13.1 on PATH; use $env:NODE for an explicit executable
```

All 32 tests pass at the committed revision; they load the 30 K0 fixtures from
`tests/fixtures/m4/contracts` read-only and assert the UI's behavior against each fixture's
own `expectation` block (review lifecycle, capabilities selection, cursor/read-position
invariant, notifications deep links, identifiers display labels).

## Provenance decisions (V0 open questions, answered for this attempt)

1. **Sheet implementation** — the model sheet/host-details markup here is the token-styled
   contract; at integration it is hosted by the pinned T3 mobile bottom-sheet/menu family
   (`@expo/ui` Compose sheets + upstream's `withAndroidModernAlertDialog` /
   `withAndroidModernPopupMenu` config plugins, which remain in the N0 overlay). Provenance:
   upstream native surface + Frankenstein Harness tokens.
2. **Route line placement** — above the primary button per the reference; wraps to its own
   line at 200% (no truncation). Confirmed against states.md §5.
3. **Undo placement** — Undo chip replaces the primary slot transiently after settle and
   takes focus (U1 §4's one deliberate move); matches the `review.completion` fixture
   (settle → undo → request-changes) and R1's pending work.
4. **Scrim opacity** — 40% black (`rgba(0,0,0,0.4)`) per the sampled reference; device
   legibility check remains for the packaged pass (M4-05).

## Typed integration points

| Consumer | Point |
|---|---|
| **E1 (live bridge)** | Components take plain-data props; replace `contract/fixtures.ts` with the live projection feed (B1/R1 receipts → `reviewProjection` inputs; H1 environment list → `inboxModel` inputs). `PhoneReviewScreenProps` is the seam (`registryLookup` + `deviceSession` + `onTapIntent` already typed for live P1 routing). |
| **P1 (notifications)** | ADOPTED: `model/notificationPreferences.ts` wraps P1's `createPreferenceStore` (rendered by `NotificationPreferencesSheet.tsx`, re-register hook per ANDROID-CONFIG §5); `model/notificationTap.ts` maps P1 `resolveTap` to nav intents with the reading anchor preserved. |
| **U1 (accessibility)** | ADOPTED per integration-patches.md N1.1–N1.4: strings via U1 `core/strings.ts` (`renderAnnouncement`), delivery via U1 `native/announcer.ts` (`createThreadAnnouncer` — dedupe, priority, IME hold + `notifyCompositionEnded`), back/draft guard via U1 `native/back-handler.ts`, reduced motion via U1 `native/reduced-motion.ts`, 48 dp targets via U1 `native/touch-target.ts` at send/Stop/review buttons. `accessibility/focusReturn.ts` remains N1-local pending U1's `focus-return-stack` adoption next attempt. |
| **B1/R1 (authoritative state)** | `reviewProjection.ts` is UI-local; at integration its inputs come from B1 receipts and its outputs only drive rendering. `matchesExpectations` remains the UI conformance check against K0 fixtures. |
| **N0 (build)** | App identity/scheme in `APP-IDENTITY.md`; this area supplies the `APP_VARIANT=production` sources; release APK path per `SIGNING.md` §4; cold-launch proof per `COLD-LAUNCH.md`. |

## Known gaps for later attempts

- TalkBack / 200% font-scale device pass (probes per U1 probes.md) — M4-18; the call sites
  are wired but not yet exercised on hardware.
- Dark theme uses the token swap only; visual comparison on hardware is V1/M4-05.
- `demo/FixtureDrivenDemo.tsx` is a composition example; the Metro `require()` wiring for
  JSON fixtures lands with the app shell (Half 2 records the build attempt).
- U1's `core/focus-return-stack.ts` (LIFO nesting) can replace the local focusReturn
  reducer for drawer→sheet nesting; local one matches the contract for single overlays.
