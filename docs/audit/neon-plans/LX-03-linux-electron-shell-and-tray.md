# Plan LX-03 · Thin Electron Linux desktop shell with tray, theme, file picker, and autostart

- **ID:** `LX-03`
- **One observable outcome:** A thin Electron shell (`src/Desktop.Linux/`) launches on Linux, connects to the `.NET 9` `Coordinator` via the extracted `M4Bridge` transport, hosts the unmodified `integrations/t3/desktop-ui/` in a Chromium `BrowserWindow` with `window.chrome.webview` bridged via `preload.js`, hides to a Linux tray icon (`StatusNotifierItem`/AppIndicator3) on close while keeping `Coordinator` alive, syncs Light/Dark/System/High-Contrast appearance, exposes XDG Portal file selection for Markdown skills, enforces single-instance window focus, and ships `eng/start-linux-package.sh` with `--sign-in enable|disable|status` managing an XDG autostart `.desktop` entry.
- **Why now:** `LX-01` proved the `desktop-ui` + `M4Bridge` + `Coordinator` stack works headlessly on Linux. `LX-03` delivers the actual Linux desktop shell with full OS integration parity for window management, tray, theming, file dialogs, clipboard, HiDPI scaling, AT-SPI2 accessibility, single-instance behavior, and sign-in autostart.
- **Dependencies:** Requires `LX-01` (`src/M4Bridge` + `src/LinuxHost` + Linux-safe pipe naming) and a `docs/BUILD-DECISIONS.md` entry approving Electron as the thin Linux presentation shell over the `.NET 9` Coordinator/bridge (amending the `AGENTS.md` `.NET 9 desktop host` rule for Linux).
- **Size:** 10–12 files in `src/Desktop.Linux/` + `eng/start-linux-package.sh`, ~650–850 LOC JS/TS/Bash.

## Write boundary

May create or modify only:

- `src/Desktop.Linux/**` (new Electron shell package: `package.json`, `pnpm-lock.yaml`, `main.mjs`, `preload.cjs`, `tray.mjs`, `coordinator-launcher.mjs`, `autostart.mjs`, `README.md`, `tests/**`)
- `eng/start-linux-package.sh` (Linux parity equivalent of `eng/start-package.ps1`)
- `docs/BUILD-DECISIONS.md` (append one ADR recording the Linux Electron-shell decision)

Must not modify `src/Desktop/**`, `src/Core/**`, `src/Infrastructure/**`, `src/Coordinator/**`, or `integrations/t3/desktop-ui/**` (aside from zero-change consumption).

## Ordered steps

1. **Record the stack decision in `docs/BUILD-DECISIONS.md`:**
   - Append a dated decision entry explaining why Linux uses a thin Electron shell over the `.NET 9` `Coordinator` + `M4Bridge` (100% Blink/Chromium parity with WebView2, AT-SPI2 accessibility, out-of-the-box StatusNotifierItem tray & XDG Portal dialogs, zero WebKitGTK distro drift, 928/928 `.NET 9` contracts untouched).
2. **Scaffold `src/Desktop.Linux/` (`package.json`, pinned `electron` version, lockfile):**
   - Pin one exact Electron release (e.g., `electron@35.x` matching Chromium/Node LTS) with zero unnecessary runtime dependencies.
   - Add `src/Desktop.Linux/README.md` documenting CLI switches, XDG paths, and environment variables.
3. **Implement CLI parity and single-instance behavior (`main.mjs`):**
   - Match every switch in `src/Desktop/Program.cs:18-85`:
     - No args / single positional pipe / `--m4-desktop [--demo] [--smoke-handshake] [pipe]` / `--m4-desktop-demo [pipe]`
     - `--smoke <pipe> <run-id>` (delegates to `LinuxHost --smoke` or `Coordinator send`)
     - `--start-coordinator <state-dir>` (delegates to `coordinator-launcher.mjs` using `coordinator.lock` flock check + Linux-safe pipe name from `LX-01`)
     - `--m4-host` and unknown `--*` flags return exit code `2` with clear stderr message.
   - Call `app.requestSingleInstanceLock()` for interactive mode (skip in `--demo` and `--smoke-handshake` so isolated smokes can run concurrently); on `second-instance`, restore and focus the hidden/minimized main window.
   - Store persistent profile under `${XDG_DATA_HOME:-~/.local/share}/frankenstein-harness/desktop-profile` (and use an isolated temp `userData` directory deleted on exit for `--demo` / `--smoke-handshake`, matching `M4DesktopWindow.cs:403-419`).
