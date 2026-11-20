# Custom Harness for Windows

Install the .NET 9 Windows Desktop Runtime for your Windows architecture. Extract the entire ZIP to a folder. Run Start-Harness.ps1 from the extracted folder in Windows PowerShell. The launcher starts the coordinator independently and opens the dashboard. It stores fixture state in the current user's local application data.

Enter /goal followed by text to start the background fixture. Use /status and /help to inspect the run. Close the window to hide it in the notification area. Exit dashboard from the tray to close the client while the coordinator keeps working. Run Start-Harness.ps1 again to reconnect. Use Task Manager to stop Coordinator.

The portable build defaults to the offline fixture. The package manifest identifies the source commit and records SHA-256 hashes for its contents.

Use `Start-Harness.ps1 -CoordinatorOnly` to start in the background without opening the dashboard. You can use this command in a per-user sign-in shortcut. The package leaves sign-in startup disabled by default.
