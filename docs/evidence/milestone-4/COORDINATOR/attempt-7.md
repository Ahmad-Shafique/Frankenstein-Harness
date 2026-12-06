# Attempt 7 · M4-14 sidebar execution details

**Linux verification complete.** The coordinator verified the corrected candidate outside the coding sandbox. The full viewport file and theme contract passed, the Linux gate passed, and all three browser mutations were killed by their intended assertions. M4-14 remains Partial because device and packaged-runtime observations are still outstanding.

- **Plan and ownership** · M4-plan-r7, [Attempt 7 plan](attempt-7-plan.md), coordinator-authorized direct execution, one coding slot. The coordinator owns integration. Candidate left uncommitted in the shared checkout.
- **Tested base** · `342093eba5d9a667a1db9d369f9caec62add208c` on `main`, with the pre-existing untracked plan and the two modified UI files. SHA-256 of `git diff --binary` restricted to those UI files for the coordinator-verified candidate is `37213cc7c85b4cedd74c1359d6ae9ade7f034aef0933541525b463c621088646`. The diff and receipt are recoverable from the checkout.
- **Host and runners** · Linux, Node `v26.14.0`, Chrome for Testing `158.0.8127.88`, .NET SDK `9.0.300`. Memory available before the first browser command was 7160 MiB and before the solution gate was 7155 MiB. Runs were serialized, including the two regression files.
- **Candidate** · The existing details button uses a 44×44 CSS pixel target under coarse/no-hover input. Its row reserves 56 px at the inline end. The browser test drives the normal HTML entry point and uses an in-memory rename response in its own loopback server. The shipping JavaScript and fixtures are byte-unchanged.

## Commands and observed results

The coordinator ran the commands below from the Git root outside the coding sandbox, against the corrected candidate at the base above. Browser runs used `C1_BROWSER_PATH=/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome` and `C1_BROWSER_NO_SANDBOX=1`.

| Command | Exit | Key output |
| --- | ---: | --- |
| `node --test integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs` | 0 | 2 passed, 0 failed. C1 narrow composer passed in 717 ms. M4-14 sidebar execution details passed in 2,833 ms. |
| `node --test integrations/t3/desktop-ui/tests/theme-contract.test.mjs` | 0 | 1 passed, 0 failed. |
| `./eng/verify-linux.sh` | 0 | Default 207/207, M4 contracts 502/502, threads 51/51, reading 34/34, environments 74/74. Both package guards passed. |

The table below records earlier coding-sandbox attempts on the initial candidate. The sandbox still cannot bind loopback or launch Chromium. In this table, `$ui` is `integrations/t3/desktop-ui`, `$pattern` is `M4-14 sidebar execution details`, and `$chrome` is `/home/dev/.hermes/tools/chromium-1254/chrome-linux64/chrome`. Browser tests used `C1_BROWSER_PATH=$chrome` and `C1_BROWSER_NO_SANDBOX=1`. The initial and final default focused runs also set `M4_14_EVIDENCE_DIR=$PWD/artifacts/m4-m4-14`. Logs are in that ignored directory. The in-process runs expose the underlying loopback error instead of the default test runner's generic failed-file summary.

| Command | Exit | Key output |
| --- | ---: | --- |
| `git rev-parse --show-toplevel`, `git status --short --branch`, `git worktree list`, `git rev-parse HEAD` | 0 each | One worktree at the expected root and base, with only the plan untracked at entry. |
| `$chrome --version`, `$HOME/.dotnet/dotnet --version`, `node --version` | 0 each | 158.0.8127.88, 9.0.300 and v26.14.0. |
| `free -m` before checkout review, first browser run, Linux gate and regression block | 0 each | Available 7129, 7160, 7155 and 7152 MiB. |
| Before CSS edit, `node --test --test-name-pattern="$pattern" "$ui/tests/viewport-smoke.test.mjs"` | 1 | Generic failed-file summary in `red.log`. |
| `$chrome --headless=new --no-sandbox --disable-gpu --user-data-dir=$(mktemp -d /tmp/m4-14-probe.XXXXXX) --dump-dom about:blank` | 133 | Crashpad `setsockopt: Operation not permitted`. |
| Focused command above requested with escalated shell permissions | No process started | Approval request failed. |
| Direct Chrome probe above, adding `--disable-crashpad-for-testing`, then another probe also adding `--no-zygote --single-process` | 134 each | Chromium `sandbox_host_linux.cc:41`, `shutdown: Operation not permitted` in both runs. |
| Before CSS edit, `node --test --test-isolation=none --test-name-pattern="$pattern" "$ui/tests/viewport-smoke.test.mjs"` | 1 | `listen EPERM: operation not permitted 127.0.0.1` in `red-in-process.log`. No first-tap red assertion observed. |
| `env DOTNET="$HOME/.dotnet/dotnet" bash eng/verify-linux.sh` | 0 | Build 0 warnings/errors. Default 96/96, M4 contracts 502/502, threads 51/51, reading 34/34, environments 74/74, and both package guards passed. 757 contract assertions total. See `linux-gate.log`. |
| `node --test "$ui/tests/focus-colors.test.mjs"` and repeat with `--test-isolation=none` | 0 each | One passing file in default mode, two passing named static checks in `focus-in-process.log`. |
| `node --test --test-concurrency=1 "$scratch/$ui"/tests/{viewport-smoke,theme-contract}.test.mjs` and repeat with `--test-isolation=none` | 1 each | Two failed files, then three named checks with loopback EPERM. The directory was created with `mktemp -d /tmp/m4-14-regression.XXXXXX` and populated with `mkdir -p` and `cp -a`. See `regression*.log`. |
| Candidate focused selector above, default and with `--test-isolation=none` | 1 each | Generic failed-file summary and loopback EPERM respectively. See `candidate*.log`. |
| `node --check "$ui/tests/viewport-smoke.test.mjs"`, `git diff --check`, `git status --short --branch`, `git diff --stat`, `git diff --binary -- "$ui/tests/viewport-smoke.test.mjs" "$ui/styles/app.css" \| sha256sum` | 0 each | Syntax and whitespace checks passed. The UI diff contains 181 additions and 2 deletions. Initial UI patch SHA-256 `dd8b0b151d8096f3afc8a4268bc126e48f5af28b04eb24c88da77ba9ffd1a7d5`. |

