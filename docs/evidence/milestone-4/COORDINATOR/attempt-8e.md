# Attempt 8E · M4-18 / M4-05 · Browser large-text question and picker

At the 200% zoom proxy, the 148-character code identifier wrapped inside the question, “on Balcony Laptop” was visible, and the two actions stacked with 16 CSS px between them. The same completed Region totals thread and Codex picker were captured in explicit light and dark themes, both on toggle and after a fresh document reload. In all four states Escape closed the picker and returned focus to its invoker. The focused composer delivered one local message through one form submit at the reduced height.

## Tested candidate

Branch `work/codex-m4-17`, initially clean at `87aaefd031037b51d28c52d4392c903b6d64e7db` (committed Slice C). The tested working diff had three files. This receipt is the fourth tracked change.

| File under `integrations/t3/desktop-ui/` | Change |
| --- | --- |
| `styles/app.css` | Allow long words in question text to wrap. Stack question actions in the existing narrow layout. Both changes address measured defects below. |
| `js/main.js` | Move model-search focus until after the popover enters the document. Previously the detached input ignored focus. Escape went to the invoker, outside the dialog’s key handler, and the picker stayed open. |
| `tests/viewport-smoke.test.mjs` | Append one test using the existing static server, CDP client, viewport, screenshot and cleanup helpers. The fixture data change is confined to the existing Docs refresh approval’s prompt. |

## Browser setup and geometry

From a clean Chromium profile, before navigation to the shipped fixture UI, CDP applied `Emulation.setDeviceMetricsOverride` with `width=screenWidth=620`, `height=screenHeight=540`, `deviceScaleFactor=2`, `mobile=false`. This halves a 1240 × 1080 reference viewport in both dimensions. `Emulation.setEmulatedMedia` supplied `prefers-reduced-motion=reduce`. The test read back 620 × 540, DPR 2 and a matching media query. With the composer focused, the C1/02 resize technique set both heights to 200 and retained the width and DPR. Browser launch flags were `--no-sandbox --headless=new --disable-gpu --hide-scrollbars --no-first-run --disable-extensions`, with a temporary profile, ephemeral debugging port and `about:blank` initial page.

All table values are CSS px. “Ink” is the union of DOM Range rectangles for the actual text. The test compares those rectangles to their container along both axes, and checks the card, host text and both action boxes against the visible transcript.

| Measurement | Base runtime | Candidate |
| --- | ---: | ---: |
| Question client width / scroll width | 540 / 1290 | 540 / 540 |
| Question client height / scroll height | 73 / 73 | 123 / 123 |
| Code ink right edge / question right edge | 1326.27 / 580 | 577.17 / 580 |
| Code ink height | 16 | 66 |
| Transcript scroll width / viewport width | 1330 / 620 | 620 / 620 |
| Approval then denial, top–bottom | 358–398, 358–398 | 302–342, 358–398 |
| Approval then denial, left edges | 40, 163.45 | 40, 40 |
| Host text, top–bottom | 320–339 | 264–283 |
| Full card, top–bottom (transcript 56–430) | 193–414 | 87–414 |

The completed fixture was `env-studio-7f3a/thread-0101`, completion `comp-root-010`, artifact `verified.csv`. The picker displayed Codex (Studio PC), Codex Standard selected and Codex Mini available. The reload test waited for a new document and fixture boot before reading selection, persisted theme and rendered colors. The result foreground changed from RGB (34, 33, 31) to (240, 239, 237). The picker background changed from (255, 255, 255) to (48, 48, 46). Each color pair persisted across its reload.

At 620 × 200 the focused field occupied x=81–539, y=149–189. Send occupied x=543–587, y=145–189. A CDP pointer click on Send fired the form submit event once, appended exactly “Recheck the regional totals.” to the selected thread’s rendered user messages and cleared the draft.

## Commands and actual output

Run from the assigned Git root unless a scratch directory is shown. Full logs and PNGs are local under `artifacts/m4-attempt-8/e/`. The verbatim runner excerpts below retain the test results and exit status. Scratch copies keep historical tracked C1 captures intact.

