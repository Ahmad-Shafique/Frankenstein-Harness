# A0 · attempt 01 receipt — T3 reuse and Windows host

- Card / attempt: **A0 / 01** (M4-plan-r5)
- Base: `25b8100` (`Issue M4 wave-1 claims (K0/A0/N0/V0/QK/QZ attempt 01)`), branch `m4/A0-01`
- Assignee: ZCode worker 2 · date of work: 4 December 2026
- Vendor checkout: `F:\Harnesses\vendor\t3code` (read-only, untouched; nothing written or installed inside it)
- Reserved paths used: `integrations/t3/host/`, `src/Desktop/M4/Host/`, this receipt; registration edits limited to `src/Desktop/Desktop.csproj` (one PackageReference) and `src/Desktop/Program.cs` (entry switch + one tool button)

## 1. Pin verification

```
> git -C F:\Harnesses\vendor\t3code rev-parse HEAD
9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb
> git -C F:\Harnesses\vendor\t3code log --oneline -1
9b669552 fix(speech): keep literal paths when linking an existing voice model (#47814)
> git -C F:\Harnesses\vendor\t3code rev-parse --is-shallow-repository
true
> git -C F:\Harnesses\vendor\t3code status --short --branch
## HEAD (no branch)      (clean)
```

Acquisition record, verification commands and refresh policy live in
[integrations/t3/host/README.md](../../../../../integrations/t3/host/README.md).
The pin matches [MILESTONE-4.md "T3 code to use"](../../../../MILESTONE-4.md#t3-code-to-use) exactly.

## 2. Deliverable inventory

| Deliverable | Path | Commit |
|---|---|---|
| Pin + acquisition record | `integrations/t3/host/README.md` | `26a812e` |
| License/notice manifest | `integrations/t3/host/LICENSE-MANIFEST.md` | `26a812e` |
| Module manifest + runtime facts + driver observation | `integrations/t3/host/MODULE-MANIFEST.md` | `26a812e` |
| Spike content (thread list + composer, light/dark tokens) | `integrations/t3/host/spike/index.html`, `spike.css`, `spike.js` | `1e292fa` |
| WPF host window | `src/Desktop/M4/Host/M4HostWindow.cs` | `1e292fa` |
| Message bridge + binding register + coordinator echo | `src/Desktop/M4/Host/M4Bridge.cs` | `1e292fa` + fix in final commit |
| Desktop wiring | `src/Desktop/Program.cs` (`--m4-host` switch, "T3 host" tool button) | `1e292fa` |
| Dependency registration | `src/Desktop/Desktop.csproj` (PackageReference `Microsoft.Web.WebView2 1.0.4370.26`) + regenerated `packages.lock.json` | `1e292fa` |
| Smoke captures | `smoke-1..5*.png` in this directory | final commit |

## 3. Module manifest summary

Full detail in [MODULE-MANIFEST.md](../../../../../integrations/t3/host/MODULE-MANIFEST.md):

- **Sidebar and settlement** (`Sidebar.logic.ts`, `SidebarThreadRow.tsx`,
  `ThreadSettlementService.ts`): adapt / port markup-only. Upstream sections are
  `pinned | active | working | snoozed | settled`; status vocabulary
  (`approval | input | request | working | failed | ...`) maps cleanly onto
  Needs attention / Working / Settled. `ThreadSettlementService` auto-settles
  on PR merge or inactivity days and refuses only `settledOverride`/pinned/
  disabled threads — **the durable pending-review rule must be added on top**
  (B1's review register), exactly the coupling the strategy table warns about.
- **Conversation** (`ChatView.tsx`, `ChatComposer.tsx`,
  `ProviderModelPicker.tsx`, `ThreadHoverCard.tsx`): host together for C1
  (they need client-runtime stores, Base UI, gt-react, effect atoms); the A0
  spike ports the visible markup only. `ThreadHoverCard` is small enough to
  reuse as-is inside the hosted bundle.
- **Drivers** (`CodexDriver.ts`, `ClaudeDriver.ts`, `provider-acp/adapter.ts`):
  reuse as-is behind the local bridge (observation below).

Runtime/lockfile facts recorded: pnpm 12.14.0, Node 26.13.1 pinned at root
(server accepts `^22.16 || ^23.11 || >=24.10`), single root `pnpm-lock.yaml`
(~1.1 MB), catalog-driven versions, web = 76 top deps, server = 42 top deps,
35 workspace packages; entry points `dev`/`dev:web`/`dev:server`/`dev:desktop`,
server bin `t3`, web `vp dev`/`vp build`, Electron desktop packaging scripts.

## 4. Driver observation for D1-D3 (read from the pin; nothing executed live)

- **What any round trip needs:** the harness binary/CLI, its own
  home/config/env (`CODEX_HOME`, `CLAUDE_CONFIG_DIR`), credentials in the
  harness's own auth store, a child-process spawner, and the orchestration-v2
  adapter contract (`ProviderAdapterV2`) that translates CLI/SDK traffic into
  scoped thread/turn events. Native IDs are instance-scoped everywhere.
- **Codex:** two setup modes (managed `@openai/codex` install vs bring-your-own
  binary); per-instance shadow homes materialized under `CODEX_HOME`;
  sessions run over the **codex app-server JSON-RPC** protocol (workspace
  package `effect-codex-app-server`, replay fixtures for tests); `auth.json`
  writes are watched to invalidate clients; snapshots publish models/usage.
  D1 needs: `codex` binary + `codex login` + app-server client.
- **Claude:** driver kind `claudeAgent` on `@anthropic-ai/claude-agent-sdk`
  (^0.3.321, query protocol `claude-agent-sdk.query`); capabilities probes
  cached per binary+HOME (5-minute TTL); model routes recorded only after a
  successful probe; usage/reset-credit reads gated by explicit usage access.
  D2 needs: `claude` CLI + authenticated account (OAuth sign-in or
  `CLAUDE_CODE_OAUTH_TOKEN`).
- **ACP adapter:** `makeAcpAdapterV2` speaks `acp.ndjson-jsonrpc` over stdio
  (`initialize` → `session/new` | `session/load` → `session/prompt`), projects
  `session/update` into turn items (tool calls, diffs, plans, subagents), maps
  `session/request_permission` to approvals, holds prompts until idle
  (`isAgentBusyPromptError` = the occupied-session case D3 records), scopes
  native IDs per instance. D3 rides this with the DeepSeek `dsh` profile via
  `provider-acp-registry` flavors.

## 5. Windows host bridge spike

**Structure.** `M4HostWindow` (WPF, code-only, matching `SwitchModelWindow` /
`AssistanceWindow` patterns) hosts WebView2 serving
`integrations/t3/host/spike/index.html` from the loopback-only virtual host
`https://m4host.local/` (folder mapping; `NavigationStarting` cancels any other
origin; `NewWindowRequested` handled — minimal local access control). `M4Bridge`
is the message bridge: each page message (`hello`, `send`, `settle`, `theme`)
gets a binding record (command id, thread key, payload, timestamp) and an echo —
a real coordinator `/status` exchange over the named pipe when a coordinator is
listening, otherwise a local binding record — before the ack returns to the
page. A visible **"Bridge restart"** chrome button unhooks the message channel,
clears the register, mints a new bridge session, re-binds and reloads the view.

**Spike UI.** Real T3-style thread list adapted from the pinned
`SidebarThreadRow` markup (Needs attention / Working / Settled with counts,
Working+Settled collapsed by default, hover-revealed Settle control, hover card
naming the execution device first) plus the composer adapted from
`ChatComposer` (recipient chip, anchored textarea, send/stop). Tokens per the
[visual brief](../../../../design/milestone-4/README.md): light canvas `#FAF8F4` /
composer `#FFFFFF`, dark canvas `#252623` / composer `#30302E`, clay accent
reserved for decision/focus/selection, serif completion heading, 16 px/24 px
body, hairline outlines.

**Entry points (recorded per card instructions).**
- `CustomHarness.exe --m4-host [pipeName]` launches the spike window directly.
- A "T3 host" tool button in the main shell header opens it, matching the
  Planning/Usage/Assistance button pattern.

**Build proof.** `dotnet build src/Desktop/Desktop.csproj -v q` →
**Build succeeded, 0 Warnings, 0 Errors** (also 0/0 for
`src/Coordinator/Coordinator.csproj`). WebView2 was NOT blocked: the package
was not in `F:\Tools\nuget-packages` (cache was empty), but nuget.org was
reachable, so `Microsoft.Web.WebView2 1.0.4370.26` restored from nuget.org into
`F:\Tools\nuget-packages` (via `NUGET_PACKAGES=F:\Tools\nuget-packages`; nothing
installed to C:). The regenerated `src/Desktop/packages.lock.json` is committed.
Installed Evergreen runtime on this machine: 158.0.4370.45 (registry
`HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients`), matching the 4370
SDK line.

**Live round-trip proof** (coordinator running with attempt-local pipe
`CustomHarness.Fixture.V1.A0` and state dir `artifacts/m4-a0-fixture-state`;
captured with UI Automation + `PrintWindow`, PNGs in this directory):

| Capture | Proves |
|---|---|
| `smoke-1-light-coordinator.png` | Page loaded in WebView2; hello handshake echoed through the **coordinator** (status bar: `bridge e5d5fdc4 · echo via coordinator · round trips 1 · 139 ms`); light tokens; selected row, sections with counts |
| `smoke-2-settle-roundtrip.png` | "Mark reviewed & settle" click → settle ack → chrome `bindings 1 · last echo: coordinator`; row left Needs attention (2→1) and joined Settled (3→4); round trips 2 · 10 ms |
| `smoke-3-bridge-restart.png` | "Bridge restart" → chrome `bridge #2 · session bf80b7c5 · bindings 0`; page reloaded and re-handshook (toast "Bridge bound · session bf80b7c5 · echo via coordinator"; sidebar round trips reset to 1) — **recovery after bridge restart** |
| `smoke-4-dark-theme.png` | Theme toggle → theme-ack round trip → dark tokens (`#252623` canvas, `#30302E` composer, clay `#D9704B` accents) with layout and bridge state preserved |
| `smoke-5-send-roundtrip-dark.png` | Composer send → user bubble → echo line shows binding `74aff858`, `echo via coordinator`, the coordinator's real reply text ("No fixture run."), assistant ack; round trips 3 · 9 ms |

Latency figures above are the spike's own in-page measurements of individual
messages, not a benchmark.

One defect found and fixed during the smoke: the ack echoed `sentAt` back as an
ISO string, so the page showed `NaN ms`; `M4Bridge.ReadSentAt` now returns
epoch milliseconds. Fixed in the final commit.

**Shutdown:** closing the window disposes the bridge; killing the window
process leaves the coordinator running independently (verified: coordinator
kept serving, its `fixture.json` accumulated the echo receipts, spike user-data
folder lives in `%TEMP%\CustomHarness.M4Host.WebView2.A0-01`).

## 6. Footprint and cold-start notes (ESTIMATES unless marked measured)

- Measured: WebView2 SDK restore size on F: (one package family,
  `microsoft.web.webview2`); vendor pack ~13.9 MB; build 0 warnings.
- Measured (single run, informal): spike window cold start — process launch to
  rendered page with bound bridge was comfortably under the 8-second wait used
  before the first capture (not instrumented; C1/E1 must record real numbers).
- **Estimate, unmeasured:** a minimal T3 runtime slice (server + web + the
  contracts/client-runtime/shared/provider-core/provider-acp chain) installs on
  the order of 400-700 MB of node_modules; full workspace ~1.5-2.5 GB with
  native builds (`node-pty`, `sharp`, `esbuild`). Distribution size and real
  cold start/shutdown numbers for the packaged host remain to be measured at
  C1 integration (runbook slice A requires them from the packaged spike).

## 7. Gaps and next feasible substitutions

1. **ChatView/ChatComposer/ProviderModelPicker are not hosted yet.** They need
   the client-runtime store stack, Base UI and gt-react; hosting them means
   building the pinned web bundle and serving it (C1's job). Substitution
   already proven feasible by the spike: markup-only ports render correctly in
   WebView2 with the brief's tokens, so if the full bundle fights the shell,
   the documented fallback is a ported UI over the reused T3 runtime — per the
   strategy table, record which visual components need another host.
2. **No native driver was executed** (no credentials on this machine). The
   runtime prerequisites documented in section 4 are the D1-D3 checklist. The
   earliest live proof is a Codex app-server `initialize` + model list exchange
   through `effect-codex-app-server` once a `codex` binary and auth exist.
3. **Bridge state is session-local** (bindings clear on restart; in-page thread
   state resets on reload). Durable bindings belong to B1's review register /
   thread index; the spike intentionally does not fake persistence.
4. **High-contrast and 200% text paths** are untested in the spike (WPF chrome
   uses fixed sizes). U1/C1 own the accessible pass; the spike markup uses
   semantic buttons, aria-current and role=log so the pass has something to
   measure.
5. **Coordinator `/status` echo receipts** accumulate real command receipts in
   the fixture journal; the production bridge should use a dedicated command
   surface rather than riding `/status` (K0's command contract is the right
   home).

## 8. Next steps for C1 / E1

- **C1:** package the pinned `apps/web` conversation slice (ChatView +
  ChatComposer + ProviderModelPicker + ThreadHoverCard + sidebar logic +
  upstream browser tests) into a bundle served exactly like the spike
  (`SetVirtualHostNameToFolderMapping` + navigation guard are the pattern);
  feed it K0 fixtures over the bridge protocol the spike froze
  (`hello|send|settle|theme` + acks); extend the chrome with review actions.
  Reuse `M4HostWindow`/`M4Bridge` as the scaffold and keep the restart proof.
- **E1:** the bridge message envelope is the place to carry K0's thread/host/
  native IDs and replay cursors once B1 lands; the restart-recovery
  demonstration (smoke-3) is the template for E1's reconnect-recovery checks.
- **D1-D3:** start from MODULE-MANIFEST.md section 5; first feasible probes are
  credential-free until accounts exist (app-server `initialize`, ACP
  `initialize`, SDK version handshake).

## 9. Test commands used

```
set PATH=F:\Tools\dotnet;F:\Tools\Git\cmd;%PATH%
set NUGET_PACKAGES=F:\Tools\nuget-packages
cd /d F:\Harnesses\m4-A0-01
dotnet build src\Desktop\Desktop.csproj -v q        :: 0 W / 0 E
dotnet build src\Coordinator\Coordinator.csproj -v q :: 0 W / 0 E
Coordinator.exe serve <stateDir> CustomHarness.Fixture.V1.A0
Desktop.exe --m4-host CustomHarness.Fixture.V1.A0
```

Dirty state at receipt time: none (final commit includes the sentAt fix and
these captures). No pushes; work remains on local `m4/A0-01`.
