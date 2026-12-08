# APP-IDENTITY — project-owned Android identity for the Frankenstein Harness companion

**Canonical identity (8 December 2026):** Expo slug `frankenstein-harness`, release package `com.frankensteinharness.mobile`, and development package `com.frankensteinharness.mobile.dev`. This replaces the earlier `com.customharness.mobile` package identity; Android treats it as a different app, so the existing install and its private data are not migrated.

The `customharness://` and `customharness-dev://` URI schemes remain as the M4/1 deep-link wire contract. The shared parser and notification fixtures still use that scheme; changing it requires a separate protocol migration.

Card **N0**. This file specifies the Android identity Frankenstein Harness will ship and the exact
`app.config.ts` overlay fields needed to produce it. **No vendor file is edited**; the overlay
is applied in the project-owned mobile workspace (N1's `integrations/t3/android/ui/` build
inputs) as a copy-and-patch of the pinned `apps/mobile/app.config.ts` (the file reads repo-root
scripts and assets, so Frankenstein Harness carries its own copy next to its own workspace).

## 1. Package / applicationId

**Decision: `com.frankensteinharness.mobile`** (release), **`com.frankensteinharness.mobile.dev`**
(development client variant).

Justification:

- The upstream config gives no reason to keep `com.t3tools.t3code`: that identity belongs to
  upstream's Play listing, `assetlinks.json`, FCM project and EAS Updates project. Shipping it
  would collide with the real T3 Code app (no side-by-side install, wrong app-links claims,
  upstream push credentials).
- Upstream's variant pattern (`com.t3tools.t3code.dev` / `.preview` / bare) proves the config
  is fully parameterized per variant (`VARIANT_CONFIG.androidPackage`), so mirroring the same
  pattern with our own reverse-DNS domain is the least-diff option:
  - development → `com.frankensteinharness.mobile.dev` (dev client, side-by-side installable,
    Metro scheme `customharness-dev`)
  - release (internal distribution) → `com.frankensteinharness.mobile`
  - a `preview` variant is **omitted for now** (no preview channel until an updates project
    exists); add `com.frankensteinharness.mobile.preview` only when preview OTAs are wanted.
- `com.frankensteinharness.mobile` is not a Play-published package (internal distribution only,
  per the milestone: "The release artifact is an internally distributable signed APK"), so the
  stricter reverse-DNS rule (a domain the project controls) can be relaxed now and aligned
  later if Play publication is ever decided — a package change then requires a new app
  identity, which is acceptable pre-release.

## 2. App display name

- Release: **`Frankenstein Harness`**
- Development variant: **`Frankenstein Harness Dev`**

(Android launcher label comes from `name` in `app.config.ts`; upstream already differentiates
per variant.)

## 3. URI scheme / deep links

**Decision: `customharness://`** (release), **`customharness-dev://`** (dev client).

Upstream scheme usage and how the swap maps:

| Upstream usage | Where | Frankenstein Harness mapping |
|---|---|---|
| `VARIANT_CONFIG.scheme` → Expo `scheme` config | `app.config.ts` | Set to `customharness` / `customharness-dev` |
| Dev client launch `--scheme t3code-dev` | `package.json` scripts (`dev:client`) | `--scheme customharness-dev` |
| Native notifications read the scheme at runtime: `Constants.expoConfig?.scheme` (`appScheme()` in `androidNotifications.ts`) passed into `native.configure(...)`; `AgentNotifications.kt` stores it and builds deep-link intents | `apps/mobile/src/features/agent-awareness/androidNotifications.ts`, `modules/t3-agent-notifications` | **No code change** — the scheme flows from config |
| Thread deep links are path-only: `/threads/<environmentId>/<threadId>` (notification payloads, `notificationPayload.ts`) and joined with the app scheme via `Linking.createURL("/")+ "threads/..."` (`workspace-selection-store.ts`) | mobile src | **No change** — the path format and `/threads/` prefix are contract-level (K0) and stay |
| HTTPS App Links: `intentFilters` autoVerify on `https://app.t3.codes/threads/` (`HOSTED_APP_HOST`), plus iOS `applinks:` domains | `app.config.ts` | **Remove the autoVerify intent filter from the first Frankenstein Harness builds.** `app.t3.codes/.well-known/assetlinks.json` lists upstream package names, so auto-verification would fail anyway and the web-links fallback still works. Re-introduce App Links only when the project owns a domain whose `/.well-known/assetlinks.json` lists `com.frankensteinharness.mobile` + our signing cert SHA-256 (see SIGNING.md §6) |
| `expo-quick-actions` shortcuts and share targets | plugins | Keep as-is (they derive from the app package/scheme) |

