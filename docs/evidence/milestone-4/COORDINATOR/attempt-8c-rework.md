# M4-17 · Desktop streaming reading position

**Base product code already satisfies the exercised journey.** This slice adds a browser characterization with three independently failing controls. No runtime fix was needed.

On Linux Chromium at 1240 × 860, the reader started 2,054 CSS px from the tail. The child event appended one rendered item and produced zero live-region messages. Billing line 13 remained at scrollTop 640, with its top 16 px above the transcript edge, through the append, the visible disconnect banner and Retry. Jump reached exactly 0 px from the tail, hid the button and focused the appended child note. The root and its acknowledged duplicate produced one “Billing CSV export is ready for review.” mutation. The other Studio host's thread with the same local ID retained its own saved offset of 320 and reopened on Office line 5.

## Candidate

- Branch `work/codex-m4-17`, base `23d9a072e07de31d3ff7cc788ce3f654c5b55f23`, initially clean. The test ran against this base with only `integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs` modified. The second tracked file is this receipt, written after the checks.
- `git diff main...lane-m4-C -- integrations/t3/desktop-ui` exited 0 with empty output. The [coordinator rejection](attempt-8c-8d.md) records the uncommitted lane hunk and collapsed Working group. The test opens the group through its header and requires visible controls. Missing controls throw.
- The focused run serves the desktop UI from this checkout without transforming its JavaScript. Only transcript seed data and a DOM mutation observer are installed by the test. The child, disconnect, Retry, Jump, root and duplicate use the page controls. Observations follow the announcer timer, and the test checks persisted offsets against the measured DOM positions.

Commands below ran from the assigned Git root unless a scratch working directory is shown. Output blocks contain actual output. For verbose suites, the blocks contain the runner's result lines; complete local logs are under `artifacts/m4-attempt-8/c-rework/`. Each exit is for the check itself.

```bash
export DOTNET_ROOT=$HOME/dotnet9
export PATH=$HOME/dotnet9:$PATH
export C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome
export C1_BROWSER_NO_SANDBOX=1
ui=integrations/t3/desktop-ui
logs=$PWD/artifacts/m4-attempt-8/c-rework
```

```text
$ git rev-parse --show-toplevel HEAD
/home/dev/projects/frankenstein-codex
23d9a072e07de31d3ff7cc788ce3f654c5b55f23
$ node -v
v26.14.0
$ /home/dev/dotnet9/dotnet --version
9.0.300
$ /home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome --version
Google Chrome for Testing 158.0.8127.88
$ git diff --binary HEAD -- integrations/t3/desktop-ui | sha256sum
3999da275a575377df45db57fc689272c67c892e8e1737b2196671cecf938c70  -
```

These commands exited 0. `git diff --exit-code HEAD -- integrations/t3/desktop-ui/js/main.js integrations/t3/desktop-ui/js/announce.js` and `git diff --check` both exited 0 with empty output.

## Browser and accessibility checks

**Focused characterization, exit 0.** Full output from `focused.log`.

```bash
node --test --test-name-pattern='M4 streaming reading position' "$ui/tests/viewport-smoke.test.mjs"
```

