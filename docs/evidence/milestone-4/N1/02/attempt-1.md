# N1/02 recovery checkpoint after host restart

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

## Next check

Restore these three helper files and the receipt into an independent checkout and compare their SHA-256 values. Inspect the nested pinned source and apply the overlay from the recovered helper; then run Expo prebuild and the release signing/build command from the N0/N1 instructions. Record the exact command, source SHA, APK hash and signature result. Physical-device cellular and FCM checks remain separate and open until their prerequisites are available. Resume emulator launch only after `-accel-check` succeeds.
