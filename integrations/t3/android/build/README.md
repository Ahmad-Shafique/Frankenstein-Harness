# Android build inventory — Frankenstein Harness mobile (T3-derived)

Card **N0** inventory of the pinned upstream T3 mobile workspace. All facts below were read
from the vendor checkout at the verified pin; nothing in the vendor tree was modified.

- **Vendor checkout (READ-ONLY):** `F:\Harnesses\vendor\t3code`
- **Verified pin SHA:** `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb` (matches
  `docs/MILESTONE-4.md` "T3 Code to use"; verified with `git -C F:\Harnesses\vendor\t3code rev-parse HEAD`)
- **Upstream repo / license:** <https://github.com/pingdotgg/t3code> · MIT
  (`LICENSE` at the pin)
- **Companion documents:** [APP-IDENTITY.md](APP-IDENTITY.md) · [SIGNING.md](SIGNING.md) ·
  [NOTIFICATIONS.md](NOTIFICATIONS.md) · [TOOLCHAIN.md](TOOLCHAIN.md) · [COLD-LAUNCH.md](COLD-LAUNCH.md)

## 1. Workspace and package manager pinning

From the repository root `package.json` at the pin (quoted verbatim):

```json
"engines": {
  "node": "26.13.1"
},
"packageManager": "pnpm@12.14.0"
```

- **Node:** exactly `26.13.1` (no range). Corepack/Circle: `pnpm@12.14.0` is the only supported
  package manager; `eas.json` sets `"corepack": true` on every Android/iOS build profile so EAS
  installs that exact pnpm.
- **pnpm workspace:** `pnpm-workspace.yaml` globs `apps/*`, `packages/*`, `scripts`, `infra/*`,
  `evals`, `oxlint-plugin-t3code`. The mobile workspace is `apps/mobile`
  (`@t3tools/mobile`, `"private": true`, entry `index.ts`).