```text
{"stage":"peer scrolled","selected":"env-studio-b1e4/thread-0001","lifecycle":"working","root":null,"top":320,"tail":2412,"anchor":"Office line 5","inset":-8,"items":82,"last":"Office line 80","jumpVisible":true,"lastFocused":false,"retryVisible":true,"announcements":[]}
{"stage":"reader scrolled","selected":"env-studio-7f3a/thread-0001","lifecycle":"working","root":null,"top":640,"tail":2054,"anchor":"Billing line 13","inset":-16,"items":82,"last":"Billing line 80","jumpVisible":true,"lastFocused":false,"retryVisible":false,"announcements":[]}
{"stage":"child update","selected":"env-studio-7f3a/thread-0001","lifecycle":"working","root":null,"top":640,"tail":2126,"anchor":"Billing line 13","inset":-16,"items":83,"last":"Child task finished: column mapping verified. The run continues.","jumpVisible":true,"lastFocused":false,"retryVisible":false,"announcements":[]}
{"stage":"disconnect","selected":"env-studio-7f3a/thread-0001","lifecycle":"working","root":null,"top":640,"tail":2156,"anchor":"Billing line 13","inset":-16,"items":83,"last":"Child task finished: column mapping verified. The run continues.","jumpVisible":true,"lastFocused":false,"retryVisible":true,"announcements":["Connection lost. Showing the last confirmed state."]}
{"stage":"Retry","selected":"env-studio-7f3a/thread-0001","lifecycle":"working","root":null,"top":640,"tail":2126,"anchor":"Billing line 13","inset":-16,"items":83,"last":"Child task finished: column mapping verified. The run continues.","jumpVisible":true,"lastFocused":false,"retryVisible":false,"announcements":["Connection lost. Showing the last confirmed state."]}
{"stage":"Jump to latest","selected":"env-studio-7f3a/thread-0001","lifecycle":"working","root":null,"top":2766,"tail":0,"anchor":"Billing line 66","inset":-22,"items":83,"last":"Child task finished: column mapping verified. The run continues.","jumpVisible":false,"lastFocused":true,"retryVisible":false,"announcements":["Connection lost. Showing the last confirmed state."]}
{"stage":"root completion","selected":"env-studio-7f3a/thread-0001","lifecycle":"attention","root":"comp-root-010","top":2766,"tail":160,"anchor":"Billing line 66","inset":-22,"items":84,"last":"The export is ready.Implemented region-grouped billing totals.verified.csv12.4 KB · 342 rowsMark reviewed & settleRequest changes","jumpVisible":false,"lastFocused":false,"retryVisible":false,"announcements":["Connection lost. Showing the last confirmed state.","Billing CSV export is ready for review."]}
{"stage":"duplicate completion","selected":"env-studio-7f3a/thread-0001","lifecycle":"attention","root":"comp-root-010","top":2766,"tail":160,"anchor":"Billing line 66","inset":-22,"items":84,"last":"The export is ready.Implemented region-grouped billing totals.verified.csv12.4 KB · 342 rowsMark reviewed & settleRequest changes","jumpVisible":false,"lastFocused":false,"retryVisible":false,"announcements":["Connection lost. Showing the last confirmed state.","Billing CSV export is ready for review."]}
{"stage":"peer restored","selected":"env-studio-b1e4/thread-0001","lifecycle":"working","root":null,"top":320,"tail":2412,"anchor":"Office line 5","inset":-8,"items":82,"last":"Office line 80","jumpVisible":true,"lastFocused":false,"retryVisible":true,"announcements":["Connection lost. Showing the last confirmed state.","Billing CSV export is ready for review."]}
✔ M4 streaming reading position (1155.856108ms)
ℹ tests 1
ℹ suites 0
ℹ pass 1
ℹ fail 0
ℹ cancelled 0
ℹ skipped 0
ℹ todo 0
ℹ duration_ms 1219.065702
```

**Whole viewport file, exit 0.** The full-file runner writes screenshots. The copy below retained the UI's relative paths and kept those writes under this worktree's ignored artifacts. Output excerpt from `viewport.log`.

```bash
mkdir -p "$logs/regression/integrations/t3"
cp -a "$ui" "$logs/regression/$ui"
(cd "$logs/regression" && node --test "$ui/tests/viewport-smoke.test.mjs")
```

```text
✔ C1 narrow composer preserves recipient, offline status, draft, retry, and send target (732.898563ms)
✔ M4-14 sidebar execution details (2883.140158ms)
✔ M4 interleaved review and decision (531.311339ms)
✔ M4 settled review recovery (485.121706ms)
✔ M4 streaming reading position (1181.797095ms)
ℹ tests 5
ℹ suites 0
ℹ pass 5
ℹ fail 0
ℹ cancelled 0
ℹ skipped 0
ℹ todo 0
ℹ duration_ms 5879.654868
```

**Accessibility, exit 0.** Final output from `accessibility.log`.

```bash
node integrations/t3/accessibility/tests/run-tests.mjs
```

```text
37 passed, 0 failed
```

## Scratch controls

Each run used a separate copy of the same UI and test under `$logs/{tail,focus,duplicate}/$ui`. Only the indicated `js/main.js` hunk was applied to that copy. The first invocation of the scratch preparation script stopped before launching Node with `ValueError: stdout and stderr arguments may not be used with capture_output.` The corrected runner captured combined output and retained Node's exit status. The three browser results below are from that corrected run.

### Scroll to the tail on every render


```diff
--- base/js/main.js
+++ tail/js/main.js
@@ -1547,2 +1547,3 @@
   renderTranscript();
+  els.transcript.scrollTop = els.transcript.scrollHeight;
   if (store.drawerOpen) renderDrawer();
```

```bash
(cd "$logs/tail" && node --test --test-name-pattern='M4 streaming reading position' "$ui/tests/viewport-smoke.test.mjs")
```

**Exit 1.** Runner and assertion excerpts from `tail.log`.

```text
✖ M4 streaming reading position (645.254239ms)
ℹ tests 1
ℹ suites 0
ℹ pass 0
ℹ fail 1
```

