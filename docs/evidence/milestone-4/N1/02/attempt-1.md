# N1/02 recovery and final continuation

> **Current disposition (6 December 2026):** the recovery checkpoint below is historical and its “no APK/cold launch” statements are superseded by the final continuation. N1/02 produced a signed release APK and verified emulator install, two process-cold launches, foreground activity, and a clean startup-marker scan. The physical-phone cellular journey and provider/host integration remain blocked, so M4-15 remains Partial.

- **Plan/card:** M4-plan-r7, N1/02 (M4-15 signed Android package and device qualification).
- **Assignee before interruption:** Codex executor 2.
- **Base/source branch:** `m4/N1-02` at `65bcee51efc7bc128592142e4cfaa38d61a3db87`.
- **Recovery trigger:** host restart while the attempt was active. This receipt records only recoverable source and observed environment state; no APK or cold-launch pass is claimed.
- **Recoverable new files in the claim checkout:**
  - `integrations/t3/android/build/apply-custom-harness-overlay.ps1`, SHA-256 `384507C777F9E39D5EF8245B524EDDD3E86A661DDF4E4834C8690CB42AADFAFE`.
  - `integrations/t3/android/build/custom-harness-identity.patch`, SHA-256 `7E38723235B7566C7CC2AD1F407CF52148819BD83ABE5C4EF285399AC8D83461`.
  - `integrations/t3/android/build/withCustomHarnessSigning.cjs`, SHA-256 `B7E754A6734B560070AA6340EEC194C29457DC35D20E3AE24A67FA642DF43FFB`.
- **T3 source state:** nested checkout `build/t3-git` is at verified pin `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb`; its `apps/mobile/app.config.ts` and `apps/mobile/plugins/withCustomHarnessSigning.cjs` contain the applied local overlay, and `node_modules` exists. The separate `build/t3` copy is stale and must not be used as the pinned source. No generated `apps/mobile/android` project was present in either copy after restart.
- **Last reported dependency step:** `pnpm install` resolved 535 packages with all packages reused. No Expo prebuild, Gradle build, release APK, signing verification, install, or cold launch was completed in this attempt.
- **Emulator environment:** Android 36 Google APIs x86_64 system-image payload is installed and AVD `ch-api36` is registered under the project SDK's `.android\avd`. After the host restart, `emulator.exe -accel-check` still exits 6 and reports that Hyper-V and Windows Hypervisor Platform must both be enabled. This is not a cold-launch result.
- **External requirements:** user reports that no physical phone or provider accounts/pairing are available yet. Identity/relay and FCM deployment prerequisites remain open as recorded by H1/P1.

## Recovery checkpoint next check (superseded)

Restore these three helper files and the receipt into an independent checkout and compare their SHA-256 values. Inspect the nested pinned source and apply the overlay from the recovered helper; then run Expo prebuild and the release signing/build command from the N0/N1 instructions. Record the exact command, source SHA, APK hash and signature result. Physical-device cellular and FCM checks remain separate and open until their prerequisites are available. Resume emulator launch only after `-accel-check` succeeds.

## Final N1/02 continuation · 6 December 2026

### Claim and source

- **Plan/card:** M4-plan-r7, N1/02 (M4-15 signed Android package and device qualification).
- **Claim base:** `65bcee51efc7bc128592142e4cfaa38d61a3db87`; recovered at `d64bbc37a064a3eb0165655c80ec92dc2fba0576` on `m4/N1-02`.
- **Tested source handback:** `1e7774e9e476dc24335c6c026e2dfb46d7854d21` (overlay/signing/CMake helper changes). Pinned T3 source: `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb`; frozen lockfile unchanged.
- **Scope:** project-owned Android identity/signing plugin, no-EAS-project guard for pinned `expo-observe` 58.0.19, and a Gradle init helper for short Windows CMake paths. The build-from-source list includes `expo-observe`, `expo-app-metrics`, `expo-eas-client`, and `expo-updates-interface` because the pinned native projects reference each other. The app's updates integration was disabled for this release build (`T3CODE_MOBILE_UPDATES_ENABLED=0`).

### Build and artifact

