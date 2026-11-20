# Build state

Package verification passed on clean candidate `9bc5e6ca96ea88f7e086ab3e49d3d15a4b7aaef3`. The packaged launcher supports coordinator-only startup, reuses a running coordinator, and recovers persisted state when the sign-in shortcut target starts a new coordinator. See docs/checkpoints/M5.md.

The package receipt is under `artifacts/evidence/M5/fdda7134be794c1d91a150d596ab75f3`. On Windows with current-user named-pipe access, run `powershell -NoProfile -File eng/verify.ps1 -Scope Package` to repeat it.

Tray reopening and a real sign-in transition require an interactive Windows surface with taskbar access. The remaining release requirements are in `docs/RELEASE-STATUS.md`.
