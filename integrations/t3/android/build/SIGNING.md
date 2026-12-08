# SIGNING — internal-distribution signing plan for the Frankenstein Harness Android APK

Card **N0**. Android-only. Target artifact: a release-mode, self-contained signed APK
installable with `adb install -r`, run independently of any dev server (see §7).
Upstream's `eas.json` uses EAS-managed keystores; Frankenstein Harness signs **locally** with a
project-owned keystore.

## 1. Keystore location and lifecycle

- **Directory:** `%FH_ANDROID_TOOL_ROOT%\android\keystore\` — **never committed** (outside every Git tree;
  set `FH_ANDROID_TOOL_ROOT` to a private tool directory outside repositories). If the directory must ever be relocated, keep
  it out of all repositories; the vendor `apps/mobile/.gitignore` already ignores `*.jks`,
  `*.keystore`-style artifacts but do not rely on that.
- **One release keystore for the internal distribution**, distinct from the debug keystore the
  Gradle plugin auto-generates (`%USERPROFILE%\.android\debug.keystore`), and distinct from
  anything upstream uses (EAS credentials are upstream's, never pulled here).
- **Back it up once** (copy to at least one offline location) — losing it means every install
  afterwards requires uninstall-first (signature change), losing app data and the recorded
  install chain.

## 2. Keystore generation (keytool)

Run from any directory with `JAVA_HOME` set to the JDK 17 installation (see [TOOLCHAIN.md](TOOLCHAIN.md))
(keytool ships with the JDK installed per [TOOLCHAIN.md](TOOLCHAIN.md)):

```bat
mkdir "%FH_ANDROID_TOOL_ROOT%\android\keystore"
keytool -genkeypair -v ^
  -keystore "%FH_ANDROID_TOOL_ROOT%\android\keystore\frankenstein-harness-release.keystore" ^
  -alias frankenstein-harness ^
  -keyalg RSA -keysize 4096 -sigalg SHA256withRSA ^
  -validity 10000 ^
  -dname "CN=Frankenstein Harness Internal, OU=Frankenstein Harness, O=Frankenstein Harness, C=US"
```

- Passwords: prompt (`keytool` will ask for keystore and key password) — never pass them as
  command-line arguments (they leak into shell history / process listings). Store them in a
  local secret store, not in the repo.
- RSA 4096 + SHA256withRSA, 10000-day validity: exceeds Play requirements, fine for internal
  distribution and avoids mid-project expiry.

**Status: generated at build time (N1/F1), not in this attempt** — this card specifies the
commands; the keystore is created when the first release APK is built. Record the creation
date and alias in the build receipt.

## 3. Gradle signingConfig overlay

`expo prebuild` regenerates `android/app/build.gradle` on every build (`--clean`), so the
signing config must be applied **after prebuild, as code, not by hand-editing**. Two
supported mechanisms (pick one, N1 lands it):

**Option A (preferred): a small local config plugin** in the project mobile workspace
(same pattern as upstream's `plugins/withAndroidGradleHeap.cjs`) that appends to
`android/app/build.gradle` during prebuild:

```groovy
// applied by the mod after prebuild generates the project
android {
  signingConfigs {
    release {
      storeFile file(System.getenv("FH_KEYSTORE_PATH") ?: "../keystore/frankenstein-harness-release.keystore")
      storePassword System.getenv("FH_KEYSTORE_PASSWORD")
      keyAlias System.getenv("FH_KEY_ALIAS") ?: "frankenstein-harness"
      keyPassword System.getenv("FH_KEYSTORE_PASSWORD")
    }
  }
  buildTypes {
    release {
      signingConfig signingConfigs.release
      // keep v2 signing (default) so adb install and signature checks work unchanged
    }
  }
}
```

**Option B: `gradle.properties` read by a generated-config patch** — same fields via
`CH_RELEASE_STORE_FILE=...` etc. Option A keeps `expo prebuild --clean` reproducible without
post-processing, which is the property F1's clean-candidate rebuild needs.

Credentials are supplied per build as environment variables (`FH_KEYSTORE_PATH`,
`FH_KEYSTORE_PASSWORD`, `FH_KEY_ALIAS`) — set in the shell, never written into the repo.

## 4. Build the signed release APK

```bat
rem from the project mobile workspace (project-owned copy of apps/mobile)
set APP_VARIANT=production
set EXPO_NO_GIT_STATUS=1
set T3CODE_MOBILE_UPDATES_ENABLED=0
set FH_KEYSTORE_PATH=%FH_ANDROID_TOOL_ROOT%\android\keystore\frankenstein-harness-release.keystore
set FH_KEYSTORE_PASSWORD=...
set FH_KEY_ALIAS=frankenstein-harness
npx expo prebuild --clean --platform android
cd android && gradlew.bat assembleRelease
rem output: android\app\build\outputs\apk\release\app-release.apk
```

(`expo run:android --variant release` is the upstream equivalent but also tries to install to a
connected device; `gradlew assembleRelease` produces just the artifact. `--variant release`
embeds the JS bundle — no Metro needed at runtime.)

## 5. SHA-256 digest recording procedure

Record all of these in the release receipt (`docs/evidence/milestone-4/...`), redacting nothing
(fingerprints are public identifiers, passwords are never recorded):

```bat
rem Keystore certificate fingerprint (one-time, plus after any keystore rotation)
keytool -list -v -keystore "%FH_ANDROID_TOOL_ROOT%\android\keystore\frankenstein-harness-release.keystore" -alias frankenstein-harness
rem -> record "SHA256:" line; this is also the value assetlinks.json needs (APP-IDENTITY.md §3)

