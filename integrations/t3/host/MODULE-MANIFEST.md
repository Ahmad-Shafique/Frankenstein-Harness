# T3 module manifest (Milestone 4, card A0)

For each upstream module M4 intends to reuse at pin
`9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb`: its upstream path, what it imports
and which runtime services it needs, the reuse decision from the strategy table
in [MILESTONE-4.md](../../../docs/MILESTONE-4.md#t3-code-to-use), and local
adaptation notes. Ends with the runtime/lockfile facts and the native-driver
observation that D1-D3 build on.

Reuse decision vocabulary: **reuse as-is** (copied byte-for-byte, consumed
unmodified) · **adapt** (copied and locally patched) · **port markup-only**
(structure/visuals re-expressed, logic re-implemented) · **substitute** (a local
component replaces it).

## 1. Sidebar and settlement

### `apps/web/src/components/Sidebar.logic.ts` (53,998 B)

- **Needs:** `react`; `@effect/atom-react` and `effect/reactivity`;
  `@t3tools/client-runtime` state modules (`state/entities`, `state/models`,
  `state/threads`, `state/thread-search`, `state/thread-sort`,
  `state/thread-settled`, `state/runtime`, `environment`, `clock`);
  `@t3tools/shared` (`paletteSearch`, `orchestrationV2PendingBackgroundWork`,
  `threadPullRequests`); `@t3tools/contracts` (IDs, settings types,
  keybindings); `gt-react` i18n; `@dnd-kit/sortable`; plus local app modules
  (`~/lib/utils`, `session-logic`, `uiStateStore`, stores for right panel /
  terminal UI / model picker visibility).
- **Key exports:** `SidebarSection = "pinned" | "active" | "working" | "snoozed" | "settled"`,
  `resolveSidebarThreadSection` (snoozed > settled > pinned > active),
  `SidebarThreadStatus` (`connecting | reconnecting | offline | approval | input
  | request | preparing | working | waiting | failed | limited | ready`),
  `resolveSidebarThreadStatus` / `resolveSidebarRowStatus`,
  `hasUnseenCompletion` (completedAt vs lastVisitedAt), `shouldRecedeSidebarThread`,
  drag/drop planning, search ranking, accessibility labels.
- **Decision: adapt.** The pure helpers (section resolution, status
  resolution, unseen-completion) port into our review projection; the React
  hook half is coupled to client-runtime stores and stays with the hosted web
  bundle for C1.
- **Local adaptation:** the three-section workspace (Needs attention /
  Working / Settled) takes precedence over upstream's five sections; the
  durable pending-review rule is added above upstream grouping so that
  reading, elapsed time or reconnecting cannot clear a pending review.
  Upstream browser tests accompany the pure helpers and re-run against the
  adapted copies.

### `apps/web/src/components/sidebar/SidebarThreadRow.tsx` (94,517 B)

- **Needs:** React (`memo`, hooks), `@dnd-kit/core`/`sortable`/`utilities`,
  `lucide-react` icons, `gt-react` i18n, `@effect/atom-react` atoms,
  `@t3tools/client-runtime` (thread shells, thread-settled, thread-sort,
  environment scoping, clock), `@t3tools/contracts` scopes
  (`AuthOrchestrationOperateScope`), ~20 sibling components (hover card,
  status indicators, snooze dialog, PR badges, draft block), live git/PR/issue
  environment queries and a token-based layout system (top/middle/bottom
  lines, status slot, hover-revealed Settle/snooze/discard-draft controls).
- **Decision: port markup-only for the A0 spike; adapt for C1.** The row
  renders an `<li data-thread-item>` with an inner `role="button"` surface
  carrying `aria-label` (title, status, project), `aria-current="page"` for
  the active row, `data-testid="sidebar-row-card"`, a right status slot that
  swaps to hover controls (Discard draft X, snooze, Settle), and a meta line
  with project/environment/branch/time. The A0 spike (`integrations/t3/host/spike/`)
  re-expresses exactly this structure in plain HTML/CSS/JS; C1 hosts the real
  component in the packaged web bundle where client-runtime is available.
- **Local adaptation:** section placement per our three sections; hover
  controls reduced to the review actions (Mark reviewed & settle, Request
  changes); upstream "woke/snooze" indicators retained visually but driven by
  our review lifecycle.

### `apps/server/src/orchestration-v2/ThreadSettlementService.ts` (41,990 B)

- **Needs:** Effect ecosystem (`Effect`, `Context`, `Stream`, `Queue`, `Ref`,
  `Schedule`, `Semaphore`, `Fiber`/`FiberSet`, `DateTime`, `SecureRandom`,
  `FileSystem`, `Path`); `@t3tools/shared` (`DrainableWorker`,
  `projectScripts`, `projectSettings`, `threadPullRequests`,
  `orchestrationV2PendingBackgroundWork`); `@t3tools/contracts`
  (`CommandId`, `OrchestrationV2*` types); server-local services: `GitManager`,
  `ProjectStore`, `ProjectionStore`, `Orchestrator`, `TerminalManager`,
  `GitVcsDriver`, `PullRequestService`, `ProjectSetupScriptRunner`,
  `ServerSettings`, source-control definitions, `PendingSettleScripts`.
- **Behavior observed at the pin:** `isAutoSettlementCandidate` refuses
  threads with `settledOverride !== null`, `pinnedAt != null`,
  `autoSettleDisabledAt != null` or archived; `resolveAutoSettlementAt`
  auto-settles on merged/closed PR (`sidebarAutoSettleOnMerge`) or after
  `sidebarAutoSettleAfterDays` days of inactivity, never from a merged/closed
  lookup alone; a terminal still running a program defers settlement to a
  later sweep; settlement emits `thread.auto-settle` orchestration events with
  server-generated `CommandId`s (idempotent), runs settle scripts serialized
  (one slot, 5-minute timeout), and `cleanUpSettledThread` closes terminals
  and worktrees on `thread.settled`.
- **Decision: adapt (keep upstream service; add the pending-review hold).**
- **Local adaptation:** B1's host-side review register records the reviewed
  completion ID; the adapted settlement sweep must skip threads whose latest
  root completion is pending review regardless of PR state or inactivity age.
  This is the exact upstream coupling the strategy table warns about
  ("automatic settlement can hide working threads or clear an outstanding
  result") and the reason the pending-review rule sits above upstream
  grouping.

## 2. Conversation, composer and model selection

### `apps/web/src/components/ChatView.tsx` (196,511 B)

- **Needs:** React 19; `gt-react` i18n; `effect/Schema`;
  `@t3tools/client-runtime` (source-control clients, connection presentation,
  queued-run editing, thread announcement, peer links, projects,
  thread-repositories); `@t3tools/contracts` (scopes, messages, attachments,
  model selections, runtime modes); ~30 sibling chat hooks/components
  (composer send/resume/focus/selection, optimistic user messages, timeline
  rewind, pending thread requests, right panel surfaces, banners, worktree
  setup, shortcuts, thread find, usage-limit recovery). Expect the TanStack
  router-based app shell and the server environment queries beneath it.
- **Decision: host together (adapt).** Fed the selected local thread, harness
  instance catalog, available models and capability state through the local
  bridge; C1 owns that integration and adds the review actions.
- **Local adaptation:** review actions (Mark reviewed & settle / Request
  changes) are new controls beside the upstream transcript; drawers (Changes,
  Activity, Plan, Readiness) map onto the M4 contextual drawer.

### `apps/web/src/components/chat/ChatComposer.tsx` (182,890 B)

- **Needs:** React 19 (incl. `useEffectEvent`, `flushSync`); `gt-react`;
  `effect/Option`, `effect/Schema`; `@t3tools/client-runtime` (composer model
  mentions, text-paste, environment scoping, runtime state); `@t3tools/shared`
  (`composerTrigger`, `model`, `usageLimits`); `@t3tools/contracts`
  (attachments limits, runtime modes, provider kinds); internal
  `composer-logic` cursor/trigger machinery; attachment/question-draft and
  paste pipelines; queued-run editing; runtime-mode configuration.
- **Decision: host together (adapt), port markup-only for the A0 spike.**
  The spike composer reproduces the visible contract only: anchored textarea,
  recipient/model affordances, send/stop, warm/cool surfaces.
- **Local adaptation:** recipient (planner/task target) visibility, review
  actions, and our bridge send path replace upstream provider sends for the
  spike.

### `apps/web/src/components/chat/ProviderModelPicker.tsx` (21,367 B)

- **Needs:** React; `@base-ui/react` Popover; `@effect/atom-react`
  (`RegistryContext`, atom commands against `serverEnvironment`);
  `gt-react`; sibling `ModelPickerContent` (+ its `.logic`),
  `ProviderInstanceIcon`, `ComposerControl`, `composerEventScope`,
  `ChatGptSharingControl`, keybindings; `@t3tools/contracts`
  (`ANTIGRAVITY_DEFAULT_MODEL`, driver kinds, instance IDs). Refreshes the
  model catalog on open when the environment advertises
  `capabilities.modelCatalogRefresh`.
- **Decision: adapt.** The picker UI ports with the instance catalog fed from
  our coordinator; model options come from each harness instance's real
  catalog (`modelOptionsByInstance`), unavailability and disabled reasons
  preserved.
- **Local adaptation:** single-model instances still display their model;
  unavailable choices show explicit feedback (M4-04).

### `apps/web/src/components/ThreadHoverCard.tsx` (1,492 B)

- **Needs:** React types; `SharedTooltipTrigger`/`TooltipPopup` (ui
  primitives, `variant="glass"`); `cn` class combiner. Renders title + grid
  of details + optional footer, max-w-80, drawn on hover/focus with no per-row
  mount.
- **Decision: reuse as-is** inside the hosted web bundle; the spike redraws
  the same grid (device name first, workspace, harness/model, status) in
  plain CSS.
- **Local adaptation:** execution device's friendly name first ("Studio PC",
  "This device" alongside where appropriate), then workspace, harness/model,
  online/last-seen — per M4-14 and the H1 host-label source
  (`apps/server/src/environment/ServerEnvironmentLabel.ts`, outside A0's
  module set).

## 3. Harness runtime (drivers)

### `apps/server/src/provider/Drivers/CodexDriver.ts` (17,881 B)

- **Needs:** Effect services (`ChildProcessSpawner`, `FileSystem`, `Path`,
  `HttpClient`), `@t3tools/provider-core/server` (driver, instance identity,
  managed provider, model catalog, maintenance resolver, snapshot settings,
  path expansion, event loggers, snapshot probe), server-local
  (`ServerConfig`, `ServerSecretStore`, `ServerEnvironment`, `CodexInstallation`,
  `CodexManagedTokenBroker`, `CodexProvider` app-server helper, `codexLaunchArgs`,
  `CodexHomeLayout`, `codexModelCatalog`, `CodexTextGeneration`,
  `orchestration-v2/Adapters/CodexAdapterV2`), `@t3tools/shared/HostProcess`,
  `@t3tools/contracts` (`CodexSettings`).
- **Decision: reuse as-is behind the local bridge** (strategy table: "Reuse
  instance-scoped catalogs, native Codex and Claude drivers and their event
  translation").

### `apps/server/src/provider/Drivers/ClaudeDriver.ts` (22,216 B)

- **Needs:** Effect services as above; `@t3tools/contracts` (`ClaudeSettings`);
  server-local (`ClaudeProvider` capabilities probe, `ClaudeModelCatalog`,
  `ClaudeCodeModelRoutes`, `ClaudeHome`, `ClaudeMaintenance`,
  `ClaudeResetCredits`, `claudeUsage(Limits)`, `ClaudeTextGeneration`,
  `orchestration-v2/Adapters/ClaudeAdapterV2`); the npm dependency
  `@anthropic-ai/claude-agent-sdk` `^0.3.321` is the session engine.
- **Decision: reuse as-is behind the local bridge.**

### `packages/provider-acp/src/server/adapter.ts` (565,066 B)

- **Needs:** `@t3tools/contracts` (the whole OrchestrationV2 event/provider
  vocabulary, approvals, user-input questions, runtime modes, MCP server
  records); `@t3tools/shared` (tool output/labels, grep parse, model
  equality, shell resolution, HostProcess, AgentScope); `effect` core +
  `effect/process/ChildProcessSpawner`; the workspace protocol package
  `effect-acp` (`errors`, `protocol`, `compat`); `diff` for structured file
  changes; sibling `mcpOverAcpBridge`, session runtime/config/terminal/elicitation
  modules in the same package; `@t3tools/provider-core/server/ProviderHost`.
  Package deps: `@t3tools/contracts`, `@t3tools/provider-core`,
  `@t3tools/shared`, `diff`, `effect` (+ dev `effect-acp`).
- **Decision: reuse as-is as the starting protocol-compatible adapter for
  DeepSeek Harness (`dsh` profile) and the Kimi ACP route** (strategy table;
  D3 consumes it first).

## 4. Runtime, lockfile and footprint facts

All facts read directly from the pinned tree (root `package.json`,
`pnpm-workspace.yaml`, `apps/web/package.json`, `apps/server/package.json`,
`pnpm-lock.yaml`).

| Fact | Value at the pin |
|---|---|
| Package manager | `pnpm@12.14.0` (`packageManager` in root `package.json`; no other lockfile present) |
| Node requirement (root) | `engines.node = 26.13.1` (exact pin) |
| Node requirement (server app) | `^22.16 \|\| ^23.11 \|\| >=24.10` |
| Lockfile | single root `pnpm-lock.yaml` (~1.1 MB); no per-app lockfiles |
| Version catalog | `pnpm-workspace.yaml` `catalog:` (effect 4.2.0, react/react-dom 19.3.0, react 19, tailwind 4.x, vite-plus, electron, clerk, expo, etc.) |
| Workspace layout | `apps/*` (desktop, docs, marketing, mobile, server, web), `packages/*` (35 packages incl. contracts, client-runtime, shared, provider-core, provider-acp, provider-acp-registry, effect-acp, effect-codex-app-server, source-control-*, secret-provider-*), `evals`, `infra/*`, `scripts`, `oxlint-plugin-t3code` |
| Web app deps | 76 top-level `dependencies` + 26 `devDependencies` (React 19, tiptap 3.x, dnd-kit, tanstack router/pacer, base-ui, clerk, effect, gt-react, katex, pdfjs, sql.js, zustand, tailwind 4 via vite) |
| Server app deps | 42 top-level `dependencies` + 22 `devDependencies` (claude-agent-sdk, cursor sdk, muse sdk, effect platform-node, node-pty, playwright-core, proper-lockfile, stream-json, undici, yauzl, zod; 20 workspace `@t3tools/*` packages) |
| Build tooling | `vite-plus` ("vp") wrappers; Rust `native/resource-monitor` (cargo, optional); `node-pty`, `sharp`, `esbuild` are the notable native builds (allowBuilds list in `pnpm-workspace.yaml`) |
| Entry points (root scripts) | `pnpm dev` → `node scripts/dev-runner.ts dev`; `dev:web`, `dev:server`, `dev:desktop` variants; `build` → `vp run --filter './apps/*' build`; `start` → server `t3`; `start:desktop` → electron |
| Server entry | `apps/server` bin `t3` → `dist/bin.mjs`; `scripts/dev.ts` for dev |
| Web entry | `apps/web` `vp dev` / `vp build` (vite) |
| Desktop entry | `apps/desktop` (Electron; `dist:desktop:win` NSIS packaging via `scripts/build-desktop-artifact.ts`) |
| Test entry | root `pnpm test` → recursive `vp test run`; per-package `vp test run` (vitest; browser tests via `@vitest/browser-playwright`) |

**Footprint estimate (labelled estimate, not measured):** a full workspace
install is on the order of 1.5-2.5 GB of node_modules across ~35 workspace
packages with several native builds. A minimal runtime slice for M4 (server +
web + contracts/client-runtime/shared/provider-core/provider-acp chain,
without mobile, marketing, docs, evals, source-control and secret-provider
packages) is estimated at roughly 400-700 MB installed with Node 22/26 and
pnpm 12. Cold-start of the packaged server + web bundle is unmeasured; slice A
of the runbook requires recording actual distribution size, cold start and
shutdown numbers once the C1/E1 integration packages it — the A0 spike gives
the WebView2-side numbers only (see the receipt).

## 5. Driver observation for D1-D3 (no credentials exercised)

Documented basis from reading the pinned driver sources. Nothing here was
executed live; A0 ran no driver. D1-D3 own the live round trips.

### What a "native-driver round trip" requires (all three)

1. **The harness binary/CLI on disk** (Codex CLI, Claude Code CLI, or the ACP
   agent executable), resolvable via driver settings (`binaryPath`, with
   `~` expansion) or a managed install.
2. **The account's home/config directory and env** (`CODEX_HOME`,
   `CLAUDE_CONFIG_DIR`, per-instance shadow homes), with credentials in the
   harness's own auth store (`auth.json` for Codex; Claude sign-in token or
   `CLAUDE_CODE_OAUTH_TOKEN`/API key env; ACP agents authenticate themselves).
