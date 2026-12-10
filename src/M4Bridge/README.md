# M4Bridge

`Harness.M4Bridge` contains the platform-neutral M4 WebView message protocol engine. It owns message validation, session fencing, local Coordinator requests, acknowledgements, theme parsing, and the in-memory binding summary. Hosts implement `IM4WebViewTransport` and supply the exact allowed HTTP(S) origins.

The Windows WebView2 adapter allows `https://m4host.local/`. The Linux loopback host allows only its own `http://127.0.0.1:<port>/` origin. The engine is `net9.0`, references only `Core` and `Infrastructure`, and adds no NuGet packages.

`PipeNaming.ComputeLinuxSafeName(path)` hashes the full normalized Linux path and returns `fh-` plus 16 lowercase hex digits. On a default Linux temp directory .NET maps that pipe to `/tmp/CoreFxPipe_<name>`, a 35-byte path for this format. The actual directory follows `Path.GetTempPath()` (and therefore `TMPDIR` when set); `GetLinuxSocketPath` reports the effective path. `ComputeLegacyWindowsName(path)` preserves the existing uppercase, full SHA-256 Windows pipe name.

To replace a host, implement `IM4WebViewTransport`, create `M4BridgeCore` with its allowed origin list and pipe name, then attach the transport. `Restart()` resets the bridge session and asks the current transport to reload.
