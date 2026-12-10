# Plan LX-05 · Deterministic Linux packaging (.tar.gz / AppImage / .deb) and CI gate

- **ID:** `LX-05`
- **One observable outcome:** `eng/package-linux-app.sh` produces a deterministic, manifest-hashed `FrankensteinHarness-<version>-linux-x64.tar.gz` (plus `.AppImage` and `.deb` artifacts) containing the `linux-x64` `Coordinator`, `LinuxHost`, `Desktop.Linux` Electron shell, bundled `integrations/t3/desktop-ui`, and `start-harness.sh`; `eng/test-linux-package.sh` relocates it to a fresh `/tmp` directory and proves startup, manifest hashes, UI closure, and headless smoke handshake; and `.github/workflows/ci.yml` executes the Linux package smoke on every push and PR.
- **Why now:** Windows has deterministic packaging (`eng/package.ps1` / `eng/package-linux.sh` / `eng/package/package.py`) and relocated smoke tests (`eng/test-package.ps1`), whereas `eng/package-linux.sh` currently only cross-compiles the **Windows** ZIP (`win-x64`). True Linux parity requires a first-class installable/portable Linux artifact verified on every CI run.
- **Dependencies:** Requires `LX-01`, `LX-02`, `LX-03`, and `LX-04` (and `PL-01` if wiring `check-demo.sh` together).
- **Size:** 6–8 files, ~420–560 LOC (Python packager extension, Bash scripts, CI workflow, Linux portable docs).

## Write boundary

May create or modify only:

- `eng/package/package.py` (extend with `--platform linux-x64` support for deterministic `.tar.gz`, executable bit preservation `0o755` for ELF binaries/scripts, and Linux manifest `runtime` field)
- `eng/package-linux-app.sh` (new: builds deterministic `linux-x64` `.tar.gz`, optional `--appimage` and `--deb` packaging)
- `eng/test-linux-package.sh` (new: relocated clean-temp extraction + manifest/UI audit + Coordinator/LinuxHost/Electron smoke + `--sign-in enable/status/disable` test in temp `XDG_CONFIG_HOME`)
- `eng/package/linux-desktop-entry.template` (`.desktop` launcher + icon metadata for AppImage/`.deb`)
- `docs/PORTABLE-LINUX.md` (new user install/run guide matching `docs/PORTABLE.md`)
- `.github/workflows/ci.yml` (add `linux-package-smoke` job running `eng/package-linux-app.sh` + `eng/test-linux-package.sh` under `xvfb-run`)

Must not break `eng/package-linux.sh` (Windows cross-build), `eng/package.ps1`, `eng/audit-package-drift.sh`, or `eng/audit-desktop-package.sh`.

## Ordered steps

1. **Extend `eng/package/package.py` for deterministic Linux archives:**
   - Add `create-linux` and `verify-linux` subcommands (leaving Windows `create`/`verify`/`audit-source` 100% untouched so existing self-tests and Windows drift guards remain green).
   - Write normalized POSIX `.tar.gz` (`mtime=1577836800`, `uid=0`, `gid=0`, `uname=""`, `gname=""`, ordinal path sort, gzip `mtime=0`, preserving `0o755` on ELF binaries and `.sh` launchers and `0o644` on data assets).
   - Generate canonical UTF-8/LF `package.json` with `version`, `source`, `runtime: ".NET 9 Runtime (linux-x64) + Electron"`, and ordinal-sorted SHA-256 `files` array.
   - Verify presence and non-trivial size of `coordinator/Coordinator`, `host/LinuxHost`, `desktop/frankenstein-harness` (Electron binary), `start-harness.sh`, exact `integrations/t3/desktop-ui/` source inventory (all files matching source bytes), and ES module import closure.
   - Add unit tests in `eng/package/test_package_linux.py` proving two builds in different orders/timestamps produce identical SHA-256 digests and that mutating 1 byte fails verification.