3. **A child-process spawner** (Effect `ChildProcessSpawner`) to run the
   protocol process over stdio.
4. **The orchestration-v2 adapter contract**
   (`packages/provider-core/src/server/ProviderAdapter.ts`, `ProviderAdapterV2`):
   the driver exposes an `orchestrationAdapter` that turns CLI/SDK traffic into
   scoped thread/turn events (and back: send, approve/answer, interrupt,
   resume). That event translation is what our local bridge forwards.
5. **Native identity:** every native thread/turn ID is scoped by instance
   (`acpScopedNativeId(instanceId, nativeId)` pattern; continuation group keys
   per driver) so two instances of the same harness never share sessions.

### Codex (`CodexDriver.ts` + `CodexAdapterV2`)

- **Session start:** driver `create` runs in two modes. `config.setupMode ===
  "managed"` delegates to `makeManagedCodexProvider` (npm package
  `@openai/codex`, mise tool `codex`, native update channel
  `https://releases.openai.com/codex/channels/latest`). Otherwise a
  bring-your-own `binaryPath` config is expanded, a per-instance **shadow
  home** is materialized (`resolveCodexHomeLayout`,
  `materializeCodexShadowHome`, `codexHomeLaunchArgs`), and the process
  environment is merged (`mergeProviderInstanceEnvironment`).
