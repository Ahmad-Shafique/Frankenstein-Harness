# Frankenstein Harness

A Windows-first desktop harness that runs several AI coding agents side by side
behind one planner, with a review inbox on the desktop, in the browser and on
Android.

You plan. Workers run. You review each result once, on whichever device you are
holding.

> Not a finished product. Milestone 4 is in progress; see [Current state](#current-state).

---

## Milestones

| | What it added |
| --- | --- |
| **M0** | Offline model catalog, builder resumption, repository baseline |
| **M1** | Background fixture, durable direction, coordinator recovery over a Windows named pipe, tray dashboard |
| **M2** | Scheduling, queue and verified Git integration with candidate repair |
| **M3** | Model switching mid-run, draft and steering handoff to the successor, unattended builds and handoffs |
| **M4** *(in progress)* | Review inbox, visual redesign, five harness routes, Android companion, cross-device review |

Per-milestone detail: [`docs/checkpoints/`](docs/checkpoints) ·
[M3](docs/MILESTONE-3.md) · [M4](docs/MILESTONE-4.md)

---

## Current state

**Milestone 4.** 20 acceptance rows: **1 accepted**, **16 partial**, **3 open/owned**.

The five Linux contract suites (`bash eng/verify-linux.sh`) report **252 default /
503 M4 contract / 58 thread / 37 reading / 78 environment** checks (928), plus the
desktop UI asset check, package guards and the wave-demo guard. `bash eng/verify-all.sh`
adds the M4 xUnit suite, cross-device, Android, driver-vector, browser, accessibility and
link/evidence checks. These prove individual contract-tested modules, not a
finished end-to-end product slice: some partial rows still need code and
integration, while others need Windows, Android hardware, accounts, remote
services or push delivery.

What the latest wave actually changed, with numbers: [`docs/demo/W2.md`](docs/demo/W2.md).

Register: [`docs/MILESTONE-4.md`](docs/MILESTONE-4.md) · gaps: [blocked closure](docs/evidence/milestone-4/COORDINATOR/LOG.md#blocked-closure-and-stopping-point)

---

## Install and try it

Requires Windows 10/11 x64, the .NET 9 Desktop Runtime and WebView2 Runtime. The
M4 workspace is the only interactive desktop shell, and its UI is bundled beside
`Desktop.exe` in the portable package.

```powershell
# from the repository root
& ./eng/verify.ps1 -Scope Quick -Milestone M1
& ./eng/start-fixture.ps1
```

Then open the tray icon and use the dashboard:

- `/goal <text>` — start or revise a fixture run
- plain text — record direction in the active run
- `/status`, `/help`

The fixture runs 20 checkpoints with no network and no accounts, so it is safe to
try. Closing the M4 workspace hides it to the notification area; the separately
started coordinator continues to the end of the run.

Building the package needs the .NET 9 SDK pinned in `global.json` (9.0.300):

```bash
# any host, including Linux — produces the Windows archive
bash eng/package-linux.sh --evidence-dir ./artifacts/package
bash eng/verify-package-contents.sh ./artifacts/package/FrankensteinHarness-0.1.0-preview.1-windows.zip
```

The internal identity change is breaking for existing local instances. New
launches use `FrankensteinHarness.Fixture.*` pipes and
`%LOCALAPPDATA%\FrankensteinHarness\fixture`; old `CustomHarness` pipe clients
and `%LOCALAPPDATA%\CustomHarness\fixture` state are not dual-read or migrated.
Android's package ID also changed to `com.frankensteinharness.mobile`, so Android
keeps the previous install and its private data separately. The existing
`customharness://` notification scheme remains the M4/1 wire contract.

> WebView2, the tray shell and native keyboard/scaling behaviour are Windows-only
> facts. Compiling on Linux proves nothing about them; every desktop visual and
> runtime check is recorded as `PENDING-WINDOWS`.

Environment setup is a script and a pinned SDK — no installer, and no cloud
dependency for the fixture.

Deeper operations — verification scopes, providers, planning commands, dispatch
and text edits — are in [`docs/OPERATIONS.md`](docs/OPERATIONS.md).

---

## Contributing

Read [`AGENTS.md`](AGENTS.md) first: it is the instruction chain for both human
and AI contributors.

- **Engineering standard** — dependencies point inward, one observable outcome per
  change, a failing test before a behaviour fix, a persisted revision and resume
  step after it. Details: [cross-harness features](docs/CROSS-HARNESS-FEATURES.md#engineering-standard-for-every-feature).
- **Build work** — use the installed `$software-build` skill to plan or continue.
  Workers leave uncommitted work on an isolated lane; only the coordinator
  gates, merges and pushes.
- **Keep evidence compact.** Store text and JSON summaries in the repository;
  keep full captures, traces, bundles and videos in CI artifacts or release
  attachments. Follow [the evidence policy](docs/EVIDENCE-POLICY.md).
- **Run the gate before pushing:** `bash eng/verify-all.sh` (Linux or Bash on
  Windows), or `./eng/verify.ps1 -Scope All` (Windows). The fast Linux gate is
  `bash eng/verify-linux.sh`.

The extension architecture is being migrated toward adding providers and
commands without edits to the scheduler, journal schema or dashboard layout.
That is not yet a current guarantee: the `ProviderKind` enum and direct
command-specific dispatch in `FixtureJournal` remain. See the [extension architecture](docs/CROSS-HARNESS-FEATURES.md#extension-architecture-and-proof-of-ease).

---

## Where the ideas came from

This harness is assembled from what worked in other AI coding tools. The
[capability table](docs/CROSS-HARNESS-FEATURES.md#capabilities-and-acceptance)
names the source of every borrowed capability:

- **Claude Code** — stale-edit detection, scoped undo, resumable sessions
- **OpenCode** — tool registry and permissions, bounded context, editor and headless clients
- **DeepSeek Harness** — inspectable usage and cost, context compaction, isolation and credential mediation
- **ZCode** — independent goal review, saved workflows and schedules, extension manifests
- **Kimi** — artifact-level steering, searchable sessions and project memory
- **Grok Bot** — attention routing, sandboxing and credential handling
- **Antigravity** — plan and artifact walkthroughs, browser and computer assistance
- **Docker** — execution isolation backend, larger tool catalogs
- **Addy Osmani / Robert C. Martin / Geoffrey Huntley** — the engineering discipline the features are held to

None of these are vendored. Nothing is copied wholesale; each capability is
reimplemented against this harness's own contracts and must pass its own evidence
row before it counts.
