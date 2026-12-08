# M4 desktop host

`M4DesktopWindow` is the only interactive desktop shell. `Desktop.exe` with no
arguments opens it against the default fixture pipe; a single positional pipe
continues to support `eng/start-fixture.ps1`. The aliases
`--m4-desktop [pipe]`, `--m4-desktop --demo [pipe]`, and
`--m4-desktop-demo [pipe]` open the same window. `--smoke <pipe> <run-id>` and
`--start-coordinator <state-directory>` remain noninteractive. Unknown and
retired switches return exit code 2.

The host loads UI files only from
`AppContext.BaseDirectory/integrations/t3/desktop-ui`. `Desktop.csproj` owns the
shipping inventory: `index.html`, `styles/`, `js/`, and `fixtures/`. Build and
publish preserve this tree beside `Desktop.exe`; the parent checkout is never
searched. A missing `index.html` displays the expected bundle path and asks for
a rebuild or reinstall.

Production WebView2 state is stored in
`%LOCALAPPDATA%\FrankensteinHarness\WebView2\desktop`. On first startup, an
uninitialized destination may receive a one-time copy of the previous C1
profile under `%TEMP%`. The source is left intact; migration skips active
clients, initialized destinations, and trees containing reparse points. Demo
and window-smoke runs use isolated temporary profiles and remove them when the
window closes.

The mapped page publishes its effective Light/Dark appearance and validated
semantic color roles. The WPF shell, title bar and retained native dialogs use
those roles, while Windows high contrast uses system brushes. Theme cycles and
persisted appearance remain in the page (`ch.theme`). Planning, usage, active
and archived session history, Git changes, readiness and handoff, model
profiles, model switching, and browser assistance remain reachable from the
host toolbar. Session history, changes, and readiness windows continue to
query the coordinator. The tray menu can reopen the workspace, stop browser
assistance, or exit the desktop process; closing the window hides it to the
tray while the coordinator continues.

Run the relocated package smoke with `eng/test-package.ps1` on Windows. The
Linux `EnableWindowsTargeting` build checks compilation and copied asset bytes;
it does not verify WPF startup, bridge rendering, keyboard use, high contrast,
scaling, title-bar appearance, or native dialogs. These remain
**PENDING-WINDOWS** until `./eng/verify.ps1 -Scope All`, the package smoke, and
the M4-05 appearance/accessibility walkthrough pass on Windows.
