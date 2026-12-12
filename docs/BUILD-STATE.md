# M4 current snapshot after wave 2 (`3c8c765`)

This is the compact state recorded after wave 2 — gates `d97149e`, providers `85795ee`, docs `73676ce`, then AF-07 `688cde7`, AF-16 `d1566d9`, AF-21 `a11a557` and AF-23 `b630b5e` under their code managers, merged at `3c8c765`. Older resumptions and M2/M3 archives remain in Git history; this file does not create a new worker claim.

What that wave bought, with numbers and limits: [`demo/W2.md`](demo/W2.md). What M4 is for: [`PRODUCT.md`](PRODUCT.md).

## Alpha scope (`D14`, 12 Dec 2026)

The owner narrowed the shipped product to a **local Linux desktop alpha**; Windows follows the owner's
acceptance of it, Android after Windows. The work is inventoried in
[`audit/ALPHA-REGISTER.md`](audit/ALPHA-REGISTER.md) (`AA-01`–`AA-16`) against the joint cross-family audit
[`audit/AUDIT-2026-12-12-JOINT.md`](audit/AUDIT-2026-12-12-JOINT.md) and its two-round debate in
[`audit/debate-2026-12-12/`](audit/debate-2026-12-12/). `MILESTONE-4.md` rows `M4-12`–`M4-20` stay open and
deferred; they are not the alpha gate.

## Linux parity (`51279dc`, 10 Dec 2026)

Five slices landed behind [`demo/W3.md`](demo/W3.md) and [`demo/W4.md`](demo/W4.md): the extracted `M4Bridge` and a loopback host,
six coordinator seams (credentials, executable detection, child lifetime, path confinement, redaction, CSV fixtures), an Electron
shell with tray and XDG autostart, the eight Windows-only panels as shared web drawers, and a deterministic `linux-x64` package
with a relocated smoke. A Linux user can now run the review loop, open all nine panels and install from a `.deb` or tarball.
Not proven: the window and every visual behaviour (`PENDING-DESKTOP-SESSION`), Windows WebView2 runtime (`PENDING-WINDOWS`),
structured `/handoff preview` (Readiness drawer still shows prose), and AppImage (no `appimagetool` on this host).


## Acceptance and gates

- The [acceptance register](MILESTONE-4.md#acceptance-register) has 20 rows: **1 accepted** (`M4-08`), **16 partial**, and **3 open** (`M4-07`, `M4-10`, `M4-20`).
- `bash eng/verify-linux.sh` exits 0 with **default 297 / m4-contracts 503 / m4-threads 58 / m4-reading 37 / m4-environments 78** (973 checks across five suites), plus the desktop UI asset check and package guards (`audit-package-drift.sh`, `audit-desktop-package.sh`). `bash eng/verify-all.sh` adds the M4 xUnit suite, cross-device, Android, driver-vector, browser, accessibility and link/evidence checks.
- Linux compilation and contract checks verify individual modules and packaging inputs; they do not establish Windows packaged WPF startup, native keyboard behavior, OS high contrast/scaling, or end-to-end cross-device wiring.
- The signed Android receipt (`N1/02`) records an API 36 emulator install and two cold launches. A physical phone cross-device cellular journey and same-revision APK rebuild remain unproven.

## Route state and blockers

The [route capability matrix](contracts/m4/route-capability.json) records **Codex** as proven, **Claude** and **ZCode** as blocked, and **DeepSeek** and **Kimi** as partial.

- **Windows packaged runtime (`M4-05`, `M4-12`):** needs a targetable packaged Windows UI for visual, keyboard, OS high-contrast/scaling, and phone-picker verification. `C1/09` is integrated and slot 1 is released; no `C1/10` receipt exists.
- **Physical Android phone and cellular (`M4-12`, `M4-15`, `M4-20`):** needs a physical Android device, same-revision APK rebuild, cellular journey, and an uncoached desktop/phone walkthrough.
- **Identity, relay, and FCM (`M4-13`, `M4-15`, `M4-19`):** needs deployed identity/relay services, enrolled accounts, and live FCM push configuration.
- **Claude sign-in (`M4-07`):** needs an eligible Claude plan OAuth sign-in or `ANTHROPIC_API_KEY`.
- **Kimi controller direction (`M4-09`):** needs a supported Moonshot harness-as-controller surface and reconnect/repeat evidence.
- **ZCode account (`M4-10`):** needs an authenticated test account, pairing approval, and confirmed programmatic driving mechanism.

## Resume actions

1. Reconcile the [assignment ledger](checkpoints/M4-ASSIGNMENTS.md) before treating any recorded claim as active.
2. Run `bash eng/verify-linux.sh` for the fast Linux gate and `bash eng/verify-all.sh` for the unified cross-platform gate on an integrated candidate.
3. Use a Windows runner (`./eng/verify.ps1 -Scope All`) for packaged desktop smoke and native accessibility checks; keep unavailable account, relay, FCM, and physical-device checks pending while continuing independent source and contract work.

See the [acceptance register](MILESTONE-4.md), [tactical runbook](MILESTONE-4-RUNBOOK.md), [route matrix](contracts/m4/route-capability.json), and [assignment ledger](checkpoints/M4-ASSIGNMENTS.md).
