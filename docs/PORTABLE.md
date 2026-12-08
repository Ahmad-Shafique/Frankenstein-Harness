# Frankenstein Harness for Windows

Install the .NET 9 Windows Desktop Runtime for your Windows architecture. Extract the entire ZIP to a folder. Run Start-Harness.ps1 from the extracted folder in Windows PowerShell. The launcher starts the coordinator independently and opens the M4 desktop view with its local UI assets. It stores fixture state in the current user's local application data.

Enter /goal followed by text to start the background fixture. Use /status and /help to inspect the run. Close the window to hide it in the notification area. Exit the desktop client from the tray to close the window while the coordinator keeps working. Run Start-Harness.ps1 again to reconnect. Use Task Manager to stop Coordinator.

The portable build defaults to the offline fixture. The package manifest identifies the source commit and records SHA-256 hashes for its contents.

Use `Start-Harness.ps1 -CoordinatorOnly` to start in the background without opening the dashboard. Sign-in startup is off by default. Run Start-Harness.ps1 -SignIn Enable to create a per-user Startup shortcut. The shortcut targets the packaged Desktop.exe directly and starts the coordinator hidden with the chosen state directory; it does not invoke PowerShell or open the dashboard. It confirms the coordinator responds to /status so a persisted run is recovered before the shortcut exits. Use -SignIn Status to check it and -SignIn Disable to remove it. Supply the same state directory to each command. Disable the shortcut before moving the package.
