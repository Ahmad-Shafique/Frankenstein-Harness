# AA-13 — Linux package clean-room proof

**Assertion:** A Linux tarball installs and completes the authenticated M4 bridge handshake on Debian without Node.js, a .NET SDK, or a .NET runtime. The `.deb` declares the tested shared libraries and does not declare Node.js or dotnet.

**Tested revision:** `84d47c4202c484e8fa13f0126f743222147026b7` (`alpha/s09`), dirty worktree (`DIRTY 1` in the archive manifest). No commit was made. Package artifacts and full command logs are local, ignored output under `artifacts/evidence/LINUX-APP/S09/`.

## Package build and metadata

Command: `PATH="$HOME/.dotnet:$PATH" bash eng/package-linux-app.sh --allow-dirty --deb --evidence-dir artifacts/evidence/LINUX-APP/S09` — **exit 0**.

- Tarball: `artifacts/evidence/LINUX-APP/S09/FrankensteinHarness-0.1.0-preview.1-linux-x64.tar.gz`, 181,087,998 bytes, SHA-256 `86a95ce40cfb49451e2ade86b0f66d55b19c20266f6655abe435cded39672a05`.
- `.deb`: `artifacts/evidence/LINUX-APP/S09/frankenstein-harness_0.1.0-preview.1_amd64.deb`, SHA-256 `5ba5c0f45b06c574ea62e458a6a45e7658d0993895c607c64402c7366cf22633`.
- The build restored Coordinator and LinuxHost in locked mode and published both self-contained for `linux-x64`.
- `dpkg-deb -f <deb> Depends` returned this line verbatim:

```text
libgtk-3-0t64 | libgtk-3-0, libnss3, libatk1.0-0t64 | libatk1.0-0, libatk-bridge2.0-0t64 | libatk-bridge2.0-0, libcups2t64 | libcups2, libdrm2, libgbm1, libxkbcommon0, libxcomposite1, libxdamage1, libxfixes3, libxrandr2, libasound2t64 | libasound2, libpango-1.0-0, libcairo2, libicu76 | libicu72, git, ca-certificates, util-linux
```

The dependency check found zero `nodejs` and zero `dotnet` entries. The old and `t64` alternatives cover the tested Debian package families.

A controlled launcher diagnostic check used an `ldd` stub that returned `libnss3.so => not found`. `start-harness.sh --coordinator-only` exited 1 with the exact message `FAIL required Electron shared libraries are missing: libnss3.so (install the package's declared runtime dependencies).`

The archive lists plain JavaScript drivers, including:

```text
drivers/codex/codex-app-server-stub.mjs
drivers/codex/codex-discovery.mjs
drivers/codex/codex-driver-host.mjs
```

The packaged `start-harness.sh` has three JavaScript helper invocations, all using `ELECTRON_RUN_AS_NODE=1` with `desktop/frankenstein-harness`; it has no standalone `node` command.

The final archive inspection used `tar tzf <tarball> | rg '^drivers/codex/.*\.mjs$' | head -3` and returned the three paths above. `tar xOf <tarball> start-harness.sh | rg -n '(^|[[:space:]])node([[:space:]]|$)|ELECTRON_RUN_AS_NODE'` returned only these runner lines:

```text
94:  ELECTRON_RUN_AS_NODE=1 "$DESKTOP_DIR/frankenstein-harness" --input-type=module -e '
115:  ELECTRON_RUN_AS_NODE=1 "$DESKTOP_DIR/frankenstein-harness" --input-type=module -e '
131:PIPE_NAME=$(ELECTRON_RUN_AS_NODE=1 "$DESKTOP_DIR/frankenstein-harness" --input-type=module -e '
```

## Installed-package handshake

Command: `PATH="$HOME/.dotnet:$PATH" bash eng/test-linux-package.sh --archive artifacts/evidence/LINUX-APP/S09/FrankensteinHarness-0.1.0-preview.1-linux-x64.tar.gz` — **exit 0** on the Linux host.

The test extracted the tarball to a temporary directory, started the relocated Coordinator and LinuxHost, authenticated, and stopped the processes cleanly. Transcript:

```text
PASS POST /__m4_auth status=200 (session cookie issued)
PASS /__m4_ws hello-ack echoMode=coordinator
PASS m4.list result={"success":true,"status":"ok","host":{"environmentId":"env-local-c383455622a242618d8f75d065b0af5c","friendlyName":"This device","displayLabel":"This device","ownerAccountId":"local-host-owner","connectionStatus":"online","isCurrentDevice":true,"lastConfirmedAt":"2026-12-13T01:13:50.333211+00:00"},"route":{"harnessInstanceId":"m4-unavailable","harnessKind":"unavailable","displayName":"Unavailable","accountAlias":"This device","modelId":"unavailable","modelDisplayName":"No model available","capabilities":[]},"sidebar":{"needsAttention":[],"working":[],"settled":[]},"routes":[{"id":"codex","label":"Codex","available":false,"reason":"codex_runtime_unavailable"},{"id":"deepseek_harness","label":"DeepSeek Harness","available":false,"reason":"dsh_unavailable_on_linux_and_acp_resume_unqualified"}]}
PASS relocated Coordinator stopped with zero leftover processes or socket
SUMMARY linux-package-smoke=PASS
```

The `m4.list` result is successful. Its route data reports Codex and DeepSeek unavailable in this local host configuration; provider availability was not part of this package handshake assertion.
The host run's full output is in `artifacts/evidence/LINUX-APP/S09/headless-smoke-final.log`.

## Debian clean-room container

Command: `HTTP_PROXY=http://127.0.0.1:8899 HTTPS_PROXY=http://127.0.0.1:8899 NO_PROXY=127.0.0.1,localhost,::1 bash eng/test-linux-cleanroom-podman.sh --archive artifacts/evidence/LINUX-APP/S09/FrankensteinHarness-0.1.0-preview.1-linux-x64.tar.gz --evidence-dir artifacts/evidence/LINUX-APP/S09/cleanroom-final` — **exit 0**.

Rootless Podman pulled `docker.io/library/debian:bookworm-slim` successfully (image manifest digest `sha256:b1cc73e64d14d8ef890b767427fe0cc67eb4b78ee513cc7166e739f25e2de095`). The image was built from the tarball and run with `--network=none`. Debian package installation used HTTPS through the configured proxy and a temporary copy of the host CA bundle in the untracked build context. The image verified `node=absent dotnet=absent`, then produced its own successful `__m4_auth`, `hello-ack echoMode=coordinator`, and `m4.list` result. Its exact transcript, including the container-specific host ID, is in `artifacts/evidence/LINUX-APP/S09/cleanroom-final/podman-run.log`.

The base image pull succeeded; this was not a `BLOCKED-CONTAINER-REGISTRY` run.

## Gates and limits

- After `export PATH="$HOME/.dotnet:$PATH"`, `HTTP_PROXY=http://127.0.0.1:8899 HTTPS_PROXY=http://127.0.0.1:8899 NO_PROXY=127.0.0.1,localhost,::1 bash eng/verify-linux.sh` — **exit 0**; build had zero warnings/errors and every executed Linux group passed. It marked the Windows-only credential-store/process-crash group `PENDING-WINDOWS`.
- After the same `PATH` export, `HTTP_PROXY=http://127.0.0.1:8899 HTTPS_PROXY=http://127.0.0.1:8899 NO_PROXY=127.0.0.1,localhost,::1 bash eng/verify-all.sh` — **exit 127** because no Chromium, Chrome, or Edge executable was installed.
- The unified gate with those proxy values and `--skip-browser` — **exit 0**, with `PENDING-BROWSER` for browser-backed UI and LinuxHost journey coverage and `PENDING-WINDOWS` for Windows-only contracts.
- The non-browser unified gate passed Android notification/UI tests, route vectors, package tests, static checks, evidence-size checks, and Markdown link checks.

The host had no `DISPLAY` and no Xvfb outside the container. Every desktop-session-only item remains **`PENDING-DESKTOP-SESSION`**: interactive startup in a real user display session; real window-manager behavior and tray lifecycle; X11/Wayland behavior; display scaling and HiDPI; native keyboard/focus behavior; OS high-contrast behavior; Orca/screen-reader behavior; and a human desktop walkthrough. Xvfb capture evidence does not satisfy those checks.

**Next blocker:** Run the desktop-session items on a machine with a real display, and run browser-backed suites with `C1_BROWSER_PATH` set to Chromium, Chrome, or Edge. Windows-only contracts require the Windows gate.
