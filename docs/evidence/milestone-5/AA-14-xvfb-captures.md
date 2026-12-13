# AA-14 — Xvfb capture and desktop-session limits

**Tested revision:** `84d47c4202c484e8fa13f0126f743222147026b7` (`alpha/s09`), dirty worktree. No commit was made.

**Command:** `HTTP_PROXY=http://127.0.0.1:8899 HTTPS_PROXY=http://127.0.0.1:8899 NO_PROXY=127.0.0.1,localhost,::1 bash eng/test-linux-cleanroom-podman.sh --archive artifacts/evidence/LINUX-APP/S09/FrankensteinHarness-0.1.0-preview.1-linux-x64.tar.gz --evidence-dir artifacts/evidence/LINUX-APP/S09/cleanroom-final` — **exit 0**.

Rootless Podman pulled `debian:bookworm-slim` (manifest digest `sha256:b1cc73e64d14d8ef890b767427fe0cc67eb4b78ee513cc7166e739f25e2de095`), installed the packaged runtime prerequisites plus Xvfb, confirmed Node and dotnet were absent, and passed the authenticated headless package handshake. The Electron shell then launched under Xvfb and produced:

```text
XVFB_CAPTURE AA-14-xvfb.png 1280x800 53481B
PENDING-DESKTOP-SESSION: Xvfb capture does not establish real display, tray, Wayland, HiDPI, Orca, OS high-contrast, or human walkthrough behavior.
```

The screenshot shows the Frankenstein Harness window with its sidebar, header, and composer. It is stored as a local build artifact at `artifacts/evidence/LINUX-APP/S09/cleanroom-final/xvfb/AA-14-xvfb.png` (SHA-256 `5b69854ea84a166f94ebf17c327018704aec940e701b1de86250fde633f7e187`, 53,481 bytes). Per the evidence policy, the binary is not copied into tracked documentation. The full command output is `artifacts/evidence/LINUX-APP/S09/cleanroom-final/podman-run.log`.

The host had no `DISPLAY` and no Xvfb outside the container. These desktop-session items remain **`PENDING-DESKTOP-SESSION`**:

- Interactive launch and use in a real desktop session.
- Real window-manager behavior, close-to-tray behavior, tray menu, and quit lifecycle.
- X11 and Wayland session behavior.
- Display scaling and HiDPI rendering.
- Native keyboard navigation and focus return.
- OS high-contrast behavior and Orca/screen-reader behavior.
- Human walkthrough of the installed desktop package.

The container screenshot is a startup observation only; it is not evidence that these desktop-session behaviors were verified.
