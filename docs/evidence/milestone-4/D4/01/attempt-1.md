# D4/01 attempt 1 — Kimi Work desktop route assessment

- **Plan:** M4-plan-r6; card D4 / M4-09.
- **Assignee/mode:** Codex executor 1, direct mode.
- **Base SHA:** `5ad5356977bdd2c35067c7a0d0453876bfce6dd9`.
- **Contract:** M4/1 `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`.
- **Worktree/branch:** `F:\Harnesses\m4-D4-01`, `m4/D4-01`.
- **Disposition:** offline route assessment is ready to integrate; the live D4 round trip is parked on account/membership/pairing and transport evidence.
- **Tested source:** `5328be26985e3ddaeab7dca071ebd70bcc980cb3`; route code was clean at test time. The only untracked file was this pending receipt.

## Product and route evidence

The QK receipt identifies the supplied app as **Kimi Work desktop**, window/app
name “Kimi”, installer ProductVersion 3.2.29, installed FileVersion
3.2.29.38. A read-only `Get-Item` FileVersionInfo check on this attempt still
returned 3.2.29.38. `Get-Process -Name Kimi` returned no process. No app launch
or UI input was made.

QK's supported route for this desktop is **same-account Remote Control**. The
desktop exposes a QR/access link after sign-in; a same-account remote client
uses the desktop's persistent installation identity and can operate tasks that
continue executing on the desktop host. The QK probe proves the setting and
account wall, not a D4 round trip. A qualifying membership is also required.

The QK log analysis names `wss://www.kimi.com/api-claw/bots/agent-ws` as an
observed endpoint family. Its D4 control frames, authentication/session
exchange, and task-ID mapping remain unknown. The endpoint is recorded as a
lead, not as a validated integration protocol. `kimi://` and `kimi-work://`
deep links were registered, but link payload semantics remain unknown.

T3's pinned `packages/provider-acp-registry/src/server/kimiAcp.ts` route is for
the separate Kimi Code CLI (`kimi acp`, `~/.kimi-code`). It cannot satisfy
M4-09's desktop identity requirement and is not substituted here.

## Safe offline work and check

`integrations/t3/drivers/kimi-desktop/route-assessment.mjs` records the product
boundary and gates binding on account sign-in, qualifying membership, pairing,
and captured transport behavior. The tests keep Kimi Code CLI separate and do
not claim live acceptance.

Executed from `integrations/t3/drivers/kimi-desktop`:

```powershell
`F:\Tools\node\node.exe run-route-vectors.mjs` — **5/5 route readiness vectors PASS** on `5328be2`.
```

## Live result and blocker

No sign-in, credential access, pairing, account change, or membership change
was attempted. The QK receipt shows the signed-out desktop's capability RPCs
are blocked (`session=logged_out`); no task/thread ID is visible while logged
out. The live same-task follow-up/approval/reconnect path therefore remains
blocked on user-authorized sign-in to a qualifying account, pairing, and an
interactive capture of the Remote Control transport. The probe also records
that screenshots from the automation desktop were unavailable, so that session
will need the interactive desktop or accepted log/IPC evidence.

## Next check

After the account owner authorizes an interactive sign-in and the qualifying
membership/pairing is available, recheck the desktop version, create a
disposable task, observe its native task ID, capture the paired Remote Control
frames, and prove same-task follow-up, approval, and reconnect. Keep the CLI ACP
route as a separate capability result.