```text
  AssertionError [ERR_ASSERTION]: child update: held visible anchor
  + actual - expected

  + 'Billing line 66'
  - 'Billing line 13'
                  ^
```

### Remove Jump’s focus call


```diff
--- base/js/main.js
+++ focus/js/main.js
@@ -877,3 +877,3 @@
   last?.setAttribute("tabindex", "-1");
-  last?.focus({ preventScroll: true });
+
 });
```

```bash
(cd "$logs/focus" && node --test --test-name-pattern='M4 streaming reading position' "$ui/tests/viewport-smoke.test.mjs")
```

**Exit 1.** Runner and assertion excerpts from `focus.log`.

```text
✖ M4 streaming reading position (1029.904994ms)
ℹ tests 1
ℹ suites 0
ℹ pass 0
ℹ fail 1
```

```text
  AssertionError [ERR_ASSERTION]: Jump to latest focuses the last rendered item

  false !== true
```

### Publish the duplicate completion as a fresh live-region message


```diff
--- base/js/main.js
+++ duplicate/js/main.js
@@ -1632,2 +1632,7 @@
       });
+      if (result.duplicate) {
+        const region = document.getElementById("live-region");
+        region.textContent = "";
+        window.setTimeout(() => { region.textContent = thread.title + " is ready for review."; }, 30);
+      }
       toast(result.duplicate ? "Duplicate completion — no second review item" : "Recorded");
```

```bash
(cd "$logs/duplicate" && node --test --test-name-pattern='M4 streaming reading position' "$ui/tests/viewport-smoke.test.mjs")
```

**Exit 1.** Runner and assertion excerpts from `duplicate.log`.

```text
✖ M4 streaming reading position (1132.913081ms)
ℹ tests 1
ℹ suites 0
ℹ pass 0
ℹ fail 1
```

```text
  AssertionError [ERR_ASSERTION]: live-region mutation count for root plus duplicate
  + actual - expected

    [
      'Billing CSV export is ready for review.',
  +   'Billing CSV export is ready for review.'
    ]
```

## Build and regression gates

**Plain solution build, exit 0.** Final output from `build.log`.

```bash
dotnet build Harness.sln
```

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)

Time Elapsed 00:00:04.44
```

**Linux gate, exit 0.** The explicit repository and SDK select this worktree. Full output from `gate.log`.

```bash
REPO="$PWD" DOTNET="$DOTNET_ROOT/dotnet" bash eng/verify-linux.sh
```

```text
PASS default 207 checks (reference 207)
PASS m4-contracts 502 checks (reference 502)
PASS m4-threads 51 checks (reference 51)
PASS m4-reading 34 checks (reference 34)
PASS m4-environments 74 checks (reference 74)
PASS audit-package-drift.sh
PASS audit-desktop-package.sh
SUMMARY build=0 warnings/errors; counts=default=207 m4-contracts=502 m4-threads=51 m4-reading=34 m4-environments=74; default + all M4 contract suites and package guards passed
```

**Serial desktop regressions, exit 0.** Result lines from `browser-regressions.log`. The forced-colors test name refers to a source contract exercised on Linux.

```bash
(cd "$logs/regression" && node --test --test-concurrency=1 "$ui"/tests/{viewport-smoke,theme-contract,focus-colors}.test.mjs)
```

```text
✔ keyboard focus indicators cover native and ARIA controls (5.773862ms)
✔ Windows forced colors keep focus, fields, buttons, and disabled controls distinguishable (0.792442ms)
✔ C1 themes repaint independently and keep body text readable (1084.154906ms)
✔ C1 narrow composer preserves recipient, offline status, draft, retry, and send target (712.91101ms)
✔ M4-14 sidebar execution details (3046.245068ms)
✔ M4 interleaved review and decision (631.159045ms)
✔ M4 settled review recovery (545.608898ms)
✔ M4 streaming reading position (1300.683176ms)
ℹ tests 8
ℹ suites 0
ℹ pass 8
ℹ fail 0
ℹ cancelled 0
ℹ skipped 0
ℹ todo 0
ℹ duration_ms 7492.835497
```

## Evidence boundary and handoff

The evidence covers desktop browser layout, focus, fixture event handling, local saved offsets and live-region DOM writes. Windows packaged execution remains **PENDING-WINDOWS**. Android, TalkBack speech, native transport reconnection/replay and cross-device read-position convergence are out of scope. M4-17 remains open for integrated device evidence.

Next, the coordinator can replay this characterization and its controls before integration. Slice D was [already accepted](attempt-8c-8d.md). The next open browser slice in the [attempt-8 plan](attempt-8-plan.md) is E, the M4-18/M4-05 large-text question and picker.