```bash
export DOTNET_ROOT=$HOME/dotnet9
export PATH=$HOME/dotnet9:$PATH
export C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome
export C1_BROWSER_NO_SANDBOX=1
ui=integrations/t3/desktop-ui
logs=$PWD/artifacts/m4-attempt-8/e
```

```text
$ git rev-parse --show-toplevel HEAD
/home/dev/projects/frankenstein-codex
87aaefd031037b51d28c52d4392c903b6d64e7db
$ node -v
v26.14.0
$ "$DOTNET_ROOT/dotnet" --version
9.0.300
$ "$C1_BROWSER_PATH" --version
Google Chrome for Testing 158.0.8127.88
$ git diff --binary HEAD -- integrations/t3/desktop-ui | sha256sum
e7e4c1eeeedfcca601783a9b01ba1760f4d2d0089a5f44fe6a8e5d09e55eb6be  -
```

These identity and digest commands exited 0.

### Focused journey · exit 0

```bash
node --test --test-name-pattern='M4 large-text question and picker' "$ui/tests/viewport-smoke.test.mjs"
```

```text
Question geometry {"question":"The billing report contains a new reconciliation rule. May I apply billingRegionalCurrencyReconciliationbillingRegionalCurrencyReconciliationbillingRegionalCurrencyReconciliationbillingRegionalCurrencyReconciliation to every region before writing the final report for review?","code":"billingRegionalCurrencyReconciliationbillingRegionalCurrencyReconciliationbillingRegionalCurrencyReconciliationbillingRegionalCurrencyReconciliation","host":"on Balcony Laptop","card":{"x":24,"y":87,"width":572,"height":327,"top":87,"right":596,"bottom":414,"left":24},"prompt":{"x":40,"y":135,"width":540,"height":123,"top":135,"right":580,"bottom":258,"left":40},"ink":{"x":40,"y":137,"width":537.171875,"height":118,"top":137,"right":577.171875,"bottom":255,"left":40},"codeInk":{"x":40,"y":164,"width":537.171875,"height":66,"top":164,"right":577.171875,"bottom":230,"left":40},"hostInk":{"x":40,"y":264,"width":148.625,"height":19,"top":264,"right":188.625,"bottom":283,"left":40},"transcript":{"x":0,"y":56,"width":620,"height":374,"top":56,"right":620,"bottom":430,"left":0},"actions":[{"x":40,"y":302,"width":540,"height":40,"top":302,"right":580,"bottom":342,"left":40},{"x":40,"y":358,"width":540,"height":40,"top":358,"right":580,"bottom":398,"left":40}],"clientWidth":540,"scrollWidth":540,"clientHeight":123,"scrollHeight":123,"transcriptWidth":620,"pageWidth":620}
light toggle {"review":{"theme":"light","saved":"light","key":"env-studio-7f3a/thread-0101","completion":"comp-root-010","title":"Region totals","heading":"The export is ready.","artifact":"verified.csv12.4 KB · 342 rows","box":{"x":24,"y":200,"width":572,"height":188,"top":200,"right":596,"bottom":388,"left":24},"transcript":{"x":0,"y":56,"width":620,"height":348,"top":56,"right":620,"bottom":404,"left":0},"paint":"rgb(34, 33, 31)"},"picker":{"title":"Models · Codex (Studio PC)","options":[["Codex Standardcodex-standard","true"],["Codex Minicodex-mini","false"]],"box":{"x":238.03125,"y":50.5,"width":320,"height":208,"top":50.5,"right":558.03125,"bottom":258.5,"left":238.03125},"paint":"rgb(255, 255, 255)","searchFocused":true}}
Escape {"open":false,"focus":"model-picker"}
light reload {"review":{"theme":"light","saved":"light","key":"env-studio-7f3a/thread-0101","completion":"comp-root-010","title":"Region totals","heading":"The export is ready.","artifact":"verified.csv12.4 KB · 342 rows","box":{"x":24,"y":200,"width":572,"height":188,"top":200,"right":596,"bottom":388,"left":24},"transcript":{"x":0,"y":56,"width":620,"height":348,"top":56,"right":620,"bottom":404,"left":0},"paint":"rgb(34, 33, 31)"},"picker":{"title":"Models · Codex (Studio PC)","options":[["Codex Standardcodex-standard","true"],["Codex Minicodex-mini","false"]],"box":{"x":238.03125,"y":50.5,"width":320,"height":208,"top":50.5,"right":558.03125,"bottom":258.5,"left":238.03125},"paint":"rgb(255, 255, 255)","searchFocused":true}}
Escape {"open":false,"focus":"model-picker"}
dark toggle {"review":{"theme":"dark","saved":"dark","key":"env-studio-7f3a/thread-0101","completion":"comp-root-010","title":"Region totals","heading":"The export is ready.","artifact":"verified.csv12.4 KB · 342 rows","box":{"x":24,"y":200,"width":572,"height":188,"top":200,"right":596,"bottom":388,"left":24},"transcript":{"x":0,"y":56,"width":620,"height":348,"top":56,"right":620,"bottom":404,"left":0},"paint":"rgb(240, 239, 237)"},"picker":{"title":"Models · Codex (Studio PC)","options":[["Codex Standardcodex-standard","true"],["Codex Minicodex-mini","false"]],"box":{"x":238.03125,"y":50.5,"width":320,"height":208,"top":50.5,"right":558.03125,"bottom":258.5,"left":238.03125},"paint":"rgb(48, 48, 46)","searchFocused":true}}
Escape {"open":false,"focus":"model-picker"}
dark reload {"review":{"theme":"dark","saved":"dark","key":"env-studio-7f3a/thread-0101","completion":"comp-root-010","title":"Region totals","heading":"The export is ready.","artifact":"verified.csv12.4 KB · 342 rows","box":{"x":24,"y":200,"width":572,"height":188,"top":200,"right":596,"bottom":388,"left":24},"transcript":{"x":0,"y":56,"width":620,"height":348,"top":56,"right":620,"bottom":404,"left":0},"paint":"rgb(240, 239, 237)"},"picker":{"title":"Models · Codex (Studio PC)","options":[["Codex Standardcodex-standard","true"],["Codex Minicodex-mini","false"]],"box":{"x":238.03125,"y":50.5,"width":320,"height":208,"top":50.5,"right":558.03125,"bottom":258.5,"left":238.03125},"paint":"rgb(48, 48, 46)","searchFocused":true}}
Escape {"open":false,"focus":"model-picker"}
Focused composer {"viewport":{"width":620,"height":200,"devicePixelRatio":2},"input":{"x":81,"y":149,"width":458,"height":40,"top":149,"right":539,"bottom":189},"send":{"disabled":false,"rect":{"x":543,"y":145,"width":44,"height":44,"top":145,"right":587,"bottom":189}}}
Submit {"before":["Group the billing totals by region and verify the sums before writing the file."],"after":["Group the billing totals by region and verify the sums before writing the file.","Recheck the regional totals."],"sent":[1,"env-studio-7f3a/thread-0101",""]}
✔ M4 large-text question and picker (1362.120432ms)
ℹ tests 1
ℹ suites 0
ℹ pass 1
ℹ fail 0
ℹ cancelled 0
ℹ skipped 0
ℹ todo 0
ℹ duration_ms 1426.125996
```