Cold-start tap routing (notification tap → `/threads/<env>/<thread>` → `navigate`) is scheme
agnostic once `scheme` is set; covered in [NOTIFICATIONS.md](NOTIFICATIONS.md).

## 4. versionCode / versionName policy

Upstream baseline: `version: repoEnv.T3CODE_MOBILE_VERSION ?? "2.4.0"` and EAS production
`autoIncrement: true` with `appVersionSource: "remote"`. Local Gradle builds (what we ship)
get whatever the Expo template puts in `AndroidManifest.xml`/`build.gradle` (versionName =
config `version`, versionCode = template default **1**, unless overridden).

Policy for Frankenstein Harness (specified here, applied by the overlay below):

- **versionName**: project semver, start **`0.1.0`**; bump every distributed build
  (`MAJOR.MINOR.PATCH`, currently milestone-scoped). Do not reuse upstream's `2.4.0` line so
  "remote client version" records in acceptance rows are unambiguous.
- **versionCode**: monotonically increasing integer, start **`1`**, `+1` per distributed APK.
  Record `(versionCode, versionName, APK SHA-256)` per release in the release receipt
  (F1 consumes this). Keep `T3CODE_MOBILE_VERSION=<versionName>` in the project env so the
  fingerprint major version stays meaningful and `fingerprint.config.js` continues to parse.
- Keep `runtimeVersion` policy = `appVersion` for dev, `fingerprint` for release (upstream
  default) — with updates disabled initially this only matters when an updates project exists.
- OTA/updates: **`updates.enabled: false`** (env `T3CODE_MOBILE_UPDATES_ENABLED=0`) for the
  first builds — the release APK must "run independently of a development server" and must not
  consume upstream's EAS Updates project; revisit when the project owns its own EAS project
  ([SIGNING.md](SIGNING.md) §7).

## 5. Exact `app.config.ts` overlay diffs

Fields to change relative to the pinned `apps/mobile/app.config.ts` (paths use the upstream
config's own structure). Everything not listed is inherited unchanged (plugins, minSdk 24,
blockedPermissions, fonts, splash behavior, predictive back, local Android `.cjs` plugins).