4. **Implement `BrowserWindow` + `preload.cjs` + `M4Bridge` loopback connection:**
   - Spawn bundled `LinuxHost` (`--pipe <pipe> --ui-dir <bundled-desktop-ui>`) as a child process bound to Electron's lifetime, reading `READY url=... token=...`.
   - Open `BrowserWindow` with `width: 1440, height: 860, minWidth: 420, minHeight: 320`, `title: "Frankenstein Harness"`, `contextIsolation: true`, `nodeIntegration: false`, `sandbox: true`.
   - Block navigation outside `http://127.0.0.1:<port>/` and `about:blank`, and block `setWindowOpenHandler` (`{ action: 'deny' }`), matching `M4DesktopWindow.cs:513-519`.
   - In `preload.cjs`, expose `window.chrome.webview` (`postMessage`, `addEventListener("message", ...)`, `removeEventListener`) wired to the authenticated local WebSocket or Electron `ipcRenderer`, plus a scoped `window.fhDesktop.pickMarkdownSkill()` IPC for XDG Portal `dialog.showOpenDialog` (`filters: [{ name: 'Markdown files', extensions: ['md', 'markdown'] }]`).
   - Pass `--force-renderer-accessibility` when AT-SPI2 / screen reader is active (`ACCESSIBILITY_ENABLED=1` or GNOME `toolkit-accessibility` GSetting), and respect Electron `nativeTheme` (`themeSource` synced from the `theme` message sent by `main.js:221`; `shouldUseHighContrastColors` synced to `forced-colors`).
5. **Implement system tray & close-to-tray (`tray.mjs`):**
   - Create an Electron `Tray` (StatusNotifierItem / `libayatana-appindicator3` on Linux) with bundled PNG icon and exact 3-item menu matching `M4DesktopWindow.cs:124-140`:
     - `Open Harness` (shows/focuses window)
     - `Stop browser assistance` (sends `/assist stop` to Coordinator over `M4Bridge`)
     - separator
     - `Exit Harness` (sets `exitRequested = true`, destroys tray, quits Electron while leaving `Coordinator` running!)
   - Intercept `mainWindow.on('close', e => { if (!exitRequested) { e.preventDefault(); mainWindow.hide(); } })`.
   - In `--smoke-handshake` mode: exit `0` 200 ms after `hello-ack` is received from the real `Coordinator` (matching `M4DesktopWindow.cs:164-170`), or exit `1` on 15s timeout.
6. **Implement launcher & XDG autostart (`eng/start-linux-package.sh` + `autostart.mjs`):**
   - `eng/start-linux-package.sh` mirrors `eng/start-package.ps1`:
     - Default state dir: `${XDG_DATA_HOME:-$HOME/.local/share}/frankenstein-harness/fixture`.
     - Computes the same Linux-safe pipe name (`fh-<16hex>`).
     - Checks `coordinator.lock` (`flock`), spawns `coordinator/Coordinator serve <state> <pipe>` detached if not running.
     - Supports `--coordinator-only`, `--window-smoke`, `--sign-in enable|disable|status`.
     - `--sign-in enable` writes `${XDG_CONFIG_HOME:-$HOME/.config}/autostart/frankenstein-harness-coordinator.desktop` targeting the packaged launcher with `--start-coordinator <state>` (refusing to overwrite a `.desktop` file pointing to a different package/state dir, matching `start-package.ps1:19-21`).

## Verification command (must fail on negative controls)

```bash
# 1. Unit tests for CLI parsing, single-instance lock, navigation guard, and XDG autostart (no display needed)
node --test src/Desktop.Linux/tests/*.test.mjs

# 2. Headless Electron smoke handshake (requires xvfb-run on headless CI; passes on display-equipped Linux host)
xvfb-run -a bash eng/start-linux-package.sh --state-dir "$(mktemp -d)" --window-smoke

# 3. Negative control: retired --m4-host switch must exit 2
node src/Desktop.Linux/tests/cli-smoke.mjs --assert-retired-exit-2
```

## What this plan does not prove

- Does not run on this headless server without `xvfb-run` (`Xvfb` is not currently installed on this host; unit tests run without Xvfb, full Electron window launch requires `xvfb-run` in CI or a local desktop session).
- Does not prove GNOME Shell vs KDE Plasma vs Sway tray icon rendering, Wayland fractional HiDPI crispness, or Orca screen-reader speech cadence (those remain `PENDING-DESKTOP-SESSION` until exercised on a live Linux desktop).
- Does not yet port the 8 retained M3 WPF utility dialogs (covered by `LX-04`).
