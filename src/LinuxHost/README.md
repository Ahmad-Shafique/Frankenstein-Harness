# LinuxHost

`LinuxHost` serves `integrations/t3/desktop-ui/` from a loopback-only `127.0.0.1` listener and adapts the unmodified page's `window.chrome.webview` protocol to the Coordinator's named pipe. It targets `net9.0` and uses only the .NET runtime; there are no NuGet or OS package additions.

Run from the repository root:

```bash
dotnet run --project src/LinuxHost/LinuxHost.csproj -- \
  --pipe fh-<16-hex> --ui-dir integrations/t3/desktop-ui
```

The host prints `READY url=http://127.0.0.1:<port>/ token=<64-hex>`. The random per-host token is inserted into `/__m4_shim.js` and required at `/__m4_ws`; WebSocket upgrades also require the exact loopback `Origin`. The shim is injected immediately before `js/main.js` in the served HTML response. It queues outgoing messages until the socket opens and sends parsed incoming JSON to the page's message listeners.

The server rejects traversal paths and symbolic links, binds only to IPv4 loopback, and serves no files outside the resolved UI directory. `--demo` adds `?demo=1` to the ready URL. `--smoke-handshake` prints a one-line result and exits after the page completes its `hello` exchange.

The smoke browser journey and its dead-pipe negative control are in [`tests/m4/linux-host/README.md`](../../tests/m4/linux-host/README.md).
