# Frankenstein Harness for Linux

The Linux tarball is published self-contained by default. The installed machine needs no Node.js, .NET SDK, or .NET runtime. Extract the entire `FrankensteinHarness-<version>-linux-x64.tar.gz` archive to a folder and run `./start-harness.sh` from the extracted folder. `--framework-dependent` is an explicit build-time opt-out for environments that already provide the .NET 9 Runtime.

The package uses the system `git`, `ca-certificates`, `util-linux` (`flock`), and the Electron shared libraries declared in the `.deb` `Depends` field. The portable launcher checks `git` and the Electron shared libraries before starting and reports missing prerequisites in one readable error. It contains the Codex driver as type-stripped `.mjs` files and uses Electron's `ELECTRON_RUN_AS_NODE` mode for its JavaScript helpers.

The launcher starts `coordinator/Coordinator` independently over a Linux-safe Unix domain socket (`fh-<16hex>`) and opens the M4 desktop view in the bundled Electron shell (`desktop/frankenstein-harness`). Its bundled UI is at `desktop/integrations/t3/desktop-ui/` and its bridge host is at `linux-host/LinuxHost`.

## State and profile paths

- **Fixture state:** `${XDG_DATA_HOME:-~/.local/share}/frankenstein-harness/fixture` (override with `--state-dir <dir>`).
- **Desktop profile:** `${XDG_DATA_HOME:-~/.local/share}/frankenstein-harness/desktop-profile`.
- **Autostart entry:** `${XDG_CONFIG_HOME:-~/.config}/autostart/frankenstein-harness-coordinator.desktop`.

## Usage

- `./start-harness.sh` — starts the coordinator if not already running and opens the M4 desktop window.
- `./start-harness.sh --coordinator-only` — starts the coordinator in the background without opening the desktop window.
- `./start-harness.sh --sign-in enable` / `status` / `disable` — manages the per-user XDG autostart `.desktop` entry. Supply the same `--state-dir` to each command and disable the entry before moving the extracted folder.
- `./start-harness.sh --window-smoke` — runs the M4 desktop shell with `--m4-desktop --smoke-handshake` and exits after verifying the bridge handshake.

## Chromium sandbox note

In a portable `.tar.gz` extraction, `desktop/chrome-sandbox` is not owned by `root:root` with mode `4755`. Either:

1. Install the `.deb` package (`dpkg -i frankenstein-harness_<version>_amd64.deb`), which installs `/opt/frankenstein-harness` with `4755` on `chrome-sandbox` and exposes `/usr/bin/frankenstein-harness`, or
2. Set `chown root:root desktop/chrome-sandbox && chmod 4755 desktop/chrome-sandbox`, or
3. Run with `ELECTRON_DISABLE_SANDBOX=1 ./start-harness.sh` in environments without a setuid sandbox helper.

The portable build defaults to the offline fixture. The `package.json` manifest identifies the source revision and records SHA-256 hashes for every packaged file. A local development candidate built from a dirty tree is marked dirty in its manifest and is not a release artifact.