### Viewport and theme regressions · exit 0

```bash
mkdir -p "$logs/regression/integrations/t3"
cp -a "$ui" "$logs/regression/$ui"
(cd "$logs/regression" && node --test --test-concurrency=1 "$ui/tests/viewport-smoke.test.mjs" "$ui/tests/theme-contract.test.mjs")
```

```text
✔ C1 themes repaint independently and keep body text readable (1127.620197ms)
✔ C1 narrow composer preserves recipient, offline status, draft, retry, and send target (699.173669ms)
✔ M4-14 sidebar execution details (2875.285497ms)
✔ M4 interleaved review and decision (521.200612ms)
✔ M4 settled review recovery (495.044272ms)
✔ M4 streaming reading position (1140.150308ms)
✔ M4 large-text question and picker (1305.764751ms)
ℹ tests 7
ℹ suites 0
ℹ pass 7
ℹ fail 0
ℹ cancelled 0
ℹ skipped 0
ℹ todo 0
ℹ duration_ms 8320.232098
```

### Accessibility · exit 0

```bash
node integrations/t3/accessibility/tests/run-tests.mjs
```

```text
37 passed, 0 failed
```

### Baseline reproductions and scratch controls

Each invocation used the final test and an independent UI copy. The first two replay the defects with the base runtime and with the CSS fix alone. Each of the last three changes one behavior in the complete candidate. The original, pre-fix question screenshot is `$logs/before-question.png`.

