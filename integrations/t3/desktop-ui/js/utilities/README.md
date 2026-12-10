# Coordinator utility drawers

The eight shared views are Planning, Usage, Sessions and timeline, Changes,
Readiness, Model profiles, Switch model, and Browser assistance. Project models
and Application models are separate toolbar entries that open the same profile
editor with a typed scope.

`client.js` sends only named `utility.*` operations through the host WebView
message surface. `src/M4Bridge/UtilityCommands.cs` validates each operation's
closed argument shape and maps it to the existing typed Coordinator command
contracts. It does not expose a JavaScript command-string field. The
Coordinator remains the authority for project state, run identity, staffing,
profiles, Git inspection, readiness, session history, model switching, and
browser ownership.

`drawer-host.js` provides modal semantics, Escape/backdrop/Close dismissal,
exact-invoker focus restoration via the existing U1 focus-return stack, and
focus isolation while a drawer is open. The view modules create their controls
with text nodes so Coordinator output is not interpreted as markup. Browser
mode uses a Markdown file input; the Windows WebView can supply
`window.fhDesktop.pickMarkdownSkill`.

The drawer tests start the real `.NET 9` Coordinator and `LinuxHost`, then use
headless Chromium. They create a disposable Git project and use Chromium's
loopback DevTools endpoint to exercise the optional browser assistance adapter.
No package or bundler step is needed; the static host serves this directory
directly.
