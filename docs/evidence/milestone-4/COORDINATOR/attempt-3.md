# M4 coordinator checkpoint, attempt 3

- **Date:** 5 December 2026.
- **Owner/mode:** this Codex thread, direct coordinator on local `main`; default two executor threads, no weekly-quota pacing.
- **Baseline:** `9bedf04abe86951f634c5d63ad384aca5c0cff67` before this documentation checkpoint. Plan M4-plan-r7; contract M4/1 (`ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`).
- **Mainline claims:** D1/01 offline journey is integrated at `766643c` (9/9); D2/01 is integrated at `b574fe8` (6/6 with replay-effect mutant killed). Their live rows remain open. The existing Windows package receipt remains at `bff836c`; no M4 acceptance row is newly signed here.

## Existing C1/02 and N1/02 claims

| Claim | Recovery and independent check | Current disposition |
|---|---|---|
| C1/02 | Recovery commit `376970b5a946683d86f09da7dcba6b313b7912dd` on `m4/C1-02` preserves the viewport harness, current composer fix and receipt. Independent worktree `F:\Harnesses\recovery-C1-02` restored cleanly; Node syntax check passed and the LF-normalized harness hash matched the pre-checkpoint hash. Headless Edge run against that commit exited 1: route and offline status were complete, draft stayed intact, and send measured 44×44; composer bottom was 414 px at 420×320 and 790 px at a reported 762 px large-text viewport. Retry actually reconnected and hid the banner, but the harness expected it to remain visible. At this receipt, the active owner has later uncommitted CSS/route/test corrections and is rerunning; see the [assignment ledger](../../../checkpoints/M4-ASSIGNMENTS.md#third-resumption--5-december-2026-codex-coordinator). | Active; do not merge or accept M4-05 until the final viewport run passes and the packaged themes, keyboard, scaling and high-contrast checks are recorded. |
| N1/02 | Recovery commit `d64bbc37a064a3eb0165655c80ec92dc2fba0576` on `m4/N1-02` preserves the identity/signing patch, plugin, overlay script and receipt. Independent worktree `F:\Harnesses\recovery-N1-02` restored cleanly; Node syntax and PowerShell parsing passed, and LF-normalized hashes matched. The nested T3 checkout is pinned at `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb` with the project overlay and installed workspace dependencies. No generated Android project, signed APK or signature proof existed at this checkpoint. | Active; continue production prebuild, release signing/build, APK hash and certificate verification. Physical-phone cellular and FCM checks remain separately blocked. |

## Android host confirmation

The sandboxed emulator/ADB status check could not access WHPX or start the ADB server; it is not used as device evidence. The authorized outside-sandbox recheck on 5 December, with `ANDROID_AVD_HOME=F:\Tools\android-sdk\.android\avd`, returned:

- `emulator.exe -accel-check`: exit 0, `WHPX(10.0.26300) is installed and usable`.
- `adb devices -l`: exit 0, `emulator-5554 device product:sdk_gphone64_x86_64`.

This confirms the operator's restart and corroborates the wiped-userdata cold-boot capture and `sys.boot_completed=1` record in [coordinator attempt 2](attempt-2.md). It does not replace the clean physical Android phone required by M4-15 or establish live account/relay/FCM behavior.

## Acceptance and external prerequisites

- M4 acceptance remains **0/20 accepted**. M4-05 and M4-15 are partial; C1/02 and N1/02 remain active as detailed above.
- The user reports no physical phone or provider sign-in/pairing is available yet. Codex CLI is absent, Claude CLI is signed out, DeepSeek runtime/profile is unavailable, and Kimi/ZCode require account/pairing decisions. The identity realm, relay deployment and FCM service credentials are also outstanding. These block live route qualification and cross-device release rows but do not block the local desktop retest or APK build.
- The active queue, evidence and retry conditions are maintained in [M4 assignments](../../../checkpoints/M4-ASSIGNMENTS.md#third-resumption--5-december-2026-codex-coordinator).
