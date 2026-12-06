# C1/08 — retained packaged process exit diagnosis

**Result: BLOCKED.** The one controlled package launch did not exit within 60 seconds and did not expose a targetable Custom Harness window. The spawned executable path was verified before stopping only that process. No UI input was sent. The retained process handle reported `ExitCode = -1` after the timeout stop; this is not a natural application exit code and does not establish a crash cause.

## Assignment and scope

- Build: Custom Harness, M4-plan-r7, section C; acceptance row M4-05; claim C1/08, default executor slot 1 of 2.
- Plan/contract: M4-plan-r7 / M4/1 `ab5716fd`.
- Claim base: `a53dd83b01373a3a551c4788449d92e5dc95ebc8`.
- Checkout: `F:\Harnesses\m4-C1-08`, branch `m4/C1-08`.
- Reserved write area: `docs/evidence/milestone-4/C1/08/` only. The sole committed change from this attempt is this receipt.
- Attempt date: 6 December 2026 (Asia/Dhaka).

## Package identity

- Package run: `ad310ff398844f62a1b7ed9cc1bcc2db`.
- Packaged source SHA: `bf0974d680020bcee4c5154f1257afa42f810d7a`.
- ZIP SHA-256: `ADD571F83613A26F465578D443A2D4672F60A465762FA4E91730448297298738` (coordinator-qualified candidate).
- Executable: `F:\Harnesses\custom-harness\artifacts\evidence\M5\ad310ff398844f62a1b7ed9cc1bcc2db\unpacked\desktop\Desktop.exe`.
- Desktop.exe SHA-256 observed before launch and rechecked after: `F1387100F3FEA8DA6ED0937AE2B28E2D62620E499474F37C58392BB739F32338`.

## One retained-process launch

Preflight found no process at the exact executable path. The executable existed (147,456 bytes) and matched the qualified SHA-256 above.

- Invocation: `Start-Process -FilePath <Desktop.exe> -ArgumentList '--m4-desktop-demo' -WorkingDirectory <package directory> -PassThru`, with stdout and stderr redirected to attempt-local files.
- Working directory: `F:\Harnesses\custom-harness\artifacts\evidence\M5\ad310ff398844f62a1b7ed9cc1bcc2db\unpacked\desktop`.
- The same PowerShell session retained the returned `Process` object through `WaitForExit(60000)` and the exit check.
- PID: `30468`; process start UTC: `2026-12-06T12:05:36.0968122Z`.
- `WaitForExit(60000)` returned false. The process path was re-read and matched the exact qualified `Desktop.exe` before calling `Kill()` on PID 30468 only.
- After the stop, the retained object reported `ExitCode = -1`; the post-stop process check found PID 30468 absent. It was stopped at the timeout, not observed to exit naturally.
- Stdout: 0 bytes, SHA-256 `E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855`.
- Stderr: 0 bytes, SHA-256 `E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855`.

## Targetability and cleanup

Computer Use `list_apps()` showed no Custom Harness app. `list_windows()` returned no window matching `Desktop.exe` or Custom Harness. Because there was no unique target window, no UI input, keyboard review, screenshot, or app relaunch was attempted.

The process is absent and the executable still matches its recorded hash. The attempt-local `launch.json` and zero-byte stdout/stderr files were removed after recording their returned fields, byte counts, and hashes here. No other process was stopped, no OS setting or shared WebView state was changed, and no credentials were read or written. The branch is intended to be clean after this receipt-only commit.

## Remaining evidence

M4-05 remains **Partial**. Packaged keyboard navigation, visible focus/action proof, actual Windows high contrast/scaling, packaged narrow resize, phone comparison, and full M4-05 acceptance remain unverified. This attempt establishes only that this process remained alive through 60 seconds without exposing a targetable window, then was stopped after exact-path verification. It does not establish the application's natural exit status or crash cause. A next diagnosis requires a changed launch condition or an authorized diagnostic route; do not repeat this launch unchanged.
