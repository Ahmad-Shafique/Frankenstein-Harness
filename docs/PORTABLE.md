# Frankenstein Harness for Windows

Install the .NET 9 Windows Desktop Runtime and WebView2 Runtime for your Windows architecture. Extract the entire ZIP to a folder. Run Start-Harness.ps1 from the extracted folder in Windows PowerShell. The launcher starts the coordinator independently and opens the M4 desktop view. Its bundled UI is at `desktop/integrations/t3/desktop-ui/`, beside the desktop executable. It stores fixture state in the current user's local application data and WebView2 data under `%LOCALAPPDATA%\FrankensteinHarness\WebView2\desktop`.

Enter /goal followed by text to start the background fixture. Use /status and /help to inspect the run. Close the window to hide it in the notification area. The tray menu can reopen the M4 workspace, stop browser assistance, or exit the desktop client while the coordinator keeps working. Run Start-Harness.ps1 again to reconnect. Use Task Manager to stop Coordinator.

`Desktop.exe` with no switches opens the M4 shell. `--m4-desktop` is an explicit alias, and `--m4-desktop --demo` uses a temporary isolated WebView2 profile. The retired `--m4-host` switch reports an error instead of opening the old spike window.

The portable build defaults to the offline fixture. The package manifest identifies the source commit and records SHA-256 hashes for its contents.

Use `Start-Harness.ps1 -CoordinatorOnly` to start in the background without opening the dashboard. Sign-in startup is off by default. Run Start-Harness.ps1 -SignIn Enable to create a per-user Startup shortcut. The shortcut targets the packaged Desktop.exe directly and starts the coordinator hidden with the chosen state directory; it does not invoke PowerShell or open the dashboard. It confirms the coordinator responds to /status so a persisted run is recovered before the shortcut exits. Use -SignIn Status to check it and -SignIn Disable to remove it. Supply the same state directory to each command. Disable the shortcut before moving the package.