rem APK file digest (per release artifact)
certutil -hashfile android\app\build\outputs\apk\release\app-release.apk SHA256

rem Verify the actual signing certificate inside the APK (build-tools\36.0.0\apksigner.bat)
apksigner verify --print-certs android\app\build\outputs\apk\release\app-release.apk
```

The **certificate SHA-256** (from keytool/apksigner) is the stable identity across builds; the
**APK SHA-256** identifies the exact artifact (M4-15 requires "Record APK hash").

## 6. Install command

```bat
adb install -r <path>\app-release.apk
```

`-r` reinstalls over an existing build keeping data **only if the signature matches** —
another reason the keystore is durable. First install on a device that had an upstream T3
build of the same package is impossible by construction (our package is
`com.frankensteinharness.mobile`, never installed by upstream — see APP-IDENTITY.md §1).
If a device ever holds a same-package, different-signature build: uninstall first
(`adb uninstall com.frankensteinharness.mobile`) and record the data-loss event in the receipt.

For the dev-client variant (`com.frankensteinharness.mobile.dev`) the Gradle debug signing is fine —
it is a development artifact; the release signing policy applies to the distributable APK.

## 7. Release APK runs independently of a dev server

- **Release mode embeds the JS bundle**: `assembleRelease`/`--variant release` bundles Hermes
  bytecode into the APK. No Metro, no LAN host, no port forwarding is needed at runtime. This
  is the runbook N requirement: "install with `adb install -r <apk>`, disconnect from the
  development server".
- **expo-updates policy:** upstream points `updates.url` at upstream's EAS project
  (`https://u.expo.dev/d763fcb8-...`). Frankenstein Harness builds set
  `T3CODE_MOBILE_UPDATES_ENABLED=0` (upstream's documented switch) and remove the URL in the
  project overlay (APP-IDENTITY.md §5 field 10), so the APK never fetches foreign OTA
  bundles. `runtimeVersion` policy stays `fingerprint` for production — when the project later
  adopts its own updates project, only fingerprint-matching bundles can load, and an embedded
  bundle always boots first (`fallbackToCacheTimeout: 0`).
- **Debug vs release behavior guard:** never distribute a debug-signed `app-debug.apk` — it
  requires Metro unless the dev-client launcher is used; the distributable is
  `app-release.apk` from §4.

## 8. Emulator vs device signing notes

- Emulator (`x86_64`) and physical devices (`arm64-v8a`) can install the same release APK if it
  is built for both ABIs. Upstream filters production to `armeabi-v7a,arm64-v8a`; for internal
  distribution either build a universal APK (default when `reactNativeArchitectures` is unset)
  or record which ABI each artifact targets. Keep x86_64 in mind for the emulator cold-launch
  baseline ([COLD-LAUNCH.md](COLD-LAUNCH.md)) — a universal APK is the simplest for that check.
