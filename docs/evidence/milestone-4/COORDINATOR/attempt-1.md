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
| Worktree isolation | On clean combined candidate `bff836c84bdbcdf825c991104d8882341d8604a9`, `eng/verify.ps1 -Scope Focused -Check GitChanges` — 14/14 PASS, 0 warnings/errors. Manifest: `artifacts/evidence/M0/611ebd5532d84f5d80fa39ec721f52e2/manifest.json`. |
| Windows package | `eng/verify.ps1 -Scope Package -ExpectedCommit bff836c84bdbcdf825c991104d8882341d8604a9` — PASS: package build, unpacked Desktop/Coordinator smoke, isolated sign-in recovery, and default packaged CSV run. ZIP: `artifacts/evidence/M5/cbb07a46e5f541e48aeac92b18490bf1/CustomHarness-0.1.0-preview.1-windows.zip`; SHA-256 `27C926B1E7D923DF9DFD6B5F1D66EC6C35A765F004FE40497A50A596FBF29206`; manifest: `artifacts/evidence/M5/cbb07a46e5f541e48aeac92b18490bf1/manifest.json`. |

## Limits and next checks

- `adb devices -l` could not start the ADB server (`could not read ok from ADB Server`). This leaves attached-device presence unknown; it is not proof that no device is attached.
- The emulator package (37.3.10), API 36 Google APIs x86_64 system image (revision 7), and Pixel 7 AVD `ch-api36` are now provisioned under `F:\Tools\android-sdk`. `emulator -list-avds` lists the AVD. `emulator -accel-check` exits 1 and requests Hyper-V/Windows Hypervisor Platform features; no cold boot was attempted. The user will stage those features and restart after worker checkpoints.
- No APK, cold launch, live FCM, or all-five-harness desktop-to-phone pilot was verified in this checkpoint. The M4 acceptance register remains 0/20.
- D3/01 was tested at `174d2b2` (8/8 vectors) and merged to main at `5ad5356`. Its receipt records live DeepSeek blockers: the product is not installed and needs its own authenticated ACP profile.
- D4/01 was tested at `5328be2` (5/5 route vectors), merged at `a3c8495`, and its vectors were rerun on current main `fefe3f0` (5/5). It keeps the Kimi Work desktop Remote Control route distinct from Kimi Code CLI; live same-task behavior is blocked on account, qualifying membership, pairing and transport evidence.
- Reconciled claims and assignments are recorded in `docs/checkpoints/M4-ASSIGNMENTS.md`. D1/D2 working trees were left intact. N1/02 continues the release APK attempt; C1/02 is assigned to repair the narrow composer issue.
- Visual review of C1's 420px capture found the recipient label truncated and offline composer status clipped under the send affordance. Retest on the packaged candidate at the specified narrow viewport, with keyboard and large text.
- The user reports no Android phone/emulator or provider sign-in/pairing available yet. H1/P1 also list deployment-owned identity, relay and FCM prerequisites for live remote/push checks.
- Current assignments, pending checks and retry conditions are in the [assignment ledger](../../../checkpoints/M4-ASSIGNMENTS.md#next-review).

## Early desktop review

Open the Windows desktop executable with `--m4-desktop-demo` to try the same fixture locally. Start with the review scenario.

The reviewer inspected the C1 fixture captures at revision `ade4f93`. In the [wide desktop view](../C1/01/captures/review-light-1440.png), select **Billing CSV export** under **Needs attention**, inspect the **verified.csv** result, then choose **Request changes** or **Mark reviewed & settle**. The [C1 receipt](../C1/01/attempt-1.md) records the settle/Undo interaction. The graphic shows where to act. The live desktop/phone usability observation remains open.

In the [narrow disconnected view](../C1/01/captures/review-narrow-420.png), the routing line ends at “Cod…” and the offline drafting message is cut off by the composer. For the next comparison, preserve this capture and match the viewport and disconnected state. The ledger identifies the owner and the additional keyboard and large-text checks.
