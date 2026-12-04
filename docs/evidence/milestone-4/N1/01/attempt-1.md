# N1 attempt 01 — Android inbox, composer, model sheet, host details, thumb-zone review — receipt

- **Card / attempt:** N1 / 01 (M4-plan-r6, resumed under r6/D11 dispatch mode)
- **Branch / base:** `m4/N1-01`; original base `3e851f9`; **merged main (U1/P1/C1 integrations) at `0309972`**; adopted at `69af113`; final tested SHA at the bottom.
- **Contract:** `M4/1` = `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581` (committed in `src/contract/types.ts` and asserted by tests).
- **Exclusive write area:** `integrations/t3/android/ui/` + this receipt. Half-2 build tree: `build/t3` (untracked clone inside the worktree, `build/.gitignore` marks it ignored — never committed). Vendor tree untouched.

## Check results (this host)

| Suite | Result |
|---|---|
| `node --test tests/` (integrations/t3/android/ui, zero-dep) | **47 passed, 0 failed** |
| U1 `integrations/t3/accessibility/tests/run-tests.mjs` | 37 passed, 0 failed |
| P1 `integrations/t3/android/notifications/tests/run-tests.mjs` | 32 passed, 0 failed |
| `dotnet run --project tests/ContractTests -- --m4-contracts` | 502 PASS, 0 FAIL (manifest intact on the merged tree) |
| P1 relay stub `relay-stub-sim.mjs` | not re-run this attempt (P1's own receipt covers it) |

Run: `set PATH=F:\Tools\Git\cmd;F:\Tools\dotnet;F:\Tools\node;%PATH% && cd integrations\t3\android\ui && node --test tests/`

## Half 1 — UI implementation inventory

Sources in `integrations/t3/android/ui/` (structure + provenance in the area README):

- **Inbox** (`InboxDrawer.tsx` + `model/inboxModel.ts`): Needs attention / Working / Settled with counts; decision rows sort before ready_for_review; row = one TalkBack element "«Title», «reason», «host», «section»" (U1 §6); section headers announce expanded/collapsed + count; tapping a row never clears review; long-press opens host details.
- **Host details** (`HostDetailsSheet.tsx`): device name FIRST → workspace → harness/model → status (+ native session id in mono); display labels derive the non-secret suffix ("Studio PC (7f3a)") per the identifiers fixture via `resolveDisplayLabels`.
- **Review stack** (`ReviewStack.tsx`): route line ("Codex · Studio PC") above the primary; "Mark reviewed & settle" clay filled; "Request changes" outlined; ≥52–54 dp, full width − 32 dp, 12 dp gaps; **Undo chip replaces the primary slot transiently** after settle and takes focus (U1 §4's one deliberate move); Stop is NOT here — it lives in the header run strip (`ThreadHeader.tsx`, `stopButtonProps`).
- **Composer** (`ReplyComposer.tsx`): ≥48 dp pill, send inside right end (U1 `touchTargetProps` on measured size), model chip reachable while the keyboard is open, attachment plus, queue-when-in-flight hint; draft backed by `model/draftStore.ts`.
- **Model sheet** (`ModelSheet.tsx` + `model/modelSelection.ts`): grab handle 48×4; X left (48 dp); "Select model" + "«Harness» · «Device»" header; live search; rows ≥56 dp with ONE clay checkmark; unavailable models show the plain-language reason ON the row and are unselectable; footnote "Applies to your next turn."; every dismissal path keeps the draft and returns focus to the model chip.
- **Transcript** (`Transcript.tsx` + `model/readPosition.ts`): right-aligned bubbles (max 80%), serif result heading, artifact pill ≥48 dp, question/approval card (accent-soft wash + clay label), Since-you-last-looked divider keyed to the read position (reading marker only — never moves review), Jump-to-latest pill (>240 px from tail).
- **Recovery state machine** (`model/draftStore.ts`, pure, tested in `tests/draftRecovery.test.ts`): keyboard dismissal, app background → process-death snapshot reload → foreground, and model-sheet open/close all restore draft + reading position; ONLY an accepted send clears a draft; transport replay never advances the read position (cursor.active invariant).
- **Review projection** (`model/reviewProjection.ts`): UI-local projection verified against **all five** M4/1 review fixtures' own expectations (active/completion/stale/duplicate/denied) — including the stale-settle fence, duplicate receipt replay, newer-completion re-open, and foreign-account denial. B1/R1 remain authoritative; components render projections only.

## U1 adoption (integration-patches.md N1.1–N1.4)

Planned call-site paths assumed `src/features/threads/…`; the actual tree is `src/…` — per the patch doc, the call-site contract is the function signature; divergence recorded here. Import path from `android/ui/…` to U1 is `../../../../accessibility/…` (4 levels to `integrations/t3/`).

- **N1.1** `src/accessibility/announcements.ts` rewritten as an adapter: strings ONLY via U1 `core/strings.ts` `renderAnnouncement` (local composition deleted); RN delivery via U1 `native/announcer.ts` `createNativeAnnouncer` wrapped by `createThreadAnnouncer` — dedupe, priority, **IME hold with `notifyCompositionEnded()`** on composer blur/keyboard-hide (host-context strings for non-selected threads: "Docs refresh on Balcony Laptop is ready for review."). Tested: hold/release, dedupe, host context, byte-identical strings (`tests/u1Adoption.test.ts`).
- **N1.2** U1 `native/touch-target.ts` `touchTargetProps`/`stopButtonProps` spread at: composer send, header Stop, all three review-stack buttons (measured via `onLayout`, re-applied per the patch note).
- **N1.3** U1 `native/back-handler.ts` `createBackDraftGuard` wired in `PhoneReviewScreen` (BackHandler injected): keyboard → dismiss keyboard (draft kept, press consumed); model sheet / host details / drawer → close overlay; else navigate. Draft-clearing Back behavior does not exist anywhere in the tree.
- **N1.4** `src/motion.ts` now adapts U1 `native/reduced-motion.ts` (`createUiReducedMotion`); the screen `load()`s it on mount, subscribes, and resolves all durations via `resolveMotion` (tokens.md §4: 0 ms except opacity ≤120 ms; instant scroll).

## P1 adoption (notifications/README.md §N1 adoption contract)

- **Preferences**: `src/model/notificationPreferences.ts` wraps P1 `createPreferenceStore` (fail-closed: corrupt store → safe defaults) — three independent toggles (questions/approvals/completedWork), opt-in defaults, generic preview pinned ON, per account+device, with an `onPreferenceChanged` re-register hook (ANDROID-CONFIG §5). UI: `NotificationPreferencesSheet.tsx` (three 48 dp Switch rows + privacy note), opened from the thread overflow.
- **Tap routing**: `src/model/notificationTap.ts` maps P1 `resolveTap` to N1 nav intents (`open_thread` with anchor = unseen anchor → last-read, `reauth`, `refused`, inbox fallback); a tap never advances the read anchor. Tested: signed-in/signed-out/revoked/unknown-environment/stale-target cases (`tests/p1Adoption.test.ts`).
- **Presentation/decision** remain P1's; N1 renders only what P1 resolves.

## C1 state-semantics alignment

C1's desktop state machine and N1's projection agree on the fixture-pinned semantics (same `resultingGroup`/`resultingAttentionReason` fields; settle → transient Undo chip → request-changes resumes working). No divergence found; the review fixtures are the shared arbiter.

## Half 2 — build bring-up attempt (time-boxed)

Environment prepared in this attempt: Node **26.13.1** win-x64 zip installed at `F:\Tools\node` (SHA-256 `e2edda75bfb089654705cf65a13b58933bfd5f57148e8ebda916f58a2474f1f7`, verified against nodejs.org SHASUMS256.txt), pnpm **12.14.0** via `npm i -g` into the node prefix, pnpm store redirected to `F:\Tools\pnpm-store`.

Build tree: `git clone --no-hardlinks F:\Harnesses\vendor\t3code build\t3`, checkout at the verified pin `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb`, **N0 APP-IDENTITY overlay applied** (`git diff --stat`: `apps/mobile/app.config.ts | 32 ±`): dev variant → name "Custom Harness Dev", scheme `customharness-dev`, package `com.customharness.mobile.dev`; production → "Custom Harness", `customharness`, `com.customharness.mobile`; slug `custom-harness`; version default `0.1.0`; updates disabled + upstream EAS Updates URL and projectId removed; `app.t3.codes` App Links intent filter removed.

Build step outcomes:

1. **Clone checkout defect (found + fixed):** the initial clone materialized only a fraction of the working tree (~34,000 paths staged-deleted; `apps/` absent) with a stale `.git/index.lock`. Root cause: checkout interrupted with `core.longpaths` unset (Windows MAX_PATH) leaving the lock. Fix: `git config core.longpaths true`, remove the stale lock, `git reset --hard HEAD` → clean tree, 0 status lines, `apps/` complete. Recorded because any Windows checkout of this repo needs `core.longpaths=true`.
2. **pnpm install — COMPLETED (exit 0).** `pnpm install --filter @t3tools/mobile... --filter @t3tools/scripts...`: 1,190 packages, supply-chain policy check passed (2,517 lockfile entries), content-addressable store at `F:\Tools\pnpm-store` (F:-rule held), postinstall scripts ran (only iOS-only vendored fetches failed — enriched-markdown's RaTeX xcframework warning; no Android impact). First run failed on a self-inflicted PATH ordering bug; rerun was clean. **Node 26.13.1 + pnpm 12.14.0 install the lockfile without modification** — no overlay-driven lockfile delta was needed.
3. **expo prebuild — COMPLETED (exit 0).** `APP_VARIANT=development npx expo prebuild --clean --platform android --no-install` in `build\t3\apps\mobile` with the overlay: all plugins ran (Clerk Android plugin, expo-notifications, local `.cjs` Android plugins), `android/` generated.
4. **Discovered generated toolchain (N0 TOOLCHAIN §3 pending items, now recorded):**
   - Gradle wrapper **9.4.1** (`gradle/wrapper/gradle-wrapper.properties` distributionUrl `gradle-9.4.1-bin.zip`)
   - `android.minSdkVersion=24`, `reactNativeArchitectures=armeabi-v7a,arm64-v8a,x86,x86_64`, `newArchEnabled=true`, `hermesEnabled=true` (gradle.properties)
   - Generated manifest carries the project identity: `applicationId 'com.customharness.mobile.dev'`, `versionCode 1`, `versionName "0.1.0"` — **the N0 APP-IDENTITY overlay verifiably took effect**
   - compile/targetSdk + AGP versions resolve through Expo's `expo-root-project` Gradle plugin at build time (not pinned in the repo); capture the resolved AGP from the first build log
5. **Gradle assembleDebug — TIME-BOXED OUT at the configuration/dependency stage (no error).** `gradlew.bat assembleDebug --no-daemon` with `JAVA_HOME=F:\Tools\jdk\jdk-17.0.21.1+2`, `ANDROID_HOME=F:\Tools\android-sdk`, `GRADLE_USER_HOME=F:\Tools\gradle`: Gradle 9.4.1 distribution downloaded+unpacked to F:, ~1.0 GB of AGP/Kotlin/module dependencies cached (`F:\Tools\gradle\caches`, 9,245 files), Java workers alive and accumulating CPU (configuration phase of the ~50-module Expo autolinking graph). At the 20-minute wall-clock box: **zero compile-task outputs yet, no error printed** — cold-cache dependency resolution on this host's throttled network is the bottleneck, not a build failure.
   - **Resume command (warm caches):** `F:\Harnesses\m4-N1-01\build\run-gradle.cmd` (sets JAVA_HOME/ANDROID_HOME/GRADLE_USER_HOME, runs `gradlew.bat assembleDebug --no-daemon` in the generated `android/`). Expect the first warm run to reach compile tasks; NDK/CMake (`t3-highlights` nitro, `t3-terminal` libghostty) will trigger the `sdkmanager` NDK/CMake installs of TOOLCHAIN.md §3 on first native task.

## Blocked items + unblock criteria

| Blocked | Exact unblock |
|---|---|
| First Gradle assemble (time-boxed out, in progress at close — no error) | Rerun `F:\Harnesses\m4-N1-01\build\run-gradle.cmd` (warm caches: Gradle 9.4.1 + ~1.0 GB deps already on F:). When it reaches native tasks, install NDK/CMake per TOOLCHAIN.md §3 from the versions the build requests. `node-pty`-style MSVC needs do not apply to the Android app graph. |
| APK cold-launch proof | Device/emulator per `integrations/t3/android/build/COLD-LAUNCH.md` §5 (system image ~1.6 GB + acceleration; or USB-debugging phone) — explicitly out of this attempt per the dispatch ("Do NOT start an emulator download"). |
| FCM push credential | P1/DELIVERY.md slot; needs the project Firebase app for `com.customharness.mobile(.dev)` (N0 NOTIFICATIONS.md §3) — required before `NOTIFICATIONS.md` §3.1 prebuild input is complete. |

## Typed integration points (E1 / F1)

- **E1 (live bridge):** components take plain-data props — `PhoneReviewScreenProps` is the seam. Live feed replaces `contract/fixtures.ts`: B1 receipts → `reviewProjection` inputs; H1 environment list → `inboxModel.buildInboxRow` inputs; P1 `registryLookup`/`deviceSession` props are already typed on the screen for live tap resolution.
- **F1 (release):** APP_VARIANT=production build per SIGNING.md §4 with the overlay of this attempt (recorded as `build/t3` diff); APK digest recording per SIGNING.md §5; cold-launch record per COLD-LAUNCH.md §4.
- **P1:** `NotificationPreferencesModel` (durable persistence = app shell's AsyncStorage/SharedPreferences adapter) + `onTapIntent` prop for live tap navigation.

## Final state

- Tested SHA: `69af113` (adoption) — final commit of this attempt: see `git log -1` on `m4/N1-01` (receipt + build record).
- Working tree at commit: clean except the untracked `build/` scratch area (ignored via `build/.gitignore`).
