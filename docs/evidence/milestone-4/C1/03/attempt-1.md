# C1 / 03 — packaged desktop UI access diagnosis

**Plan:** M4-plan-r7 · **Mode:** local Codex executor · **Claim base:** `b8172d4ebce9239cf217e6f8416ab385f6337b0c` · **M4/1:** `ab5716fd`
**Candidate source:** `d308465dedc5c896e2bd9fc18f655e8399afb66b` · **Worker branch:** `m4/C1-03`
**Result:** blocked handback. No desktop UI source change was made because this attempt could not expose the packaged window.

## Package identity

The read-only candidate manifest identifies a clean `eng/verify.ps1 -Scope Package` run at source `d308465dedc5c896e2bd9fc18f655e8399afb66b`, with `status: passed` and `acceptance: automated evidence only`. The ZIP SHA-256 in the manifest matches a fresh `Get-FileHash` result:

`8BC96C69F6D1B8EDDDE37351270549ADD519233E86F79BB00B62FEC5D5A9528B`

The candidate's `src/Desktop`, `integrations/t3/desktop-ui` and `eng` sources are unchanged from this claim base. The package log reports automated coordinator and packaged fixture-run checks; it does not record a visible desktop window.

## Launch observations

| Check | Command/action | Result |
|---|---|---|
| Supported launcher | `Start-Harness.ps1 -StateDirectory F:\Harnesses\m4-m5-ui-state -PassThru` from the unpacked candidate | Exit 0; printed pipe `CustomHarness.Fixture.22E2900BAE7BA9E165102FA8B2A3D561A3B21BBA62FDC9DF4787B858088DCEC6`. The isolated state directory was created, but remained empty. A follow-up `Get-Process -Name Desktop,Coordinator` returned no processes. |
| Direct desktop launch | Computer Use `sky.launch_app` on the unpacked `desktop\Desktop.exe` | Returned: `launched app did not expose a targetable window: process:F:\Harnesses\candidate-m4\artifacts\evidence\M5\4216cb44acc3417a92741c5884f58ab6\unpacked\desktop\Desktop.exe`. |
| Matching windows | Computer Use `sky.list_windows()` filtered for `Desktop.exe`, `Coordinator.exe` or `Custom Harness` | `[]`; no matching app window or modal was exposed. Per the Computer Use recovery rule, I stopped UI launch attempts. |
| Existing viewport smoke | `node --test integrations/t3/desktop-ui/tests/viewport-smoke.test.mjs` with C1/03 capture paths | Exit 1 before page load: `Timed out waiting for Edge DevTools endpoint: fetch failed`. A separate local endpoint probe returned `An attempt was made to access a socket in a way forbidden by its access permissions. (127.0.0.1:9333)`. This is a local TCP restriction in the test environment; it produced no screenshots and proves no UI assertion. The temporary test edit/profile was removed. |

The machine reported .NET and Windows Desktop runtimes `9.0.23` under `F:\dotnet`, `DOTNET_ROOT=F:\dotnet`, and Microsoft Edge WebView2 Runtime `158.0.4370.61`. These dependencies are present, but they do not explain why the legacy packaged window process exits. Reading the Application event log and `Win32_Process` command lines was denied (`Get-WinEvent` / `Get-CimInstance`: unauthorized operation), so an exact process exception could not be captured.

## Changed-condition launch diagnosis · 5 December 2026

The package source diagnosis above identified a supported M4 launch switch and the `M4_DESKTOP_UI_PATH` override, so I made one changed-condition attempt rather than repeating the legacy launch:

| Check | Command/action | Result |
|---|---|---|
| M4 mode through packaged apphost | Set `M4_DESKTOP_UI_PATH=F:\Harnesses\candidate-m4\integrations\t3\desktop-ui`; launch the candidate's unpacked `Desktop.exe --m4-desktop-demo` visibly | Computer Use window inventory had no `Desktop.exe`, `Custom Harness` or modal. The process was no longer present at the follow-up check. No stdout/stderr was emitted. This uses UI assets from the candidate source checkout because the ZIP does not contain them; it is not evidence that the ZIP packages the UI. |
| Managed-host diagnostic | Run unpacked `Desktop.dll --m4-desktop-demo` through `F:\dotnet\dotnet.exe`, with the same UI path, and redirect stdout/stderr | Process was alive after 3 seconds but no targetable window appeared; it had exited by the follow-up process check. Both redirected logs were empty. |
| .NET host trace | Repeat the apphost M4 launch with `COREHOST_TRACE=1` and `COREHOST_TRACEFILE=corehost.trace.log`; observe with Computer Use after 12 seconds | The process was still alive at 12 seconds but no window appeared in `cua.listWindows()`; it was gone at the follow-up process check. Trace shows .NET 9.0.23 resolved from `F:\dotnet`, CoreCLR loaded, and `Desktop.dll` launched with `--m4-desktop-demo`. It does not contain a managed exception. Raw trace SHA-256: `236670CCE8C4D14F2D1C97C1963A64AAC99BF381E17D9DB3ECEDC341BC833F9B`; exact 507,177-byte trace is preserved as plain text in [corehost.trace.log](corehost.trace.log). The original archive SHA-256 was `BCC210BAC0CDA6B99574CBD15D24236B9E0B991023257ACAA0378304A20B6DCF`. stdout/stderr were empty. |

The five additional files from the diagnostic launch were inspected. `apphost.stderr.log`, `apphost.stdout.log`, `dotnet-launch.stderr.log` and `dotnet-launch.stdout.log` were each zero bytes; their SHA-256 is `E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855`. I removed only those four empty files after recording their hashes. The 507,177-byte raw trace SHA-256 is `236670CCE8C4D14F2D1C97C1963A64AAC99BF381E17D9DB3ECEDC341BC833F9B`; its original ZIP SHA-256 was `BCC210BAC0CDA6B99574CBD15D24236B9E0B991023257ACAA0378304A20B6DCF`. The trace was scanned for API-key, password, secret, bearer, authorization and credential markers; the scan found zero matches.

### Evidence format correction · 6 December 2026

`eng/verify-tree.ps1` rejects indexed ZIP archives. I extracted the single trace member from the recorded archive and verified the exact 507,177-byte length and raw SHA-256 above. A repeat sensitive-marker scan found zero matches. The text trace is now the portable evidence file; its content is unchanged.

These checks narrow the failure: the supported M4 switch and asset override do not yield a targetable window, while runtime resolution and CoreCLR loading succeed. The app-level reason remains unknown because no managed exception or targetable error dialog was exposed. I stopped further launch attempts. A new candidate must bundle the UI assets and route its launcher to the supported M4 mode; then retry against that actual packaged candidate.

## Package/host findings for the integration owner

The existing package smoke does not exercise the C1 window. `eng/test-package.ps1` starts `Desktop.exe --smoke <pipe> <runId>` hidden and checks the named-pipe reply. The package manifest itself labels the result “automated evidence only.”

The package launcher, `eng/start-package.ps1`, starts `Desktop.exe` with only the pipe name. In `src/Desktop/Program.cs`, the C1 workspace is selected only by `--m4-desktop` or `--m4-desktop-demo`; an ordinary pipe argument enters the legacy fixture dashboard path. The unpacked ZIP contains `desktop/`, `coordinator/`, `package.json`, `README.md` and `Start-Harness.ps1`, but no `integrations/t3/desktop-ui/` assets. `M4DesktopWindow.ResolveUiDirectory()` searches for those assets relative to the executable or `M4_DESKTOP_UI_PATH`, so adding the C1 switch alone would still leave the packaged T3 view without its files.

These package/host entry-point changes are outside the C1/03 worker grant. Proposal: have the integration owner include the pinned `desktop-ui` assets in the package and route a supported package launch to `--m4-desktop <pipe>` (or an explicit packaged UI command), then issue a new candidate for visual qualification. This diagnosis does **not** identify the separate reason the current legacy window exits without a targetable window.

## Acceptance and next check

No packaged light/dark comparison, explicit dark-mode restart, actual-keyboard, Windows scaling or high-contrast observation was possible. No screenshots were captured. The phone picker/device check also remains blocked because no physical phone is available. M4-05 remains **Partial**; the C1/02 narrow browser receipt is separate evidence and does not satisfy these package checks.

Retry only after the package/host launch condition changes and a targetable C1 window is available. Then capture the same completed thread in both themes, restart in explicit dark mode, test 420×320, actual keyboard, 100/125/150% scaling and Windows high contrast, and record the phone limitation separately.