| # | Field (variant-scoped where noted) | Upstream value | Frankenstein Harness value |
|---|---|---|---|
| 1 | `VARIANT_CONFIG.development.appName` | `"T3 Code Dev"` | `"Frankenstein Harness Dev"` |
| 2 | `VARIANT_CONFIG.development.scheme` | `"t3code-dev"` | `"customharness-dev"` |
| 3 | `VARIANT_CONFIG.development.androidPackage` | `"com.t3tools.t3code.dev"` | `"com.frankensteinharness.mobile.dev"` |
| 4 | `VARIANT_CONFIG.production.appName` | `"T3 Code"` | `"Frankenstein Harness"` |
| 5 | `VARIANT_CONFIG.production.scheme` | `"t3code"` | `"customharness"` |
| 6 | `VARIANT_CONFIG.production.androidPackage` | `"com.t3tools.t3code"` | `"com.frankensteinharness.mobile"` |
| 7 | `VARIANT_CONFIG.preview` | full entry | **Delete the variant** (and reject it in `resolveAppVariant` alongside `"production" | undefined` handling) |
| 8 | `config.slug` | `"t3-code"` | `"frankenstein-harness"` |
| 9 | `config.version` | `repoEnv.T3CODE_MOBILE_VERSION ?? "2.4.0"` | `repoEnv.T3CODE_MOBILE_VERSION ?? "0.1.0"` (and set `T3CODE_MOBILE_VERSION` explicitly per release) |
| 10 | `config.updates` | `{ enabled: repoEnv.T3CODE_MOBILE_UPDATES_ENABLED !== "0", url: "https://u.expo.dev/d763fcb8-d37c-41ea-a773-b54a0ab4a454", ... }` | `enabled: false` default and **delete the upstream `url`**; restore a project EAS Updates URL only when the project owns its EAS project |
| 11 | `android.intentFilters` | autoVerify `https://app.t3.codes/threads/` | **Removed** until the project owns an assetlinks-published domain (§3) |
| 12 | `android.googleServicesFile` | optional via `T3CODE_ANDROID_GOOGLE_SERVICES_FILE` | Keep the mechanism; set the env to the **project's own** `google-services.json` (project Firebase app registered for `com.frankensteinharness.mobile`) — required for FCM push, see [NOTIFICATIONS.md](NOTIFICATIONS.md) |
| 13 | `extra.eas.projectId` | `"d763fcb8-d37c-41ea-a773-b54a0ab4a454"` (upstream) | Remove or replace with the project's EAS project id when created |
| 14 | `extra.relay.url` | `repoEnv.T3CODE_RELAY_URL ?? null` | Keep the mechanism; supply the H1-owned relay URL via the project `.env` (`T3CODE_RELAY_URL`) |
| 15 | `extra.clerk.publishableKey` / `jwtTemplate` / `EXPO_PUBLIC_CLERK_GOOGLE_*` | upstream Clerk (`clerk.t3.codes`, `.env.example` values) | Project-owned Clerk instance via project `.env`, or leave unset for a signed-out local build |
| 16 | `observeEndpointUrl` / `extra.eas.observe.endpointUrl` | `https://observe.invalid` without a relay (good default) | Keep `.invalid` default; repoint only if the project runs its own relay/observe endpoint |
| 17 | Android brand assets: `android.adaptiveIcon.{backgroundColor,foregroundImage,monochromeImage}`, `androidSplashIcon`, `androidNotificationIcon`, `androidNotificationColor`, `config.icon` | upstream T3 art (`assets/…`) | Frankenstein Harness art from V0 (replace the `BRAND_ASSET_PATHS` indirection with project asset paths); adaptive background `#000000` release default may be kept or recolored |
| 18 | `config.owner` | `"pingdotgg"` | Remove or set to the project owner id |
| 19 | iOS `bundleIdentifier` / `appleTeamId` / `associatedDomains` | `com.t3tools.t3code*`, `ARK85ZXQ4Z`, `applinks:…` | Out of N0 scope (Android-first) but must not be left at upstream values if iOS is ever built |
| 20 | Dev scripts `--scheme` | `--scheme t3code-dev` | `--scheme customharness-dev` in the project's `dev:client` scripts |

Non-diff (kept deliberately): `platforms`, `orientation`, `userInterfaceStyle`,
`experiments.reactCompiler`, all local `.cjs` Android plugins, `expo-build-properties`
`minSdkVersion: 24` + R8 rules, `blockedPermissions`, fonts, `expo-widgets` widget layout,
`fingerprint.config.js` behavior, and the `t3-agent-notifications`/other local modules.

## 6. What proves the identity took effect

```powershell
# after install + overlay wiring, from the project mobile workspace:
set APP_VARIANT=production&& npx expo config --type public   # android.package == com.frankensteinharness.mobile, scheme == customharness
set APP_VARIANT=development&& npx expo config --type public   # .dev package, customharness-dev scheme
# after build, on device:
adb shell dumpsys package com.frankensteinharness.mobile | findstr /i "versionName versionCode"
```
