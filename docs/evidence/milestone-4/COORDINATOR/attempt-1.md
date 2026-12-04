# M4 coordinator checkpoint, attempt 1

- **Date:** 4 December 2026.
- **Mode/owner:** Direct integration mode; Codex coordinator on this host.
- **Target:** local `main`.
- **Tested revision:** `65bcee51efc7bc128592142e4cfaa38d61a3db87` (`65bcee5`).
- **Initial worktree:** clean; no source edits were made during the verification pass.

## Results

| Check | Command/result |
|---|---|
| Full solution | `dotnet build Harness.sln -v q -m:1 -p:RestoreLockedMode=true -p:UseSharedCompilation=false` — PASS, 0 warnings, 0 errors; SDK 9.0.300 from `F:\Tools\dotnet`. |
| Threads | `dotnet run --project tests/ContractTests --no-build -- --m4-threads` — 51/51 PASS. |
| Reading | `dotnet run --project tests/ContractTests --no-build -- --m4-reading` — 34/34 PASS. |
| Contracts | `dotnet run --project tests/ContractTests --no-build -- --m4-contracts` — 502/502 PASS. |
| Environments | `dotnet run --project tests/ContractTests --no-build -- --m4-environments` — 74/74 PASS. |
| Sessions | `eng/verify.ps1 -Scope Focused -Check Sessions` — 16/16 PASS, 0 warnings/errors. Manifest: `artifacts/evidence/M0/0d81ecc88ef141caaab2afe9acc47cc8/manifest.json`. |
| Android UI | From `integrations/t3/android/ui`, `F:\Tools\node\node.exe --test tests` — 47/47 PASS. |

## Limits and next checks

- `adb devices -l` could not start the ADB server (`could not read ok from ADB Server`). This leaves attached-device presence unknown; it is not proof that no device is attached.
- No APK, cold launch, live FCM, or all-five-harness desktop-to-phone pilot was verified in this checkpoint. The M4 acceptance register remains 0/20.
- Reconciled claims and new assignments are recorded in `docs/checkpoints/M4-ASSIGNMENTS.md`. D1/D2 working trees were left intact.
- **Next:** D3/01 offline-first adapter and N1/02 signed APK attempt, then integrate only tested handbacks and continue the next ready cards.
