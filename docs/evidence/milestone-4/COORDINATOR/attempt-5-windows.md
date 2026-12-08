# Coordinator attempt 5 — handback reconciliation and current-main qualification

**Result: automated qualification PASS; M4 acceptance remains incomplete.** This checkpoint reconciles the E1/01 and C1/06 handbacks, replays the integrated offline E1 fixture, and runs the package and M4 gates on one clean current-main revision. It does not claim live-provider, packaged keyboard, physical-phone or full milestone acceptance.

## Identity and reconciliation

- Date: 6 December 2026 (Asia/Dhaka).
- Integration target: local `main`, tested SHA `bf0974d680020bcee4c5154f1257afa42f810d7a`, `dirty=false`.
- E1/01 source `7c8d91a021741694b07815b64b2fef57b9812ba5` and receipt `fc85137d8cff0374613fc27df3a9c9d24ee0a298` are integrated through `195eaa4`. Its worker checkout is clean and its executor slot is released.
- C1/06 receipt `d37e9184de3f3edbb9a1826437624745e6e2451e` is integrated through `61d444d`. Its worker checkout is clean and its executor slot is released. The receipt reports two starts of the prior package with no targetable window; it captured no process exit code, keyboard action, screenshot or accessibility evidence.
- All registered worktrees were inspected. They are clean except the detached C1/02 recovery checkout, which retains untracked captures and remains preserved.
- On the current main source, the packaged-source diff from `7b20c9723e0146d724e0bba0ce252ecb95ea8f1d` is empty for `src/`, `eng/` and `integrations/t3/desktop-ui/`. The Android overlay source diff from APK-tested source `1e7774e` is also empty. The APK itself was not rebuilt from this exact main SHA.

## Replayed integrated E1 fixture

Command from the repository root: `& '.\tests\m4\cross-device\run.ps1'`.

- Node driver fixture: **10/10 passed**.
- .NET fixture build: **0 warnings, 0 errors**.
- Production M4 host fixture: **10/10 passed**.
- D1/Codex vectors: **9/9 passed**.
- D3/DeepSeek ACP vectors: **12/12 passed**.

The driver transports are scripted Codex JSON-RPC and ACP transports. This proves the offline coordination fixture only. No provider was contacted and no message was sent. The current executor presence check found no `DEEPSEEK_API_KEY`, `DSH_HOME` or `dsh` command, so M4-11 remains **Open**.

## Current-main package verification

Command: `eng/verify.ps1 -Scope Package -ExpectedCommit bf0974d680020bcee4c5154f1257afa42f810d7a` with .NET SDK `9.0.300` from `F:\Tools\dotnet`.

- Status: **passed**, 6/6 commands, `dirty=false`, expected/source SHA exact.
- ZIP: `CustomHarness-0.1.0-preview.1-windows.zip` (local artifact path: `../../../../artifacts/evidence/M5/ad310ff398844f62a1b7ed9cc1bcc2db/CustomHarness-0.1.0-preview.1-windows.zip`), SHA-256 `ADD571F83613A26F465578D443A2D4672F60A465762FA4E91730448297298738`.
- Manifest: `manifest.json` (local artifact path: `../../../../artifacts/evidence/M5/ad310ff398844f62a1b7ed9cc1bcc2db/manifest.json`), SHA-256 `402B842FE9792BF75C9F9ACAD42571F6B8F2D5F0486B7BE7BD74F2F228AC19C3`.
- The package smoke passed unpacked Desktop/Coordinator, isolated sign-in startup and persisted-run recovery, and default packaged CSV launch.

## Current-main M4 verification

Command: `eng/verify.ps1 -Scope Milestone -Milestone M4 -ExpectedCommit bf0974d680020bcee4c5154f1257afa42f810d7a`, same SDK and source SHA.

- Status: **passed**, all 34 commands completed with exit code 0, `dirty=false`.
- Build: 0 warnings, 0 errors.
- The gate included provider, fixture, pipe, project, recovery, steering and concurrency checks. Its synchronization-barrier concurrency cases measured exact peaks from 1 through 20.
- Manifest: `manifest.json` (local artifact path: `../../../../artifacts/evidence/M4/ca476c7249204527bddd592b374be008/manifest.json`), SHA-256 `A23D8222FE0345D76764ED37EA59DE4A5A3E9EEA25C90C0361403C36AB81D121`.

## Failed preflight attempts retained

The first package attempt resolved `dotnet` to `F:\dotnet\dotnet.exe`, which has no SDK. After selecting the installed SDK, the sandbox denied local named-pipe connections in the package and M4 fixture clients. Those attempts are preserved as failed manifests: `M5/2f300...` (local artifact path: `../../../../artifacts/evidence/M5/2f300eff14ff4e08af9036a89dabb33f/manifest.json`), `M5/ba683...` (local artifact path: `../../../../artifacts/evidence/M5/ba683e3274e047ad92d50ac0340502ea/manifest.json`), and `M4/f0ff...` (local artifact path: `../../../../artifacts/evidence/M4/f0ff596a6aea4caa8072e75635bfd065/manifest.json`). The same package and M4 commands were rerun with the installed SDK and the required local named-pipe access; the exact-source reruns passed above.

## Remaining M4 evidence

M4 remains **1/20 accepted** (M4-08). M4-05 remains Partial; C1/06's keyboard journey did not start because no window appeared. C1/07 is a receipt-only diagnostic on the current package and may continue to keyboard-only review only if a unique target window appears. M4-11 remains Open until both live harnesses run concurrently through reconnect, review/decision isolation, recipient/account isolation and once-only acknowledgement. The user reports provider sign-ins/pairing and a physical phone are not available yet. The current executor also has no DSH setup, keystore password or FCM service account; no live send, exact-source APK rebuild or phone test was attempted.