## Browser and mutation coverage

| Fixture interaction in the test | Coordinator result |
| --- | --- |
| Hover and focus in Needs attention, Working and Settled | Passed. Eight hover and focus card observations were in the viewport. |
| First tap in all three groups, including the remote duplicate-name row | Passed. Pre-contact geometry and hit-testing held, and the selected chat and open rail were preserved on tap. |
| Renamed remote host and peer after fixture reload | Passed with the in-memory fixture rename. |

The coordinator applied each mutation to a separate throwaway copy of the corrected candidate and ran `node --test --test-name-pattern='M4-14 sidebar execution details' integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs` from that copy. All three reached the intended behavior assertion and were killed.

| Variant | Scratch change | Exit and assertion |
| --- | --- | --- |
| `hide-coarse-button` | Set the coarse-pointer control's display to none. | 1 · `AssertionError: first-tap hit target for env-laptop-2c9d/thread-0001`. The control measured 0×0. |
| `no-duplicate-suffix` | Use `host.friendlyName` without a suffix. | 1 · `AssertionError: hover working env-studio-7f3a/thread-0001: execution device`. |
| `local-id-only` | Reduce the Thread row to `localThreadId`. | 1 · `AssertionError: hover attention env-laptop-2c9d/thread-0001: composite thread identity`. |

## Remaining acceptance evidence

Packaged Windows runtime, real keyboard input, OS high contrast, physical touch, live host rename and enrolled remote identity remain unverified. No phone, push, relay or native credentials were exercised.

## Coordinator verification and test correction

The coordinator ran the focused browser command outside the sandbox. It exited 1 after about 17.2 seconds at `Timed out waiting for open rail`. A separate probe opened the rail with an actual touch tap when touch emulation was active before navigation. This was an intermediate candidate before the input-order correction.

The corrected test starts at `about:blank` and navigates to a distinct URL for each desktop, touch and renamed phase after configuring the input mode and viewport. It waits for the expected URL and the new document's `window.__ch`, then asserts the phase's pointer and hover media queries. The touch phase opens the rail with a CDP touch tap and expands Working and Settled in the fresh document. Pre-contact geometry, hit-testing, focus and selected-chat assertions and the post-tap selection and rail assertions remain in place. The renamed phase disables touch before its fresh desktop navigation and checks the new names through the same card assertions.

Corrected UI patch SHA-256 from the same diff command: `b8b9a732aa4a6c2e943ddc5f62c76a79d1e56cb6ce8534a0ff019ffd7d2531ac`. On this revision, `node --check integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs`, `node --test --test-isolation=none integrations/t3/desktop-ui/tests/focus-colors.test.mjs` and `git diff --check` exited 0. Both static focus checks passed.

## Headless input capability correction

The coordinator's next focused run exited 1 in 348 ms. Its fine-pointer media assertion failed before the hover journey. The coordinator measured `(pointer: coarse)` as false with desktop metrics and again after disabling touch. With touch enabled, coarse and no-hover both matched. Fine pointer and hover capability never matched.

Desktop and renamed navigation now assert only that coarse input is false. Desktop mouse movement, pointer-out and focus/blur continue to exercise card behavior directly. Touch still asserts coarse/no-hover after navigating with emulation enabled and retains every first-contact and selection assertion. No product file changed in this correction.

`node --check integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs` and `git diff --check` exited 0. The intermediate UI patch SHA-256 is `59af3d77bad8eedade80d73bc4ee9859a0a299c8a355560aff477e87eca319a2`. The final candidate also shares a bounded Chromium teardown across both viewport tests, waits for browser exit before profile removal, and reports a leftover profile as a warning.