- **Protocol:** the Codex **app-server JSON-RPC** protocol, implemented by the
  workspace package `packages/effect-codex-app-server` (`client`, `rpc`,
  `protocol`, `schema`, `replay`, `errors`; an OpenAPI generator keeps the
  schema synced, `record:codex-replay` fixtures exist for tests). Requests
  like `account/rateLimitResetCredit/consume` are ordinary app-server RPCs;
  the adapter wraps thread/turn lifecycle into OrchestrationV2 events.
- **Events:** snapshot-driven — `makeManagedServerProvider` publishes provider
  snapshots (models via `applyCodexModelCatalog`, usage limits via
  `probeCodexUsageLimits`, maintenance/version advisories); auth.json writes
  are watched (debounced 250 ms) to invalidate the app-server client and
  refresh; usage-limit callbacks feed `snapshot.applyUsageLimits`.
- **Round trip needs:** `codex` binary, `CODEX_HOME` with a logged-in
  `auth.json`, spawn rights, and the app-server client. Restarting the
  app-server client is safe: state lives in `CODEX_HOME`, and resume keys off
  the continuation identity (`codexContinuationIdentity(homeLayout)`).

### Claude (`ClaudeDriver.ts` + `ClaudeAdapterV2`)

- **Session start:** driver kind `claudeAgent`; merges the process
  environment with Claude-specific rules (`mergeClaudeProcessEnvironment`),
  resolves the config dir (`resolveClaudeHomePath`, honors `homePath` and
  `CLAUDE_CONFIG_DIR`; packaged servers run from `$HOME` so cwd-scoped `claude`
  wrappers are avoided), and builds the orchestration adapter with
  `createClaudeAdapterV2`, which drives `@anthropic-ai/claude-agent-sdk`
  (query protocol `"claude-agent-sdk.query"`, ~701 KB adapter).
