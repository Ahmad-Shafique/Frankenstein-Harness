# Coordinator attempt 7 — C1/07 receipt integration

- **Date:** 6 December 2026.
- **Role and target:** M4 integration owner; local `main`.
- **Main before receipt integration:** `1b0329024743893b87513569161ba909fac1b940`, clean.
- **Worker handback:** `m4/C1-07` at `fcef0cbc4b44ed16e7fa201bc4588169d45917a6`, based on claim SHA `c3499959b0331d526cfe5959c1bd64108a2e62f3`; checkout clean.

## Review and integration

`git diff --name-status c3499959b0331d526cfe5959c1bd64108a2e62f3 m4/C1-07` lists only the reserved receipt `docs/evidence/milestone-4/C1/07/attempt-1.md`. `git show --check --oneline HEAD` passed. The receipt commit was cherry-picked without conflict to local main as `e7ee48d` (`C1/07: record packaged launch blocker`). No product source or shared launch configuration changed.

## Result

The receipt reports one controlled launch of package `ad310ff398844f62a1b7ed9cc1bcc2db` with executable SHA-256 `F1387100F3FEA8DA6ED0937AE2B28E2D62620E499474F37C58392BB739F32338`, `--m4-desktop-demo`, and an explicit package working directory. PID 36296 remained alive at 10 seconds and was absent by the later process check. No unique target window appeared; no UI input, keyboard action, screenshot, or retry was made. Redirected stdout/stderr were empty. The exit code could not be recovered; an Application event-log query was denied, and no matching dump/report was found in the locations checked. Do not infer normal exit or crash.

This does not qualify the packaged keyboard journey. M4-05 remains Partial; actual keyboard navigation, Windows high contrast/scaling, packaged narrow resize and phone comparison remain open. Executor slot 1 is released. A follow-up launch should use a changed diagnostic approach that retains and reads process exit state, or await authorized crash reporting; avoid a blind retry.
