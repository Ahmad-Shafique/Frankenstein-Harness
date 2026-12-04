# D3/01 attempt 1 — DeepSeek ACP profile binding

- **Plan:** M4-plan-r6; card D3 / M4-08.
- **Assignee/mode:** Codex executor 1, direct mode.
- **Base SHA:** `65bcee51efc7bc128592142e4cfaa38d61a3db87`.
- **Contract:** M4/1 `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`.
- **Worktree/branch:** `F:\Harnesses\m4-D3-01`, `m4/D3-01`.
- **Tested source:** `174d2b2b45f3cc14430e7cef23f1fce4d0c20f92`; driver source was clean at test time. The only untracked file was this pending receipt.

## Source and implementation

The adapter binding is in `integrations/t3/drivers/deepseek/`. It uses T3's
existing ACP Registry driver with a local profile (`source: local`, executable
`dsh`, argv `--profile acp`). The vendor source pin is
`F:\Harnesses\vendor\t3code` at `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb`.
The relevant pinned references are:

- `packages/provider-acp-registry/src/settings.ts` — local command and ACP
  settings schema.
- `packages/provider-acp-registry/src/server/adapter.ts` — the normal ACP
  Registry provider adapter.
- `packages/provider-acp/src/server/adapter.ts` — shared ACP adapter lifecycle,
  model configuration and instance-scoped identities.
- `packages/provider-acp-registry/src/server/probe.ts` — recognizes
  `dsh --profile acp` and isolates probe session history because DSH persists a
  newly opened session before a prompt and does not advertise session/delete.

The offline package delegates session behavior to the pinned T3 adapter rather
than creating another JSON-RPC implementation. Its tests verify the binding,
local executable/argv separation, instance separation and no credential copy
into config. They do not exercise a real ACP process.

## Checks

Executed from `integrations/t3/drivers/deepseek`:

```powershell
`F:\Tools\node\node.exe run-vector-tests.mjs` — **8/8 profile binding vectors PASS** on `174d2b2`.
```

## Live route and blockers

`docs/evidence/milestone-4/ENVIRONMENT.md` records DeepSeek Harness as not
installed and provides the installer path. The profile also needs the product's
own authenticated account. This attempt did not install or launch the product,
read credential contents, or run a live command. Therefore the following remain
unverified: installed build/profile, ACP initialize exchange, native session
resume, model list, busy-session response, and attachment to a desktop-owned
session.

## Next check

After the integration owner/user confirms the install decision and DSH is
available with its own authenticated profile, run the pinned ACP adapter's
normal configuration probe, then record the native session ID, discovered model
options, streamed turn, resume-by-ID, busy response, and separate desktop
attachment result.