**base · exit 1**

```bash
mkdir -p "$logs/base/integrations/t3"
cp -a "$ui" "$logs/base/$ui"
git show "87aaefd:$ui/js/main.js" > "$logs/base/$ui/js/main.js"
git show "87aaefd:$ui/styles/app.css" > "$logs/base/$ui/styles/app.css"
(cd "$logs/base" && node --test --test-name-pattern='M4 large-text question and picker' "$ui/tests/viewport-smoke.test.mjs")
```

```text
ℹ pass 0
ℹ fail 1
  AssertionError [ERR_ASSERTION]: full readable geometry of question and code
```

**css-only · exit 1**

```bash
mkdir -p "$logs/css-only/integrations/t3"
cp -a "$ui" "$logs/css-only/$ui"
git show "87aaefd:$ui/js/main.js" > "$logs/css-only/$ui/js/main.js"
(cd "$logs/css-only" && node --test --test-name-pattern='M4 large-text question and picker' "$ui/tests/viewport-smoke.test.mjs")
```

```text
Escape {"open":true,"focus":"model-picker"}
ℹ pass 0
ℹ fail 1
  AssertionError [ERR_ASSERTION]: Escape dismisses the model picker
```

**row · exit 1**

```bash
mkdir -p "$logs/row/integrations/t3"
cp -a "$ui" "$logs/row/$ui"
echo '.question-actions { flex-flow: row nowrap; }' >> "$logs/row/$ui/styles/app.css"
(cd "$logs/row" && node --test --test-name-pattern='M4 large-text question and picker' "$ui/tests/viewport-smoke.test.mjs")
```

```text
ℹ pass 0
ℹ fail 1
  AssertionError [ERR_ASSERTION]: question actions stack vertically
```

**clip · exit 1**

```bash
mkdir -p "$logs/clip/integrations/t3"
cp -a "$ui" "$logs/clip/$ui"
echo '.question-text { height: 48px; overflow: hidden; }' >> "$logs/clip/$ui/styles/app.css"
(cd "$logs/clip" && node --test --test-name-pattern='M4 large-text question and picker' "$ui/tests/viewport-smoke.test.mjs")
```

```text
ℹ pass 0
ℹ fail 1
  AssertionError [ERR_ASSERTION]: full readable geometry of question and code
```

**focus · exit 1**

```bash
mkdir -p "$logs/focus/integrations/t3"
cp -a "$ui" "$logs/focus/$ui"
sed -i '/^    popoverReturnFocus\.focus();$/d' "$logs/focus/$ui/js/main.js"
(cd "$logs/focus" && node --test --test-name-pattern='M4 large-text question and picker' "$ui/tests/viewport-smoke.test.mjs")
```

```text
Escape {"open":false,"focus":""}
ℹ pass 0
ℹ fail 1
  AssertionError [ERR_ASSERTION]: Escape returns active element to picker invoker
```

During test development, the first CSS-only run also exposed an incorrect expectation for the artifact pill (its text includes size and row count). Other preliminary test iterations used a synthetic Enter that did not activate the chip, sampled the result block’s transparent background, and looked for a `left` property on the C1/02 helper’s `x`-based rectangles. Those iterations exited 1. The final test uses a hit-tested pointer click, result text color and the reported x coordinate. The two baseline replays above isolate the product failures with the final instrumentation.

### Solution build · exit 0

```bash
dotnet build Harness.sln
```

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)