- **Strict pins that affect Android builds** (`pnpm-workspace.yaml` `overrides` + `patches/`):
  react-native-reanimated `4.8.0`, react-native-worklets `0.14.0`,
  react-native-gesture-handler `3.5.0`, react-native-keyboard-controller `1.23.0`,
  react-native-webview `14.0.1`, react-native-svg `15.16.1`, react-native-pdf-jsi `6.1.0`
  ("6.1.1 cannot build Android: it downloads PDFium from a release asset that was never
  published"), `@react-native-menu/menu` `2.0.0`, `@react-native/metro-config` `0.88.1`,
  expo-modules-core `58.1.0`, `@expo/ui` `58.0.29`, expo-audio `58.0.12`,
  expo-network `58.0.5`, expo-sharing `58.0.23`, expo-widgets `58.0.29`,
  `@clerk/expo` `4.17.6` (catalog), `@clerk/expo-native-components` `0.4.8`.
  A large set of these carry `patches/` with Android fixes — the lockfile and patches are
  **first-build inputs**, not optional.
- **EAS CLI:** `eas.json` → `"cli": { "version": ">= 18.4.0" }`.
- **Mobile vendored tarballs** (`apps/mobile/deps/`, committed): `react-native-screens-5.0.0-t3.63.tgz`
  (T3 Screens fork `t3/main`) and `react-native-enriched-markdown-1.2.0-t3.20-f4d92161.tgz`
  (fork `fork/t3-mobile`). Rebuild of the native client is required whenever either changes.
- **Mobile Expo install exclusions** (`apps/mobile/package.json` → `expo.install.exclude`):
  keyboard-controller, screens, enriched-markdown, gesture-handler, svg, worklets are excluded
  from Expo's version management because they are pinned/patched/forked.
- **Autolinked from source** (`expo.autolinking.buildFromSource`): `@expo/ui`, `expo-ui`,
  `expo-notifications`, `react-native-screens`, `react-native-reanimated`,
  `@react-native-menu/menu`, `expo-audio`, `expo-video`, `expo-network`, `expo-sharing`.

## 2. Framework versions

| Component | Version at pin | Source |
|---|---|---|
| Expo SDK | **58** (`expo` `58.0.26`) | `apps/mobile/package.json` |
| React Native | **0.88.1** | `apps/mobile/package.json` |
| React / React DOM | 19.3.0 (catalog) | `pnpm-workspace.yaml` |
| expo-notifications | ~58.1.9 | `apps/mobile/package.json` |
| expo-updates | ~58.0.22 | `apps/mobile/package.json` |
| expo-dev-client | ~58.0.21 | `apps/mobile/package.json` |
| react-native-nitro-modules / nitrogen | 0.37.2 | `apps/mobile/package.json` |
| App version (default) | `"2.4.0"` (`repoEnv.T3CODE_MOBILE_VERSION ?? "2.4.0"`) | `apps/mobile/app.config.ts` |

## 3. App variants and identity as shipped upstream

`apps/mobile/app.config.ts` `VARIANT_CONFIG`:

| Variant | Name | Scheme | Android package | Notes |
|---|---|---|---|---|
| development | `T3 Code Dev` | `t3code-dev` | `com.t3tools.t3code.dev` | dev client, side-by-side install |
| preview | `T3 Code Preview` | `t3code-preview` | `com.t3tools.t3code.preview` | internal preview, fingerprint runtime policy |
| production (default) | `T3 Code` | `t3code` | `com.t3tools.t3code` | store/release build |

Project-owned replacement values are specified in [APP-IDENTITY.md](APP-IDENTITY.md).

## 4. Android build toolchain requirements

| Requirement | Value | Evidence |
|---|---|---|
| JDK | **Temurin 17** for the Gradle build; JDK 21 needed only for the Robolectric unit tests of `t3-agent-notifications` | `.github/workflows/mobile-dev-client.yml` (`distribution: temurin`, `java-version: 17`); `apps/mobile/modules/t3-agent-notifications/android/build.gradle` comment "Expo compiles modules with Java 17; Robolectric's Android 16 runtime needs 21" |
| Android SDK platform | minSdk **24** (Android 7.0, matches "Android requires Android 7.0+" in `docs/user/mobile-notifications.md`) set by `expo-build-properties` plugin | `app.config.ts` → `expo-build-properties.android.minSdkVersion: 24` |
| compile/target SDK | Materialized by `expo prebuild` from the Expo SDK 58 template; **not committed** in the repo (the generated `android/` folder is git-ignored). Expected API **36** (Android 16) — the pin contains Android-16-specific code paths (`platform version >= 36` Live Updates in `androidNotifications.ts`, "Android 16" comments in `app.config.ts` predictive-back and AgentNotifications Robolectric note). **Confirm and record the exact values from the generated `android/build.gradle` at the first prebuild.** | derived |
| Gradle wrapper / AGP | Also materialized at first `expo prebuild --clean --platform android` from the Expo SDK 58 + RN 0.88.1 template. Record `gradle/wrapper/gradle-wrapper.properties` and the AGP version from `android/build.gradle` at first build. | derived |
| NDK + CMake | **Required.** The dev-client CI comment says "Gradle installs the NDK fresh each run"; `modules/t3-highlights/android/CMakeLists.txt` compiles C/C++ (nitro), and `modules/t3-terminal/scripts/build-libghostty-android.sh` builds libghostty for Android (16 KB page alignment patches). Install an NDK/CMake pair compatible with the first prebuild's generated project. | `.github/workflows/mobile-dev-client.yml`, `apps/mobile/modules/*` |
| CI build host reference | Ubuntu 24.04 runner, `NODE_OPTIONS=--max-old-space-size=8192`, Gradle user home + ccache on a sticky disk, one APK per ABI (`x86_64`, `arm64-v8a`) | `.github/workflows/mobile-dev-client.yml` |
| Production ABI filter | `ORG_GRADLE_PROJECT_reactNativeArchitectures=armeabi-v7a,arm64-v8a` on EAS `production` | `eas.json` |
| Android Gradle heap | `withAndroidGradleHeap.cjs` local plugin adjusts the Gradle JVM heap during prebuild | `apps/mobile/plugins/` |
| Host OS for Frankenstein Harness builds | Windows 10/11 x64 (this host). Upstream CI builds on Linux; the Gradle build itself is Windows-compatible. `expo run:android` scripts in `package.json` use `VAR=value` shell syntax — on Windows set env vars with `set`/`$env:` first, or run the two commands (`prebuild`, `run:android`) separately. | derived |

## 5. Native modules the Frankenstein Harness journey touches

### Expo native packages (from `apps/mobile/package.json`, Android-relevant)

| Module | Version | Role in the journey |
|---|---|---|
| `expo-notifications` | ~58.1.9 | Permission request, `agent-alerts` channel, push token (`getDevicePushTokenAsync` → FCM), foreground behavior, tap responses (cold-start tap included) |
| `expo-updates` | ~58.0.22 | OTA updates (EAS Updates, `runtimeVersion` appVersion/fingerprint). Upstream points at upstream's EAS project — must be disabled/repointed for Frankenstein Harness builds |
| `expo-dev-client` | ~58.0.21 | Development client launcher for Metro-based dev builds |
| `expo-secure-store` | ~58.0.3 | Credentials/token storage (Clerk, relay credentials) |
| `expo-sqlite` | ~58.0.18 | On-device persistence (preferences, DB) |
| `expo-camera` | ~58.0.14 | QR pairing scans (`barcodeScannerEnabled: true`) |
| `expo-audio` | 58.0.12 | Voice input (microphone permission, `recordAudioAndroid: true`) |
| `expo-image-picker` | ~58.0.10 | Attachments |
| `expo-splash-screen` / `expo-font` / `expo-asset` / `expo-image` / `expo-blur` / `expo-glass-effect` / `expo-haptics` / `expo-keep-awake` / `expo-clipboard` / `expo-crypto` / `expo-constants` / `expo-device` / `expo-file-system` / `expo-document-picker` / `expo-image-manipulator` / `expo-linking` / `expo-network` / `expo-sharing` / `expo-web-browser` / `expo-auth-session` / `expo-sensors` / `expo-video` / `expo-symbols` / `expo-widgets` / `expo-quick-actions` / `expo-observe` | per lockfile | UI, sharing, auth browser, widgets, quick actions, observability |
| `@clerk/expo` | 4.17.6 (catalog) | Account sign-in (the phone's identity for T3 Connect / relay registration) |
| `react-native-reanimated` | 4.8.0 (patched) | Animations/transitions |
| `react-native-worklets` | 0.14.0 (patched) | Reanimated worklet runtime |
| `react-native-screens` | 5.0.0-t3.63 (T3 fork tarball) | Native stack navigation |
| `react-native-gesture-handler` | 3.5.0 (patched) | Gestures |
| `react-native-keyboard-controller` | 1.23.0 (patched) | Composer keyboard behavior (N1: "send with the keyboard visible") |
| `react-native-webview` | 14.0.1 (patched) | Preview/streams |
| `react-native-svg` | 15.16.1 (patched) | Icons |
| `react-native-pdf-jsi` | 6.1.0 (patched) | File preview |
| `react-native-enriched-markdown` | 1.2.0-t3.20 fork tarball | Thread markdown rendering |
| `react-native-nitro-modules` | 0.37.2 | Native runtime for nitro modules (highlights) |
| `@react-native-menu/menu` | 2.0.0 (patched) | Context menus (model picker menus) |
| `react-native-image-viewing` | 0.2.2 (patched) | Image viewer |
| `@expo/ui` | 58.0.29 (patched) | Compose-based UI Kit (bottom sheets etc.) |

### Local modules under `apps/mobile/modules/` (all `file:`/autolinked, Android side)

| Module | Android? | Role |
|---|---|---|
| `t3-agent-notifications` | yes | **Critical.** Native data-push handling (`AgentNotifications.kt`) so delivery works without a live JS bridge: channels `agent-alerts` (IMPORTANCE_HIGH) + `agent-activity`, freshness window ±10 min, `device_id` + SHA-256 `user_hash` validation, dedupe (`alert_id`), deep-link handoff using the app scheme, ongoing activity card + Android 16 Live Updates entry point. Depends on `com.google.firebase:firebase-messaging:25.0.1` (FCM) and `expo-notifications` |
| `t3-composer-editor` | yes | Native composer text editor |
| `t3-highlights` | yes (CMake/NDK) | nitro C++ syntax highlighting for code blocks |
| `t3-native-controls` | yes | Native controls/behaviors (dialogs, pop-up menus via the local config plugins) |
| `t3-preview-tunnel` | yes | Preview tunnel for web previews |
| `t3-review-diff` | yes | Review diff rendering (review/undo journey) |
| `t3-source-text` | iOS only | Source text primitives (no `android/build.gradle`) |
| `t3-terminal` | yes (NDK) | Ghostty terminal (`libghostty` static lib built for Android, 16 KB pages) |
| `t3-voice-transcription` | yes | Voice dictation |
| `t3-web-socket` | iOS only | WebSocket module (no Android sources) |
| `t3-widget-expiry` | yes (Android-only module) | Widget expiry scheduling for the SubscriptionUsage widget |
| `t3-subscription-widget` | (widget plugin assets) | Subscription usage widget (`expo-widgets`), Android widget target |

## 6. Upstream build commands (quoted from the pin)

From `apps/mobile/package.json` `scripts` (env-var syntax is POSIX; on Windows run the env var
and command separately):

```json
"android": "EXPO_NO_GIT_STATUS=1 expo prebuild --clean --platform android && expo run:android",
"android:dev": "APP_VARIANT=development EXPO_NO_GIT_STATUS=1 expo prebuild --clean --platform android && REACT_NATIVE_PACKAGER_HOSTNAME=localhost expo run:android",
"android:preview": "APP_VARIANT=preview EXPO_NO_GIT_STATUS=1 expo prebuild --clean --platform android && expo run:android",
"android:prod": "APP_VARIANT=production EXPO_NO_GIT_STATUS=1 expo prebuild --clean --platform android && expo run:android",
"dev:client": "APP_VARIANT=development expo start --dev-client --scheme t3code-dev --lan",
"dev:client:reset": "APP_VARIANT=development expo start --dev-client --scheme t3code-dev --clear --lan",
"eas:android:dev": "eas build --profile development -p android",
"eas:android:preview": "eas build --profile preview -p android",
"eas:android:preview:dev": "eas build --profile preview:dev -p android",
"eas:android:prod": "eas build --profile production -p android",
"config:dev": "APP_VARIANT=development expo config",
"config:prod": "APP_VARIANT=production expo config"
```

From `apps/mobile/README.md`: the dev client is installed per fingerprint via
`vp run mobile:install android [serial]` (upstream helper; on Frankenstein Harness use
`expo run:android`/`adb install` directly — see [COLD-LAUNCH.md](COLD-LAUNCH.md)), and
"Uses native modules so using Expo Go is not supported. You need to use the Expo Dev Client."

From `eas.json` build profiles (Android-relevant): `development` (`developmentClient: true`,
`distribution: internal`), `preview` (internal), `preview:dev` (`developmentClient: true`,
`android.buildType: apk`), `production` (`autoIncrement: true`,
`gradleCommand: ":app:bundleRelease -x lintVitalAnalyzeRelease -x lintVitalRelease"`,
`reactNativeArchitectures=armeabi-v7a,arm64-v8a` → an **AAB**; an APK for `adb install` comes
from `preview:dev` or a local `expo run:android --variant release`).

A release APK that does not need Metro: `expo run:android --variant release` after
`expo prebuild --clean --platform android` (JS bundle is embedded; see
[SIGNING.md](SIGNING.md) for the release-signing overlay and the independent-of-dev-server
policy).

## 7. Expected first-build inputs (prebuild + config plugins)

1. **Node modules install:** pnpm 12.14.0 / Node 26.13.1 at the repo root, `patches/` and
   `apps/mobile/deps/*.tgz` vendored tarballs applied by `pnpm-workspace.yaml`
   (`patchedDependencies`, `allowBuilds` includes the enriched-markdown tarball build).
2. **Repo-root env:** `app.config.ts` calls `loadRepoEnv()` (`scripts/lib/public-config.ts`)
   which reads `<repo-root>/.env` then `.env.local` and maps `T3CODE_CLERK_PUBLISHABLE_KEY`,
   `T3CODE_CLERK_JWT_TEMPLATE`, `T3CODE_RELAY_URL`, mobile OTLP vars into
   `EXPO_PUBLIC_*`. Upstream `.env.example` notes Connect is "disabled in a fresh clone".
   Frankenstein Harness supplies its own values (or none for a signed-out build).
3. **Brand assets from repo root** (`scripts/lib/brand-assets.ts`): development/nightly/production
   icon sets under `assets/`; Android adaptive foreground `./assets/android-icon-foreground.png`,
   monochrome, splash and notification icons under `apps/mobile/assets/`.
4. **Optional Google services:** `android.googleServicesFile` from
   `T3CODE_ANDROID_GOOGLE_SERVICES_FILE` — required for FCM push
   ([NOTIFICATIONS.md](NOTIFICATIONS.md)).
5. **Config plugins run at prebuild** (order as listed in `app.config.ts`): `expo-asset`,
   `expo-font` (DM Sans + MesloLGS-NF with Android weight fallbacks), `expo-secure-store`,
   `expo-sqlite`, share extension + `expo-sharing`, `expo-notifications` (icon/color/mode),
   `@clerk/expo`, `expo-web-browser`, `expo-quick-actions`, `expo-audio` (mic + record audio),
   `expo-camera` (barcode), `expo-image-picker`, `expo-splash-screen` (Android 12+ adaptive),
   `expo-build-properties` (`minSdkVersion: 24`, R8 keep rules for widgets InputMerger +
   `-dontwarn kotlin.MustUseReturnValues`), `expo-sensors` (motion off), `expo-widgets`
   (Android SubscriptionUsage widget), then the **8 local Android plugins**:
   `withAndroidNetworkSecurityConfig.cjs`, `withAndroidGradleHeap.cjs`,
   `withAndroidInputBackground.cjs`, `withAndroidModernPopupMenu.cjs`,
   `withAndroidModernAlertDialog.cjs`, `withAndroidPredictiveBackCompat.cjs`,
   `withAndroidWindowDisplayMetrics.cjs`, `withAndroidTabletOrientation.cjs`.
6. **Manifest-level config:** `android.predictiveBackGestureEnabled: true`,
   `blockedPermissions: ["android.permission.ACTIVITY_RECOGNITION"]`,
   https App Links intent filter on `app.t3.codes/threads/` (autoVerify) — see
   [APP-IDENTITY.md](APP-IDENTITY.md) for the project-owned replacement.
7. **Metro extras** (`metro.config.js`): workspace root watch folder, generated modules
   `@t3tools/mobile-third-party-licenses`, `@t3tools/mobile-device-stream`,
   `@t3tools/mobile-preview-stream` (written under `apps/mobile/.generated/`), Uniwind themes
   via `withUniwindConfig` (`generated-uniwind-themes.css` committed).
8. **Fingerprint** (`fingerprint.config.js`): sources `appMajorVersion` (major of
   `T3CODE_MOBILE_VERSION ?? 2.4.0` → **2**) and the Apple speech file; preview/production
   OTA matching uses the fingerprint policy, development uses `appVersion`.

## 8. Build entry points adopted by Frankenstein Harness

- Local Windows dev client: `expo prebuild --clean --platform android` + `expo run:android`
  (debug build, Metro on the LAN) — exact Windows invocation in [COLD-LAUNCH.md](COLD-LAUNCH.md).
- Local release APK (internal distribution): `expo run:android --variant release` with the
  project signing overlay — [SIGNING.md](SIGNING.md).
- No EAS cloud build is planned for Frankenstein Harness internal distribution; if used later,
  profile `preview:dev` (APK) is the closest upstream shape.

## 9. Things upstream config forces us to change (summary)

| Upstream value | Why it must change |
|---|---|
| `com.t3tools.t3code*` package | Upstream identity; Play/FCM/app-links collide |
| `t3code*` URI schemes | Reserved by the upstream app |
| `updates.url` `https://u.expo.dev/d763fcb8-d37c-41ea-a773-b54a0ab4a454` + `extra.eas.projectId` | Upstream's EAS project; our builds must not consume their OTA channels |
| `clerk.t3.codes` relying party / `EXPO_PUBLIC_CLERK_*` | Upstream Clerk instance |
| `app.t3.codes` App Links host | Domain owned by upstream; assetlinks must list our package |
| `assets/*` brand icons | Upstream brand (V0 supplies Frankenstein Harness art) |

Details and exact field diffs: [APP-IDENTITY.md](APP-IDENTITY.md).