- **Events:** capabilities probe (`probeClaudeCapabilities`) cached per
  binary+HOME with a 5-minute TTL and last-good fallback; successful probes
  record model routes (`makeClaudeCodeModelRoutes`) so turns never target
  model slugs the backend rejects; usage/reset-credit reads require explicit
  usage access; workspace rescans queue on `onSessionInit`.
- **Round trip needs:** the `claude` CLI binary, an authenticated account
  (saved OAuth sign-in in the config dir or `CLAUDE_CODE_OAUTH_TOKEN`/API key
  env), the `@anthropic-ai/claude-agent-sdk` npm package (already a server
  dependency), spawn rights. Resume happens by native session ID through the
  SDK; model changes apply on the next eligible turn (version-specific
  behavior noted in the milestone doc for D2 to verify).

### ACP adapter (`packages/provider-acp/src/server/adapter.ts`)

- **Session start:** `makeAcpAdapterV2` builds a `ProviderAdapterV2` over an
  ACP agent process speaking `"acp.ndjson-jsonrpc"` (workspace package
  `effect-acp` handles protocol/compat/errors). Lifecycle: `initialize`
  handshake (capability flags from `initializeResult`, incl. image prompts)
  → `session/new` or `session/load` (resume by native ID) → `session/prompt`
  per turn; prompts are held until the agent is idle (`sendPromptWhenIdle`,
  `isAgentBusyPromptError` = the occupied-session case D3 must record).