- Pinned toolchain observed: Node `v26.13.1`, pnpm `12.14.0`, Gradle wrapper `9.4.1`, JDK `17.0.21.1+2`, Android build-tools `36.0.0`, compile SDK 37, target SDK 36, minimum SDK 24. The frozen install placed 2,114 packages in `build/p` without changing the lockfile.
- Expo prebuild regenerated the Android project and autolinking metadata from the short pnpm store. Serial Gradle task `:app:assembleRelease` completed **BUILD SUCCESSFUL** in 48m03s (2,030 actionable tasks: 1,305 executed, 725 up-to-date). Native release source projects for all four Expo modules above were configured and compiled/packaged.
- APK (kept in the ignored build scratch tree, not committed): `build/t3-git/apps/mobile/android/app/build/outputs/apk/release/app-release.apk`; 276,348,357 bytes; build timestamp `2026-12-06T07:25:14.6193381Z`; SHA-256 **`1467E2F00BDD4F73DA69EFEA57A840B87B974173567D06F161EFD36919F51019`**.
- `apksigner verify --verbose --print-certs` passed with APK Signature Scheme v2 and one RSA-4096 signer. Certificate DN: `CN=Custom Harness Internal, OU=Custom Harness, O=Custom Harness, C=US`; certificate SHA-256 **`0b48f60a2a87b35cc74cb8bc1ecf63827c7591fa47a71577847f00fc1065e9ca`**. `aapt dump badging` reports package `com.customharness.mobile`, version `0.1.0` (code 1), and launch activity `com.customharness.mobile.MainActivity`.
- Build recovery notes: the first retry exposed stale generated autolinking paths from the pre-short-store install; Expo prebuild was rerun after the frozen install. Source compilation then required the three transitive Expo projects listed above. The mobile-scoped install also omitted the workspace-root `vite-plus` development dependency used by `generate-device-stream.mts`; a local junction to the exact lockfile-pinned package in `build/p` restored the import. This junction is ignored `node_modules` state and was not committed; a fresh build should include the workspace root dependency during pnpm install or recreate that link.
- The short-CMake staging path used for this Windows build was `F:\Harnesses\m4-N1-02\build\cxx-short`. The checked-in helper now accepts `-Pm4CmakeStagingRoot`, then `M4_CMAKE_STAGING_ROOT`, and finally defaults under the Android project directory. It sets `CMAKE_OBJECT_PATH_MAX=250` and AGP's CMake `buildStagingDirectory`. A later offline Gradle `help` configuration check did not complete; it is not counted as a passing check. The release build itself completed with the equivalent short staging directory configured.

### Emulator install and launch

- After the user enabled the Windows hypervisor features and restarted, API 36 AVD `ch-api36` booted under WHPX and appeared as `emulator-5554`. `adb install -r` returned `Success` for the APK hash above.
- The APK was force-stopped before the first launch. Two separate `am start -W` calls returned `Status: ok` and `LaunchState: COLD`; each showed `com.customharness.mobile/.MainActivity` as the resumed foreground activity. Launch times were 2,402 ms and 2,330 ms, with fresh PIDs 6364 and 6441; force-stop confirmed the first PID absent before relaunch.
- The post-launch logcat scan found **0** matches for `FATAL EXCEPTION`, the Expo project-ID crash, missing app registration, JS bundle failure, or development-server connection failure. The app reached the expected “No environments connected” start screen. This verifies standalone package startup; it does not verify sign-in, an enrolled host, remote sync, or a phone-to-host task.
- Transcript: [`emulator-cold-launch.log`](emulator-cold-launch.log), SHA-256 `139DFD8F398E63C1F00006822AB69112642CB34BF96D03493591303D424E604B`. Screenshot: [`emulator-cold-launch.png`](emulator-cold-launch.png), SHA-256 `C9FDB2951D2D17FFDD0A296F9A97522B0E1B79EF363C423A30643577D35404C5` (100,117 bytes).
- `git diff --check` on the source handback, PowerShell parser validation of `apply-custom-harness-overlay.ps1`, and `node --check` of `withCustomHarnessSigning.cjs` passed before the source commit. `apksigner`, `aapt`, install, cold-launch, foreground, process-death/relaunch and logcat checks passed on the exact APK hash recorded here.

### Remaining acceptance

The user's physical Android phone and provider/pairing access are unavailable. The local screen is unconnected, and this attempt does not exercise the five live Android harness routes, physical cellular continuity, deployed identity/relay, FCM delivery, TalkBack, keyboard/large-text states, or M4-05's phone-picker design comparison. Keep M4-15 **Partial**; the signed APK and emulator startup are necessary package evidence, not completion of the physical-device criterion. M4-19 and the wider host/push criteria remain Partial/Open on the existing FCM and relay prerequisites.
