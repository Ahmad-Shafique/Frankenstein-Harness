# Linux bridge journey

This test starts the actual `Coordinator` and the `LinuxHost`, uses the Coordinator's Linux named-pipe Unix socket, then drives the unmodified desktop UI in headless Chromium through the CDP helper at `integrations/t3/desktop-ui/tests/harness/cdp-harness.mjs`.

From the repository root:

Set `C1_BROWSER_PATH` to an installed Chromium or Chrome executable before running.

```bash
PATH="$HOME/.dotnet:$PATH" \
C1_BROWSER_PATH="$C1_BROWSER_PATH" \
C1_BROWSER_NO_SANDBOX=1 \
node --test tests/m4/linux-host/
```

The test waits for `/status` over the Coordinator socket, verifies the served `main.js` and local gateway client are byte-for-byte equal to disk, and checks the injected shim is only in the response. It exercises `thread.create`, `turn.send`, nonterminal `turn.poll` deltas, Needs attention, `review.settle`, reload persistence, and `review.undo`, while capturing browser console errors and uncaught exceptions. Owned browser, host, Coordinator, profile, state directory and socket are cleaned up in the test after-hook. Socket cleanup checks both `/tmp` and the effective temp directory because .NET uses `TMPDIR` when present.

The deliberate negative control points LinuxHost at a dead pipe while still starting the real Coordinator. The unchanged assertion requires `hello-ack.echoMode === "coordinator"`; it must fail with the observed `local-binding` mode:

```bash
PATH="$HOME/.dotnet:$PATH" \
C1_BROWSER_PATH="$C1_BROWSER_PATH" \
C1_BROWSER_NO_SANDBOX=1 \
LX01_NEGATIVE_CONTROL=dead-pipe \
node --test tests/m4/linux-host/
```

`PLAN.md` says to reload a settled thread and then click its Undo control. The current unmodified UI does not restore the transient Undo chip after reload. To keep the page sources unchanged, this test verifies Thread A's settled state and completion ID across reload, then uses a second live thread to click the visible Undo chip and prove it preserves that thread's completion ID. The same-thread reload-then-Undo interaction remains unavailable until the UI exposes a persistent Undo affordance.
