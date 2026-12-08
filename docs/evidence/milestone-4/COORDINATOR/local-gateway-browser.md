# Local gateway browser regression

**Date:** 8 December 2026 · **HEAD:** `f4705e995e995c4f4d0293f9f80197dbd11cd766` · **Worktree:** dirty before and after; pre-existing edits preserved; browser test and this receipt are uncommitted.

## Assertion and diagnosis

`m4.list` returns the typed reply envelope with `success`, `status`, `host`, `route` and `sidebar`. `sidebar` contains `needsAttention`, `working` and `settled` arrays of thread rows. The UI applies `host` and `route`, then creates rows only from those arrays. A row receives `hostLabel` and `isCurrentDevice`; the visible device name and “This device” badge appear in its hover/focus card. An empty sidebar has no row to focus and cannot render that card.

The browser test now returns a separate existing local question in `needsAttention`, acknowledges its `thread.get` snapshot, asserts the row's stored host metadata, focuses the row and retains the visible “This device” assertion. The created thread remains separate. The original file-read ordering, `window.chrome.webview` definition and `thread.list` acknowledgement ordering remain in place. Two page-evaluation key comparisons now embed the Node-side keys as JSON literals.

## Verification

| Command | Exit | Result |
|---|---:|---|
| `node --check integrations/t3/desktop-ui/tests/local-gateway.test.mjs` | 0 | Syntax check passed. |
| `C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome C1_BROWSER_NO_SANDBOX=1 node --test integrations/t3/desktop-ui/tests/local-gateway.test.mjs` | 1 | Runner could not start the test. Direct invocation confirms `listen EPERM: operation not permitted 127.0.0.1`; browser assertions did not run. |
| `C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome C1_BROWSER_NO_SANDBOX=1 node integrations/t3/desktop-ui/tests/local-gateway.test.mjs` | 1 | Same loopback bind denial before browser startup. |
| `REPO="$PWD" bash eng/verify-linux.sh` | 1 | Build and package guards passed. Contract suites: 502/502, 55/55, 34/34, 75/75. Default suite stopped at 109 checks with exit 1 because `FixtureServer` hit `System.Net.Sockets.SocketException (13): Permission denied` creating its named pipe. |
| `/home/dev/.dotnet/dotnet run --project tests/ContractTests --no-build -p:EnableWindowsTargeting=true` | 1 | Raw output confirms the named-pipe bind denial in `FixtureServer.RunAsync`. |

## Limit and next blocker

The browser fix is statically checked but is not runtime-green in this socket-restricted shell. The Linux gate did not reach the requested 230 default checks; its other suite counts match 502/55/34/75. Rerun the browser command and `REPO="$PWD" bash eng/verify-linux.sh` on a runner that permits loopback and named-pipe sockets. No commit was made.
