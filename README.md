# Custom Windows Harness

The current build is a deterministic Windows prototype. Its background fixture runs for 20 checkpoints. The dashboard closes to the notification area and can reconnect to the same coordinator. Use /goal followed by text to start or revise a fixture run. Plain text records direction in the active run. /status shows progress, and /help lists the commands.

From the repository root in PowerShell, run:

```powershell
& ./eng/verify.ps1 -Scope Quick -Milestone M1
& ./eng/start-fixture.ps1
```

The Windows named pipe requires a regular process running as the same user. The fixture state lives under artifacts/fixture-state by default. The tray's Exit dashboard action exits the client. The separately started coordinator continues fixture work. Use Task Manager to stop Coordinator when finished.

The prototype stores its active run and mutation receipts in an atomic JSON snapshot. See docs/BUILD-STATE.md and docs/checkpoints for acceptance status.
