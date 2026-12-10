# Desktop.Linux — Thin Electron Linux Shell

Thin Electron shell hosting the unmodified `integrations/t3/desktop-ui/` on Linux, bridged to the `.NET 9` `Coordinator` via `src/LinuxHost` (`M4Bridge`).

## CLI switches

Matches `src/Desktop/Program.cs:18-85`:

- `(no args)` — connects to the default Linux-safe pipe (`fh-<16hex>` for `${XDG_DATA_HOME:-~/.local/share}/frankenstein-harness/fixture`).
- `<pipe>` — connects to the specified pipe name.
- `--m4-desktop [--demo] [--smoke-handshake] [pipe]` — launches the M4 desktop shell (isolated temp profile in `--demo` / `--smoke-handshake`).
- `--m4-desktop-demo [pipe]` — alias for `--m4-desktop --demo [pipe]`.
- `--smoke <pipe> <run-id>` — probes Coordinator `/status` for `<run-id>` (exit `0` on match, `3` otherwise).
- `--start-coordinator <state-dir>` — starts `Coordinator serve <state-dir> fh-<16hex>` if `coordinator.lock` is not held and polls up to 15s for readiness.
- `--m4-host` or any unknown `--*` switch — prints error to stderr and exits `2`.

## XDG paths & environment variables

- `XDG_DATA_HOME` (default `~/.local/share`): persistent Electron profile at `$XDG_DATA_HOME/frankenstein-harness/desktop-profile`; default state dir at `$XDG_DATA_HOME/frankenstein-harness/fixture`.
- `XDG_CONFIG_HOME` (default `~/.config`): autostart `.desktop` entry at `$XDG_CONFIG_HOME/autostart/frankenstein-harness-coordinator.desktop`.
- `ACCESSIBILITY_ENABLED=1`: enables `--force-renderer-accessibility` (also auto-detected via GNOME `toolkit-accessibility` GSetting).
- `DOTNET`: optional path to the pinned `.NET 9` SDK binary.

## Headless / desktop verification

```bash
cd src/Desktop.Linux
npm ci
node --test tests/
```

GUI behaviours (`BrowserWindow` rendering, tray icon interaction, Wayland HiDPI scaling, Orca AT-SPI2 speech, XDG Portal file dialog) are `PENDING-DESKTOP-SESSION` when run on a headless host without a display server.
