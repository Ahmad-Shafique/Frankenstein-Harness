# Plan LX-01 · Headless Linux M4Bridge + browser UI journey against real Coordinator

- **ID:** `LX-01`
- **One observable outcome:** A platform-neutral `.NET 9` `M4Bridge` host (`src/M4Bridge/` + `src/LinuxHost/`) serves the unmodified `integrations/t3/desktop-ui/` bundle over loopback HTTP/WebSocket, translates `window.chrome.webview` messages to the real `.NET 9` `Coordinator` over a Linux Unix domain socket (with a Linux-safe pipe name under 107 bytes), and completes a full headless Chromium review journey (`thread.create` → `turn.send` → streaming `turn.poll` → `Needs attention` → `review.settle` → `Settled` → `review.undo`) with zero new OS packages and all 928 existing contract checks unchanged.
- **Why now:** This is the cheapest falsifiable test of the owner's premise ("the logic is already abstracted") on this Linux host today. Before committing to Electron packaging or utility-drawer rewrites, it proves that `Core` + `Infrastructure` + `Coordinator` (`M4LocalGateway`) + `integrations/t3/desktop-ui` already run end-to-end on Linux with only a thin bridge transport swap.
- **Dependencies:** None. First Linux slice.
- **Size:** 6–8 new/edited files, ~420–560 LOC.

## Write boundary

May create or modify only:

- `src/M4Bridge/**` (new `net9.0` class library + `README.md`)
- `src/LinuxHost/**` (new `net9.0` loopback web+WebSocket bridge executable + `README.md`)
- `src/Desktop/Desktop.csproj` (add `<ProjectReference Include="..\M4Bridge\M4Bridge.csproj" />`)
- `src/Desktop/M4/Host/M4Bridge.cs` (thin adapter delegating protocol logic to `Harness.M4Bridge`)
- `Harness.sln` (add `M4Bridge` and `LinuxHost`)
- `tests/m4/linux-host/**` (new headless E2E Node/CDP test + `README.md`)

Must not modify `integrations/t3/desktop-ui/js/main.js` or `client.js` (the whole point is proving the UI runs unmodified via a `window.chrome.webview` preload/shim script!). Must not weaken any assertion in `tests/ContractTests/` or `tests/M4ContractTests/`.

## Ordered steps

