# M4 coordinator checkpoint, attempt 2

- **Date:** 4 December 2026 (second resumption).
- **Mode/owner:** ZCode direct mode; this thread is the integration owner on local `main`. Per the user's directive this coordinator **dispatched no executor threads** and did not capture other workers' active claims: C1/02 and N1/02 (the Codex/Luna executor claims) were left exactly as found, and D2/01 — a ZCode-side claim — was resumed by this coordinator from its recovery checkpoint.
- **Target:** local `main`.
- **Reconciliation start:** `16fc29b`, clean tree. **Integrated tip at publication:** see the table below.
- **Plan revision:** M4-plan-r7. **Contract:** `M4/1` (`ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`).

## Reconciliation results

| Claim | Found | Action this attempt |
|---|---|---|
| D1/01 | clean at `a96eaff`, stage 3–4 sources committed, no receipt | Verified offline vectors (8/8 reproduced), added the missing `interrupt` vector (runbook D1 journey), wrote [attempt-1 receipt](../D1/01/attempt-1.md), **integrated** |
| D2/01 | at `3e462a5` + two preserved untracked driver sources | Wrote the offline journey runner the recovery receipt called for (6 vectors), committed preserved sources byte-identical, wrote [attempt-2 receipt](../D2/01/attempt-2.md), **integrated** |
| C1/02 | untracked test scaffold only (`viewport-smoke.test.mjs`), no commits, no receipt | Untouched (owner's active claim); no reserved-path drift on main |
| N1/02 | three untracked overlay/signing files, no commits, no receipt | Untouched (owner's active claim); no reserved-path drift on main |
| D5/01 | parked, clean | Untouched; prerequisites unchanged |
| D3/01, D4/01 | integrated previously | Untouched |

## Results

| Check | Command/result |
|---|---|
| D1 offline vectors (pre-edit baseline) | `F:\Tools\node\node.exe integrations/t3/drivers/codex/run-vector-tests.mjs` in `F:\Harnesses\m4-D1-01` — 8/8 PASS at `a96eaff` |
| D1 offline vectors (with interrupt vector) | same — **9/9 PASS** at `2e0832b`, re-run on merged main `766643c` — 9/9 PASS |
| D1 merge scope | `git diff 16fc29b..766643c --stat` — exactly 6 files under `integrations/t3/drivers/codex/` + receipt; no `src/`, `tests/`, or `eng/` changes, so dotnet checks are unaffected |
| D2 offline vectors | `F:\Tools\node\node.exe integrations/t3/drivers/claude/run-vector-tests.mjs` in `F:\Harnesses\m4-D2-01` — **6/6 PASS** at `03d4778` and on merged main `b574fe8` |
| D2 mutation | settled-replay receipt flipped to `deduplicated: false, effectApplied: true` → idempotency vector FAILS (`false == true`); restored, baseline re-verified 6/6. (A first mutation attempt that disabled only `commandId` matching survived — `originalCommandId` matching still deduped; recorded to show the check's real coverage) |
| D2 preservation integrity | `git ls-tree 03d4778 -- …/src/driver.ts …/src/transport.ts` → blobs `1e0d52e7…` / `c5ddb937…`, exactly the IDs recorded in the recovery receipt | |
| D2 merge scope | merge brought exactly 7 files under `integrations/t3/drivers/claude/` + receipt; no dotnet surfaces touched |
| Provenance (D1) | driver/stub method names verified against vendor pin `9b669552` `packages/effect-codex-app-server/src/_generated/meta.gen.ts` (`thread/start`, `thread/resume`, `turn/start`, `turn/interrupt`, `model/list`, `item/*/requestApproval` all present upstream) |
| Acceptance register | M4-06 and M4-07 rows updated with the new offline evidence and precise live unblocks; both remain **Open** (offline readiness does not sign a live row) |

Integration SHAs: `766643c` (merge `m4/D1-01`), `b574fe8` (merge `m4/D2-01`), plus docs checkpoints `fede3dd` and `86c2be0`. Main is clean after each.

## Environment recheck (4 December, this attempt)

- **ADB:** server now starts (`adb devices -l` → daemon started, list empty; nothing attached).
- **Emulator acceleration:** `emulator -accel-check` → WHPX (10.0.26300) **installed and usable** (the first checkpoint recorded it as missing; the operator staged the Windows features).
- **AVD cold boot: PASSED.** `ch-api36` (Pixel 7, API 36 Google APIs x86_64, tools need `ANDROID_AVD_HOME=F:\Tools\android-sdk\.android\avd`) completed a wiped-userdata cold boot under WHPX this attempt: `adb devices -l` → `emulator-5554 device product:sdk_gphone64_x86_64`, `sys.boot_completed=1`, Android **release 16 / SDK 36**, fingerprint `google/sdk_gphone64_x86_64/emu64xa:16/BE2A.250530.026.F3/13894323:userdebug/dev-keys`; visual evidence at [captures/cold-boot-emulator-5554.png](captures/cold-boot-emulator-5554.png). **Process topology lesson for the next Android worker:** the launcher spawns `qemu-system-x86_64-headless` as a separate process — killing only `emulator.exe` orphans the running VM, and the orphaned AVD's stale `multiinstance.lock` / `hardware-qemu.ini.lock` make the next launch FATAL with "Running multiple emulators with the same AVD" (fix: kill `qemu-system-x86_64-headless` + `netsimd.exe` + `crashpad_handler.exe`, delete `ch-api36.avd\*.lock`, relaunch). Relaunch command: `set ANDROID_AVD_HOME=F:\Tools\android-sdk\.android\avd && F:\Tools\android-sdk\emulator\emulator.exe @ch-api36 -no-window -no-audio -no-boot-anim -no-snapshot -no-metrics`. The booted emulator (`emulator-5554`) is left running as the shared device for N1/02's install drill; cold boot here does not satisfy M4-15's clean **physical** device requirement.
- **Claude Code CLI:** `@anthropic-ai/claude-code@2.1.336` installed under `F:\Tools\node`; `claude --version` works; `claude auth status` → `loggedIn: false, authMethod: "none"`.
- **Codex CLI:** not found anywhere targeted (PATH, Program Files, WindowsApps, `AppData\Local\Programs`, `~/.local/bin`, WinGet links, npm globals; recursive `F:\Tools` sweep returned nothing) despite `C:\Users\Daemon\.codex\auth.json` + session state being present.

## Limits and next checks

- **Live harness routes remain blocked on credentials:** Codex (no binary), Claude (signed out; one-time interactive sign-in unblocks), DeepSeek (product not installed + its own authenticated ACP profile), Kimi (signed-in qualifying account + pairing), ZCode (authenticated account + pairing + programmatic-access decision). M4-06..M4-10 cannot sign until these change; retry conditions are in the [ledger](../../../checkpoints/M4-ASSIGNMENTS.md#next-review).
- **Physical phone / FCM / relay:** still absent; M4-11/M4-13/M4-15/M4-19 live rows stay open. The emulator cold boot qualifies the local device path but cannot substitute for the clean physical device M4-15 requires.
- **C1/02 (narrow composer) and N1/02 (signed APK)** are the two items due at the next review; they remain with their owners and were not touched here, per the user's directive.
- **E1** remains unclaimed: it requires two live integrated routes; none has qualified yet.
- All acceptance rows M4-01..M4-20: unchanged signed count (**0/20 accepted**); M4-06 and M4-07 gained offline-route evidence this attempt.
