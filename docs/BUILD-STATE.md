# Build state

The implementation repository is C:/Users/User/Desktop/Harnesses/custom-harness. Package and Quick passed on clean candidate fcf39596aa09aa4ec02817584e383d002748aea7. The Windows preview ZIP and checksum are recorded in docs/checkpoints/M5.md. The full release remains open.

## Resume M5-DESKTOP-SESSION

Use the unpacked preview to test normal dashboard launch, close to tray, tray reopen, and desktop termination followed by reconnect. Verify that a separate coordinator process advances while the dashboard is closed. Record live observations and update the release matrix.

Run & ./eng/verify.ps1 -Scope Package -Milestone M5 from a clean checkout and regular same-user Windows PowerShell to reproduce the package and unpacked smoke test. Live DeepSeek verification still requires an explicitly configured Windows credential and provider entitlement. No verification process is in flight.