1. **Extract platform-neutral `M4Bridge` protocol engine (`src/M4Bridge/`):**
   - Create `src/M4Bridge/M4Bridge.csproj` targeting `net9.0` referencing `src/Core` and `src/Infrastructure`, plus `src/M4Bridge/README.md`.
   - Define `IM4WebViewTransport` (`event Action<string, string>? MessageReceived;` `(origin, json)`, `void PostMessageAsJson(string json);`, `void Reload();`).
   - Move the protocol state machine from `src/Desktop/M4/Host/M4Bridge.cs` (`M4BridgeCore`, `M4BindingRecord`, `M4Appearance`, `hello`/`send`/`settle`/`theme`/`m4.*` routing, `IsValidBridgeShape`, `CreateWebViewJson`, `IsLocalOrigin`) into `src/M4Bridge/M4BridgeCore.cs`. Accept configurable allowed origins (`https://m4host.local/` for WebView2, `http://127.0.0.1:<port>/` for loopback Linux host).
   - Add `src/M4Bridge/PipeNaming.cs`: compute a Linux-safe pipe name `fh-<first-16-hex-of-SHA256(normalizedPath)>` (total `/tmp/CoreFxPipe_fh-<16hex>` = 35 bytes, well below Linux's 107-byte `sun_path` limit, fixing the 108-byte `AF_UNIX path too long` bug found in `src/Desktop/Program.cs:110` while keeping an explicit legacy-Windows helper for `Start-Harness.ps1` parity).
   - Update `src/Desktop/M4/Host/M4Bridge.cs` to wrap `CoreWebView2` in a 30-line `WebView2Transport : IM4WebViewTransport` delegating to `M4BridgeCore` so Windows `Desktop.csproj` still compiles cleanly with 0 warnings on Linux (`EnableWindowsTargeting`).
2. **Build thin `net9.0` loopback host (`src/LinuxHost/`):**
   - Create `src/LinuxHost/LinuxHost.csproj` targeting `net9.0` referencing `src/M4Bridge` and `src/Infrastructure`, plus `src/LinuxHost/README.md`.
   - Implement `LoopbackWebHost.cs` using `HttpListener` or `System.Net.Sockets.TcpListener` + `System.Net.WebSockets` (zero external NuGet packages — keeps locked restore trivial!):
     - Binds strictly to `127.0.0.1` on an ephemeral port (`0`), prints `READY url=http://127.0.0.1:<port>/ token=<32-byte-hex>` to stdout.
     - Serves static files strictly from the resolved `integrations/t3/desktop-ui/` directory (rejecting `..` and symlinks).
     - Serves `/__m4_shim.js` (injected into `index.html` response on the fly via a single `<script src="/__m4_shim.js"></script>` before `js/main.js`, leaving `desktop-ui` files untouched on disk).
     - `/__m4_shim.js` opens `ws://127.0.0.1:<port>/__m4_ws?token=<token>`, installs `window.chrome = { ...(window.chrome || {}), webview: { postMessage(msg), addEventListener("message", fn), removeEventListener("message", fn) } }`, queues outgoing messages until WebSocket `open`, and dispatches incoming JSON frames as `MessageEvent("message", { data })`.
     - Validates the per-session bearer token + `Origin: http://127.0.0.1:<port>` on WebSocket upgrade before attaching `M4BridgeCore` to the WebSocket transport.
   - Support CLI switches: `--pipe <name> --ui-dir <path> [--demo] [--smoke-handshake]`.
3. **Add headless E2E Linux journey test (`tests/m4/linux-host/linux-bridge-journey.test.mjs`):**
   - Spawn the real compiled `.NET 9` `Coordinator` (`serve <temp-state-dir> <linux-safe-pipe>`) and wait for `/status` readiness.
   - Spawn `LinuxHost` pointed at that pipe and `integrations/t3/desktop-ui`.
   - Launch headless Chromium via existing `integrations/t3/desktop-ui/tests/harness/cdp-harness.mjs` and `C1_BROWSER_PATH`, navigate to the printed `READY` URL (NOT `?demo=1` — real `liveMode === true`!).
   - Drive the real UI controls through the full review journey:
     1. Verify `hello-ack` succeeds with `echoMode === "coordinator"`.
     2. Create a new thread (`thread.create`), submit a prompt (`turn.send`), observe streaming chunks from `M4LocalTurnProvider` (`turn.poll`), and assert the thread moves `Working` → `Needs attention` (`Ready for review`).
     3. Click **Mark reviewed & settle** (`review.settle`) and assert the thread moves to `Settled` and persists across a full page reload (`location.reload()`).
     4. Click **Undo** (`review.undo`) and assert the thread returns to `Needs attention` with the same completion ID.
     5. Assert zero console errors and zero uncaught page exceptions; terminate `LinuxHost` and `Coordinator` cleanly and verify zero leftover temp dirs or `/tmp/CoreFxPipe_*` sockets.

## Verification command (must fail on negative controls)

```bash
# 1. Existing 928 Linux contract checks still pass with 0 warnings/errors
PATH="$HOME/.dotnet:$PATH" bash eng/verify-linux.sh

# 2. Run the new headless Linux E2E journey against real Coordinator
PATH="$HOME/.dotnet:$PATH" \
C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome \
C1_BROWSER_NO_SANDBOX=1 \
node --test tests/m4/linux-host/linux-bridge-journey.test.mjs

# 3. Negative control: point LinuxHost at a dead pipe and assert liveMode reports gatewayUnavailable (must fail if test is run with broken pipe)
```

## What this plan does not prove

- Does not prove native Linux window chrome, system tray (`StatusNotifierItem`), close-to-tray, native file dialog, or desktop autostart (covered by `LX-03`).
- Does not prove live external LLM provider credentials or `/execute-plan` on Linux (covered by `LX-02`).
- Does not prove the 8 retained M3 utility views (`Planning`, `Usage`, `Sessions`, `Changes`, `Readiness`, `Project/Application models`, `Switch model`, `Assistance`) (covered by `LX-04`).
- Does not prove Windows WebView2 runtime behavior of the refactored `M4Bridge.cs` adapter (`PENDING-WINDOWS`).