- **Events:** inbound `session/update` notifications project into turn items —
  tool calls with structured file changes (diff patches via `diff`), plan
  artifacts, subagent sessions (`AcpSubagentSessionEvent`), web search
  results, citations, token usage per turn; `session/request_permission`
  maps to approval requests with explicit option selection and auto-approve
  fallback; MCP exposure bridges through `mcpOverAcpBridge`.
- **Flavors:** `AcpAdapterV2Flavor` customizes per-agent behavior; the
  registry (`packages/provider-acp-registry`, e.g. `kimiAcp.ts`) supplies
  agent definitions. D3's DeepSeek `dsh` profile rides this adapter first;
  the official stdio SDK JSON-RPC service is the documented fallback.
- **Round trip needs:** the ACP agent executable + its own auth/profile, spawn
  rights, and capability negotiation — no shared auth store with us; the
  adapter records native IDs scoped by instance for resume.

## 6. Historical A0 spike runtime record

This section records the retired A0 proof and is not an active launch or package
instruction. The spike window and its standalone HTML/CSS/JS have been removed;
the shared `M4Bridge` now serves only the M4 desktop workspace.

- Windows host bridge at the time of A0: WPF `M4HostWindow` + `M4Bridge` +
  `M4BridgeCoordinatorEcho` in `src/Desktop/M4/Host/`, hosting the historical
  `integrations/t3/host/spike/index.html` in WebView2. `M4HostWindow` and the
  spike assets are retired.
- WebView2 SDK pinned `Microsoft.Web.WebView2 1.0.4370.26` (PackageReference,
  restored from nuget.org into `F:\Tools\nuget-packages` via
  `NUGET_PACKAGES`), matching the installed Evergreen runtime
  158.0.4370.45 found on this machine (registry
  `HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients`).
- Historical entry point: `Desktop.exe --m4-host` once opened the spike window.
  That switch now exits with a retired-switch message and status 2; no tool
  button launches it.