2. **Create `eng/package-linux-app.sh`:**
   - Mirror `eng/package-linux.sh` discipline: refuse dirty checkout unless `--allow-dirty`, refuse evidence paths overlapping tracked source, lockfile hash check before/after (`packages*.lock.json` and `pnpm-lock.yaml` must not mutate).
   - Publish `src/Coordinator` and `src/LinuxHost` for `linux-x64` (`--self-contained true` or framework-dependent `.NET 9` matching the chosen distribution flag; default `--self-contained false` for `.tar.gz` parity with Windows, `--self-contained true` for AppImage/`.deb`).
   - Stage `src/Desktop.Linux` Electron app + bundled `integrations/t3/desktop-ui/` + `eng/start-linux-package.sh` (as `start-harness.sh`) + `docs/PORTABLE-LINUX.md` (as `README.md`).
   - Invoke `eng/package/package.py create-linux` and `verify-linux`, emitting `FrankensteinHarness-<version>-linux-x64.tar.gz` and `.sha256`.
   - When `--deb` is passed (and `dpkg-deb` is available), assemble a standard `/opt/frankenstein-harness` + `/usr/bin/frankenstein-harness` + `/usr/share/applications/frankenstein-harness.desktop` Debian package; when `--appimage` is passed (and `appimagetool` is available), assemble an AppDir + `.AppImage`.
3. **Create `eng/test-linux-package.sh` (relocated package smoke):**
   - Extract `FrankensteinHarness-<version>-linux-x64.tar.gz` into a clean `/tmp` directory outside the Git checkout (proving zero repo-path assumptions!).
   - Run `package.py verify-linux` on the archive.
   - Run `start-harness.sh --state-dir "$TEMP_STATE" --coordinator-only`, verify `/status` over the Linux-safe pipe, verify second invocation detects existing `coordinator.lock` without spawning a duplicate `Coordinator`.
   - Run `start-harness.sh --state-dir "$TEMP_STATE" --sign-in enable` / `status` / `disable` against a temp `XDG_CONFIG_HOME` and verify `.desktop` file creation, conflict refusal for foreign target (negative control), and clean removal.
   - When `DISPLAY` or `xvfb-run` is available, run `start-harness.sh --state-dir "$TEMP_STATE" --window-smoke` and assert exit 0; otherwise run `LinuxHost` + headless Chromium `LX-01` journey against the relocated bundle and explicitly print `PENDING-XVFB` for the Electron window portion.
   - Cleanly stop the relocated `Coordinator` and assert zero leftover processes or socket files.
4. **Wire CI (`.github/workflows/ci.yml`):**
   - Add a `linux-package-smoke` job on `ubuntu-latest` that installs `xvfb`, builds `FrankensteinHarness-<version>-linux-x64.tar.gz` + `.deb`, and runs `xvfb-run -a bash eng/test-linux-package.sh`.

## Verification command (must fail on negative controls)

```bash
# 1. Deterministic packager unit tests (must fail if 1 byte changes)
python3 -m unittest discover -s eng/package -p 'test_package*.py'

# 2. Build portable Linux package (dev candidate) and run relocated smoke
PATH="$HOME/.dotnet:$PATH" bash eng/package-linux-app.sh --allow-dirty --evidence-dir /tmp/lx05-pkg
bash eng/test-linux-package.sh --archive /tmp/lx05-pkg/FrankensteinHarness-*.tar.gz

# 3. Negative control: corrupt 1 byte in extracted UI or archive and confirm verify-linux exits 1
python3 - <<'PY'
import subprocess, tarfile, tempfile
from pathlib import Path
# Tamper test: repack archive omitting js/announce.js and assert verify-linux returns non-zero
PY
```

## What this plan does not prove

- Does not prove desktop-environment-specific integration across GNOME, KDE Plasma, XFCE, and Wayland compositors (tray rendering, global scaling, `.deb` install menu icon refresh, Orca AT-SPI2 traversal) — those remain `PENDING-DESKTOP-SESSION` / `PENDING-DEVICE`.
- Does not prove RPM/Flatpak/Arch packaging (deferred past Linux v1; `.tar.gz` + `.AppImage` + `.deb` cover portable + Ubuntu/Debian + distro-agnostic Linux v1).
- Does not replace or weaken the Windows CI job (`windows-package-smoke` remains `PENDING-WINDOWS`).
