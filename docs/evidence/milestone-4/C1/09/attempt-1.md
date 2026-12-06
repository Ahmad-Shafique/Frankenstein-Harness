# C1/09 — isolated WebView2 startup and keyboard check

**Result: PARTIAL.** The child-only TEMP/TMP condition created the WebView2 profile beneath the isolated path, and one unique Custom Harness window was returned. The keyboard review did not complete: Computer Use returned “foreground window did not report a process id” on the Tab request and returned no post-action focus observation. The process remained until the 60-second timeout and was stopped after exact-path verification. No natural application exit code was observed. No second launch was attempted.

## Assignment and scope

- Build: Custom Harness, M4-plan-r7, section C; acceptance row M4-05; claim C1/09, default executor slot 1 of 2.
- Contract: M4/1 ab5716fd.
- Claim base: c56524a99ada4e258a99ca8ab641946cbbaac540; the clean claim/reconciliation checkout began at 91838fae79232ef7ef76cbe6a7f2b36904c69908.
- Checkout: F:\Harnesses\m4-C1-09, branch m4/C1-09.
- Reserved writes: docs/evidence/milestone-4/C1/09/ only. This receipt is the only committed change from the attempt.
- Attempt date: 6 December 2026 (Asia/Dhaka).

## Package and launch

- Package run: ad310ff398844f62a1b7ed9cc1bcc2db.
- Packaged source SHA: bf0974d680020bcee4c5154f1257afa42f810d7a.
- ZIP SHA-256: ADD571F83613A26F465578D443A2D4672F60A465762FA4E91730448297298738.
- Executable: F:\Harnesses\custom-harness\artifacts\evidence\M5\ad310ff398844f62a1b7ed9cc1bcc2db\unpacked\desktop\Desktop.exe.
- Executable SHA-256 before launch: F1387100F3FEA8DA6ED0937AE2B28E2D62620E499474F37C58392BB739F32338.
- Invocation: ProcessStartInfo used Arguments = --m4-desktop-demo, the explicit package-directory working directory, UseShellExecute = false, and redirected stdout/stderr. TEMP and TMP were set only in that child process to F:\Harnesses\m4-C1-09\process-temp.
- The same PowerShell session retained the Process handle and drained both redirected streams asynchronously while waiting up to 60 seconds.
- PID: 38092; start UTC: 2026-12-06T12:23:22.7716598Z.
- Parent TEMP and TMP were unchanged (true for both).
- The expected folder F:\Harnesses\m4-C1-09\process-temp\CustomHarness.M4Desktop.WebView2.C1-01\EBWebView was created. This confirms that the child used the isolated temp root for its WebView2 user-data path.

## Window and keyboard observation

At the first post-launch target check, about 10 seconds after launch, list_windows() returned exactly one matching window:

- App: process:F:\Harnesses\custom-harness\artifacts\evidence\M5\ad310ff398844f62a1b7ed9cc1bcc2db\unpacked\desktop\Desktop.exe
- Window title: Custom Harness · T3 desktop workspace (C1)
- Returned window id: 2559240.

get_window_state() returned the demo document https://m4host.local/index.html?demo=1. Its initial focused element was the root document. The accessibility tree exposed the fixture rail, including Region totals — Ready for review, Docs refresh — Approval needed, the composer, and the K0 fixture controls. The main pane initially showed “What should we work on?” / “Start a task — it will appear here when it needs you.”

After selecting and activating this returned window, one Tab key request returned “foreground window did not report a process id”; no post-action state was produced. Treat delivery and focus outcome as unknown. A subsequent read-only window listing after timeout cleanup returned no matching window. No further input was attempted. No portable screenshot was saved because this claim reserves writes to the receipt directory.

## Process result and cleanup

- WaitForExit(60000) did not observe a natural exit (NaturalExitObserved = false; NaturalExitCode = null).
- Before cleanup, the live process path was verified as the exact qualified Desktop.exe. Only PID 38092 and its process tree were stopped at the 60-second timeout.
- The retained handle then reported PostCleanupExitCode = -1; this is not a natural application exit code. PID 38092 was absent afterward.
- Stdout: 0 bytes, SHA-256 E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855.
- Stderr: 0 bytes, SHA-256 E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855.
- launch.json SHA-256 before removal: 4DB4A35DFFBA0D291ECAB54211343AC9133150A35D475F41044390EFAD52DE2E.
- The attempt-local JSON and empty stdout/stderr files were removed after their fields and hashes were recorded. The unique process-temp tree was also removed after the app stopped; its resolved path was verified as exactly F:\Harnesses\m4-C1-09\process-temp. Process-tree enumeration through CIM was unavailable (access denied); Process.Kill(true) completed, the root PID was absent afterward, and no running process image path was beneath the unique temp directory. The executable hash remained unchanged, and no process at that executable path remained.

## Remaining evidence

M4-05 remains Partial. This attempt proves that isolated child TEMP/TMP creates the expected WebView2 user-data tree and yields a unique target window, but it does not provide a verified keyboard focus transition or completed fixture review. The failed Tab request has unknown delivery; a follow-up needs orchestration that holds the same retained process alive while the returned window is exercised, then records a successful refreshed focus state before closing the app. Actual Windows high-contrast/scaling, packaged 420×320 resize, phone picker comparison and full M4-05 acceptance remain open.