Time Elapsed 00:00:07.94
```

### Linux contract suites and package guards · exit 0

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

### Common desktop regression with focus-colors · exit 0

```bash
(cd "$logs/regression" && node --test --test-concurrency=1 "$ui"/tests/{viewport-smoke,theme-contract,focus-colors}.test.mjs)
```

```text
✔ keyboard focus indicators cover native and ARIA controls (6.087904ms)
✔ Windows forced colors keep focus, fields, buttons, and disabled controls distinguishable (0.587984ms)
✔ C1 themes repaint independently and keep body text readable (1033.253599ms)
✔ C1 narrow composer preserves recipient, offline status, draft, retry, and send target (735.804089ms)
✔ M4-14 sidebar execution details (3042.307847ms)
✔ M4 interleaved review and decision (749.124378ms)
✔ M4 settled review recovery (569.433558ms)
✔ M4 streaming reading position (1239.654081ms)
✔ M4 large-text question and picker (1436.136007ms)
ℹ tests 9
ℹ suites 0
ℹ pass 9
ℹ fail 0
ℹ cancelled 0
ℹ skipped 0
ℹ todo 0
ℹ duration_ms 8977.814046
```

## Capture inventory

The focused run produced ten PNGs. The four thread/picker pairs are 1240 × 1080 raster px. The two picker captures within each theme are byte-identical across reload. The thread captures also show the different focus destination after reload. The question and focused-composer captures are 1240 × 1080 and 1240 × 400 respectively. The local contact sheet (local artifact path: `../../../../artifacts/m4-attempt-8/e/contact-sheet.jpg`) includes the before/after question and all eight theme captures. A fresh checkout regenerates the candidate PNGs with the focused command.

```bash
(cd "$logs" && sha256sum before-question.png captures/*.png)
```

```text
da440a8e41aadfdba3655d1dcaec100a5a9bb136dc85aab67843bb55ec24d1a4  before-question.png
44e0eafe23d4c64db8fca4534e79a61e68b4914796ac5bc7614672ad678ed056  captures/dark-reload-picker.png
e9bdd2fcfb06cdc6787d09742693a52ce52d37216e8cb7a00e64ac19b11ca9bd  captures/dark-reload-thread.png
44e0eafe23d4c64db8fca4534e79a61e68b4914796ac5bc7614672ad678ed056  captures/dark-toggle-picker.png
7aff141365f8cb6cf5ea10a2c3bac9af27d1361002648194a19d8af6016e7ed9  captures/dark-toggle-thread.png
5eb0c11b035c4c5d2be2f570c90ddb9e72295ad18d9cb0704bf155d6cfbc3363  captures/focused-composer.png
561015a7632dd46d4af5bf4852ca1e477c06db2424c745b75329ab7c576f7584  captures/light-reload-picker.png
948630f2309599071834b6ae1ed8c7db16e6b22049436f52724e0681a4c16a40  captures/light-reload-thread.png
561015a7632dd46d4af5bf4852ca1e477c06db2424c745b75329ab7c576f7584  captures/light-toggle-picker.png
dfc2e5ac761c0d35853fb158790b617c4b7724438f95af22a434cc21f13408c5  captures/light-toggle-thread.png
0efbd2ec496ecf2ce67beb82206a20879a37c7d155392d93d73bf1a2a489808c  captures/question.png
```

## Evidence boundary and next slice

**PENDING-WINDOWS / blocked** — packaged Windows visuals and paired screenshots, Windows display scaling, physical keyboard input and OS high contrast require an interactive Windows package session. **Blocked on Android device evidence** — Android 200% text scaling, native keyboard/IME, phone picker, TalkBack and Android Back require the signed companion on a device. M4-18 and M4-05 remain partial. The browser evidence covers fixture rendering, simulated input, a document reload and local form handling.

The coordinator can replay E from this branch, review the pairs and integrate the candidate. Next in the plan is F, the two-native-session Codex continuity probe. Reconcile its [existing receipt](attempt-8f.md) before scheduling a live retry on a host that supports app-server startup. After integration, G requires the updated clean source for its archive check. The [earlier G package](attempt-8g.md) predates this candidate.
