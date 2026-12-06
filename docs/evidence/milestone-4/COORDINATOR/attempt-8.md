# Coordinator attempt 8 — C1/08 integration and isolated-profile follow-up

- **Date:** 6 December 2026.
- **Role and target:** M4 integration owner; local `main`.
- **Handback:** C1/08 receipt-only branch `m4/C1-08`, clean at `b8124c3f52b56055e8f3f415123eaa08a0b7e618`, claim base `a53dd83b01373a3a551c4788449d92e5dc95ebc8`.

## Integration

The only branch change was `docs/evidence/milestone-4/C1/08/attempt-1.md`; `git show --check` passed. The receipt is integrated on main at `c56524a99ada4e258a99ca8ab641946cbbaac540`.

The single launch used the qualified package with `--m4-desktop-demo` and an explicit working directory. The retained process did not exit within 60 seconds. The worker verified the executable path before stopping only its spawned PID. Its post-stop `.NET Process.ExitCode` value was `-1`; no natural exit code or crash cause was observed. Computer Use returned no app/window, so no UI input, screenshot or relaunch occurred. Redirected stdout/stderr were empty.

## Read-only crash-event query

The earlier sandboxed Application-log query was denied. I reran a limited, elevated `Get-WinEvent` read for Application event IDs 1000, 1001 and 1026 between 2026-12-06 12:05:00Z and 12:08:00Z. It exited 1 with `No events were found that match the specified selection criteria.` This is no matching event record in that interval; it does not establish a crash or explain the hang.

## Changed diagnostic condition

The packaged M4 window creates its WebView2 user-data folder at `Path.Combine(Path.GetTempPath(), UserDataFolderName)` in `src/Desktop/M4/Host/M4DesktopWindow.cs`. C1/07 and C1/08 used the default process temp location. C1/09 therefore tests a unique `TEMP`/`TMP` path set only in the child process, isolating the WebView2 folder while leaving machine variables, prior WebView profiles and source unchanged. The package and keyboard review remain conditional on one unique target window.

M4-05 remains Partial. Two controlled attempts did not return a targetable window; the latest lasted 60 seconds and was stopped after exact-path verification. No natural exit status or crash cause is available. The next attempt must preserve the isolated child environment and not retry within that claim.
