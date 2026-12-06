# C1/06 — packaged keyboard-only review attempt

**Result: BLOCKED.** Two controlled launches of the packaged desktop process did not expose a targetable window. The keyboard journey was not started; no review action or accessibility claim is made.

## Assignment and scope

- Build: Custom Harness, M4-plan-r7, section C; acceptance row M4-05; claim C1/06.
- Claim base: `82d170c3fae3b266091c9af2543b086d042f1e41` in clean checkout `F:\Harnesses\m4-C1-06`, branch `m4/C1-06`.
- Reserved write area: this receipt path only. No product source, shared acceptance register, or shared assignment ledger was edited.
- Executor readback: local Codex host, `gpt-6-luna`, reasoning effort `xhigh`, from current-thread `read_thread` metadata. The task goal was active in this chat.
- Attempt date: 6 December 2026 (Asia/Dhaka).

## Package identity

- Qualified package run: `7ff02385fc964ad389a7ca13e886735e`, package verification passed with `dirty=false` on source `7b20c9723e0146d724e0bba0ce252ecb95ea8f1d`.
- Windows ZIP SHA-256: `304BDB9A66196238E06373A3F46BAF39A2E2599684FFF10B052F09AFE1A302CA`.
- Executable: `F:\Harnesses\custom-harness\artifacts\evidence\M5\7ff02385fc964ad389a7ca13e886735e\unpacked\desktop\Desktop.exe`.
- Product version: `0.1.0-preview.1+7b20c9723e0146d724e0bba0ce252ecb95ea8f1d`; file version `0.1.0.0`.
- Desktop.exe SHA-256: `560E2CA16E043086F5F5DF6FD613B47FB145873DD4BAD70A402AA32ADD7CCCE3`.
- Environment in package manifest: Windows `10.0.26300.0`.

## Launch and observed blocker

The pre-existing local fixture was selected through demo mode. The application code places its WebView2 profile under `Path.GetTempPath()` in the fixed folder `CustomHarness.M4Desktop.WebView2.C1-01`; no app-supported per-attempt profile option was identified.

1. **Initial launch:** started the packaged executable with `--m4-desktop-demo` (PID `38768`) after setting process-local `TEMP`/`TMP` to a fresh folder under this claim's reserved path. After approximately two seconds, `sky.list_apps()` returned no matching `Desktop.exe` or Custom Harness window; `sky.list_windows()` showed only the unrelated Explorer window. `Get-Process -Id 38768` returned no process. A supplementary `Get-CimInstance Win32_Process` query failed with `Access to a CIM resource was not available to the client.` No exit code or application exception was captured.
2. **One controlled retry:** after confirming the initial process was absent and deleting its empty attempt-owned temp folder, relaunched the same executable and fixture argument with the default `TEMP`/`TMP`. At 1.8 seconds the process was still running, but had `MainWindowHandle=0` and an empty window title; redirected stdout and stderr were both zero bytes. Approximately two seconds later `Get-Process -Id 34348` returned no process. No exit code was captured.
3. After the retry exited, `sky.list_apps()` returned no matching package window. `sky.list_windows()` returned only unrelated File Explorer, titled `Harnesses - File Explorer` (window ID `131764`).

The default-profile retry did not resolve the startup failure. The packaged window remained untargetable, so the keyboard journey stopped at the launch gate. No further launch or alternate UI path was attempted. The default temp profile was not deleted because its pre-attempt contents could not be distinguished safely.

## Keyboard journey and evidence

- Launch invocation: `Desktop.exe --m4-desktop-demo`.
- Post-launch keyboard sequence: **none**; there was no targetable application window to receive input.
- Focus order and visible focus: not observed.
- Navigation to/opening the existing review: not reached.
- `Request changes`, `Mark reviewed & settle`, and keyboard return: not exercised.
- Screenshots: none. The UI helper had no targetable package window from which to capture app evidence.
- No provider sign-in, live harness send, or Windows accessibility/system setting change occurred.

## Cleanup and next step

Both launched processes were absent at cleanup. The initial attempt-owned temp profile root contained zero files and was removed after verifying it was inside `docs/evidence/milestone-4/C1/06/`. The retry's zero-byte stdout/stderr files were retained temporarily for this receipt and then removed from the attempt directory. No other process was stopped.

Retry C1/06 only after the packaged `Desktop.exe --m4-desktop-demo` startup failure is resolved and the window can be made targetable. This receipt does not claim packaged keyboard navigation, actual high contrast, scaling, phone comparison, or full M4-05 completion.
