# C1/07 — packaged keyboard launch diagnosis

**Result: BLOCKED.** The single controlled launch did not produce a targetable Custom Harness window. No UI input or keyboard action was sent. The process was alive at the 10-second checkpoint, then absent by the follow-up process check; its exact exit code could not be recovered. This does not establish whether it exited normally or crashed.

## Assignment and scope

- Build: Custom Harness, M4-plan-r7, section C; acceptance row M4-05; claim C1/07, default executor slot 1 of 2.
- Claim base and tested package source: `bf0974d680020bcee4c5154f1257afa42f810d7a`; M4/1 contract `ab5716fd`.
- Checkout: `F:\Harnesses\m4-C1-07`, branch `m4/C1-07`; clean at claim base before the attempt.
- Reserved write area: `docs/evidence/milestone-4/C1/07/` only. No product source, shared acceptance register, assignment ledger, OS setting, credential, or shared WebView profile was edited.
- Attempt date: 6 December 2026 (Asia/Dhaka).

## Package identity

- Package run: `ad310ff398844f62a1b7ed9cc1bcc2db`.
- ZIP SHA-256: `ADD571F83613A26F465578D443A2D4672F60A465762FA4E91730448297298738`.
- Executable: `F:\Harnesses\custom-harness\artifacts\evidence\M5\ad310ff398844f62a1b7ed9cc1bcc2db\unpacked\desktop\Desktop.exe`.
- Desktop.exe SHA-256: `F1387100F3FEA8DA6ED0937AE2B28E2D62620E499474F37C58392BB739F32338` (matches the coordinator's claim record).

## One controlled launch

Before launch, the claim worktree was clean at the base SHA, the executable existed with the hash above, and `Get-Process -Name Desktop` found no existing process at that exact package path. `Get-CimInstance Win32_Process` was unavailable (`Access to a CIM resource was not available to the client`); the `Get-Process` fallback was used.

- Invocation: `Desktop.exe --m4-desktop-demo`.
- Working directory: `F:\Harnesses\custom-harness\artifacts\evidence\M5\ad310ff398844f62a1b7ed9cc1bcc2db\unpacked\desktop`.
- Launched with `Start-Process -PassThru`, redirecting stdout and stderr to attempt-local files; no `TEMP`/`TMP` override was set.
- PID `36296`; start time `2026-12-06T11:43:36.1280566Z`.
- `WaitForExit(10000)` returned false; at that 10-second checkpoint the process was still present and no exit code was available.
- Computer Use `list_apps()` returned zero windows matching `Desktop.exe` or Custom Harness. `list_windows()` returned no candidate window either. No target window was selected, and **no UI input, keyboard action, or screenshot was attempted**.
- Follow-up `Get-Process -Id 36296` and exact-path process enumeration found no process. The process therefore disappeared after the 10-second checkpoint and before cleanup. Its exit code was unavailable because the `Start-Process` handle was not retained across the later shell check.
- Both redirected output files were 0 bytes. SHA-256 for each empty file: `E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855`.
- A read-only Application event-log query for IDs 1000, 1001 and 1026 after launch was denied with `Attempted to perform an unauthorized operation.` No crash event could be captured through that source.

## Cleanup and limits

The candidate `Desktop.exe` process was absent at cleanup, so no process was killed; no other process was stopped. A first cleanup query used PowerShell's reserved `$PID` variable and failed before accessing or changing any process. The corrected query used a distinct variable and confirmed PID 36296 was absent. No second launch was attempted.

The temporary `launch.json` and zero-byte stdout/stderr files were created inside this reserved directory, their contents/lengths and hashes were recorded above, then removed so the handback contains only this receipt. The LocalAppData `CrashDumps` directory was absent. No matching `Desktop.exe` dump/report was found in the checked Windows Error Reporting archive or queue after launch. The Application event-log query was denied, and the exit code remains unknown. The next diagnosis needs a changed launch condition or an authorized way to retain/read the process exit and crash record. Do not infer a normal exit or a crash from process disappearance alone.

M4-05 remains **Partial**. Packaged keyboard navigation, visible focus/action proof, actual Windows high contrast/scaling, packaged narrow resize, phone comparison, and full M4-05 acceptance remain unverified.
