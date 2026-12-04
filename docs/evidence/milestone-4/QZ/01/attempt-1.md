# QZ · ZCode capability probe · attempt 01 · read-only inventory & doc qualification

## 1. Assignment & Worker Takeover Record

| Field | Recorded value |
|---|---|
| Card / attempt | **QZ / 01** (Milestone 4, plan revision `M4-plan-r5`, feeds **D5 / M4-10**) |
| Assignee & host | ZCode worker 6, Windows 10/11 x64 (`win32 10.0.26300 x64`), worktree `F:\Harnesses\m4-QZ-01` |
| Base SHA / contract SHA | **`25b8100`** (`Issue M4 wave-1 claims`, atop `6d5e513` `M4-plan-r5`) / contract SHA: `—` (independent wave-1 probe; K0 runs in parallel) |
| Branch / reserved paths | `m4/QZ-01` / write area strictly `docs/evidence/milestone-4/QZ/01/` (receipts only) |
| Probe date & mode | `2026-12-04` (local timestamp `2026-12-04T09:12:14+06:00`) · strictly read-only inspection against installed external product; zero ZCode processes terminated/restarted; zero credentials read or exercised |
| Screenshot note | Skipped full-screen capture because the active host display contains the user's live ZCode session with unrelated session/workspace content |
| State | **Read-only discovery complete; live disposable-task probe parked on external account/pairing authorization & programmatic-access gate** |

### Worker takeover record

| Record | Details |
|---|---|
| Assignment | QZ / 01 · ZCode worker 6 · base `25b8100` (`M4-plan-r5`) · contract `—` · exclusive write area `docs/evidence/milestone-4/QZ/01/` · no predecessor attempt |
| Recoverable work | Branch `m4/QZ-01` in `F:\Harnesses\m4-QZ-01` containing `docs/evidence/milestone-4/QZ/01/attempt-1.md` and `docs/evidence/milestone-4/QZ/01/probe-steps.md` |
| Current result | Completed (1) vendor documentation qualification across 10 official pages (`zcode.z.ai/en/docs/*`), (2) read-only installed-product inventory confirming **ZCode 4.1.2 (`4.1.2.11125`)** upgraded from 4.0.0, (3) capability mapping for Remote Control vs Bot Channel vs local surfaces, and (4) D5 route recommendation, blockers, and executable `probe-steps.md`. Remaining blocked check: live disposable-task round-trip, reconnect, and contention drill once user approves/provisions a test account + pairing and confirms the driving mechanism. |
| Runtime state | Installed live desktop `F:\Users\Daemon\AppData\Local\Programs\ZCode\ZCode.exe` (`4.1.2.11125`, untouched; 20 `ZCode` + 2 `zcode-runtime-host` processes observed read-only). No disposable tasks created, no tokens read, no remote control or bot channel toggled, no pending side effects. |
| Transfer | Integration owner verifies `m4/QZ-01` commit and receipts, updates `docs/checkpoints/M4-ASSIGNMENTS.md`, and gates **D5** on K0 + user unblock of QZ live probe steps. |

---

## 2. Installed-Product Inventory (Read-Only)

### 2.1 Version Evidence (Actual Installed Version vs Plan Assumption)

**Key version finding:** `docs/MILESTONE-4.md` and `docs/checkpoints/M4-ASSIGNMENTS.md` reference **ZCode 4.0.0**, whereas the product actually installed on this host at `F:\Users\Daemon\AppData\Local\Programs\ZCode` on `2026-12-04` is **ZCode 4.1.2 (`4.1.2.11125`)**, matching the latest release advertised on `https://zcode.z.ai/en/docs/install`. Evidence on disk confirms the installation previously ran `4.0.0` and updated to `4.1.2` on `2026-12-03`.

| Artifact path | Evidence / recorded version string |
|---|---|
| `F:\Users\Daemon\AppData\Local\Programs\ZCode\ZCode.exe` | PE `VersionInfo`: `ProductName = ZCode`, `ProductVersion = 4.1.2.11125`, `FileVersion = 4.1.2.11125`, `FileDescription = ZCode`, `CompanyName = ZCode` (file timestamp `2026-11-30`, directory updated `2026-12-03`) |
| `F:\Users\Daemon\AppData\Local\Programs\ZCode\resources\app.asar` (`package.json`, read in-memory only) | `name = "@zcode/desktop"`, `version = "4.1.2"`, `productName = "ZCode"`, `description = "ZCode Desktop App"`, `author = "ZCode <dev@zcode.z.ai>"` |
| `F:\Users\Daemon\AppData\Local\Programs\ZCode\resources\app-update.yml` | `provider: generic`, `updaterCacheDirName: "@zcodedesktop-updater"`, publisher `CN=北京智谱华章科技股份有限公司` |
| `C:\Users\Daemon\AppData\Local\@zcodedesktop-updater\pending\update-info.json` | `fileName = "ZCode-4.1.2-win-x64.exe"`, `isAdminRightsRequired = false` (timestamp `2026-12-03`) |
| `C:\Users\Daemon\.zcode\v2\runtime\provider\windows-x86_64\` | Contains both `4.0.0` and `4.1.2` subdirectories (confirming prior 4.0.0 runtime and upgrade to 4.1.2) |
| `F:\Users\Daemon\AppData\Local\Programs\ZCode\resources\glm\.node-bundle-meta.json` | `runtime = "electron-node"`, `entry = "zcode.cjs"`, `platform = "win32-x64"`, `source = "apps/zcode-cli/packages/cli/dist/zcode.cjs"` |
| `F:\Users\Daemon\AppData\Local\Programs\ZCode\resources\tools\cua-helper\package.json` | `name = "@zcode/zcode-cua-helper-runtime"`, `version = "0.6.6"`, `main = "dist/windows-helper.js"` |

### 2.2 Running Process Inventory (Read-Only Snapshot; Zero Processes Modified)

Observed via `Get-Process` (name, PID, and executable path only; command-line arguments intentionally not queried to avoid exposing any session tokens):

| Process name | Count | Observed PIDs | Executable path |
|---|---|---|---|
| `ZCode` | 20 | `1968, 2576, 3516, 3716, 4124, 5712, 10328, 10976, 11304, 13100, 14736, 15724, 15940, 16336, 16632, 17088, 17252, 17552, 17844, 19864` | `F:\Users\Daemon\AppData\Local\Programs\ZCode\ZCode.exe` |
| `zcode-runtime-host` | 2 | `8000, 20484` | `F:\Users\Daemon\AppData\Local\Programs\ZCode\resources\tools\runtime-host\zcode-runtime-host.exe` |

### 2.3 Locally Visible Integration Config & State Surfaces (Paths Only; Contents Redacted / Not Read)

All user-data and credential-bearing files below were inspected via directory listing only. **No token, API key, credential, bot config, or user-setting file contents were read or printed.**

- **Bot Channel config & state (under `C:\Users\Daemon\.zcode\v2\`):**
  - `C:\Users\Daemon\.zcode\v2\bot-config.v3.json` (33 bytes — contents not read / redacted)
  - `C:\Users\Daemon\.zcode\v2\bot-state.v3.json` (33 bytes — contents not read / redacted)
- **Account, provider & desktop settings (under `C:\Users\Daemon\.zcode\v2\`):**
  - `C:\Users\Daemon\.zcode\v2\credentials.json` (3,506 bytes — contents not read / redacted)
  - `C:\Users\Daemon\.zcode\v2\credential-source` (3 bytes — contents not read / redacted)
  - `C:\Users\Daemon\.zcode\v2\provider_config.json` (2,103 bytes — documented in `zcode.z.ai/en/docs/configuration` as `~/.zcode/v2/provider_config.json`, polled 1/sec; contents not read / redacted)
  - `C:\Users\Daemon\.zcode\v2\setting.json` (2,857 bytes — contents not read / redacted)
  - `C:\Users\Daemon\.zcode\v2\onboarding-record.json` (640 bytes — contents not read)
  - `C:\Users\Daemon\.zcode\v2\telemetry-state.json` (96 bytes — contents not read)
  - `C:\Users\Daemon\.zcode\v2\certs\`, `logs\`, `crash\`, `runtime\provider\windows-x86_64\{4.0.0,4.1.2}\`
- **Desktop & CLI task/session persistence stores (paths only; NOT queried):**
  - `C:\Users\Daemon\.zcode\v2\tasks-index.sqlite` (+ `-shm`, `-wal`)
  - `C:\Users\Daemon\.zcode\cli\config.json` (107 bytes — referenced in vendor FAQ; contents not read / redacted)
  - `C:\Users\Daemon\.zcode\cli\db\db.sqlite` (+ `-shm`, `-wal`)
  - `C:\Users\Daemon\.zcode\cli\{agents,artifacts,log,memory-diagnostics,node-fallback,plugins,rollout}\`
  - `C:\Users\Daemon\.zcode\workspace\*`
- **Electron userData & updater directories:**
  - `C:\Users\Daemon\AppData\Roaming\ZCode\` (`lockfile`, `.updaterId`, `zcode-data-size-telemetry.json`, `rum-electron-store\`, `session\`)
  - `C:\Users\Daemon\AppData\Local\@zcodedesktop-updater\` (`current.blockmap`, `installer.exe`, `pending\`)
- **Bundled static app config (inside install dir, non-secret):**
  - `F:\Users\Daemon\AppData\Local\Programs\ZCode\resources\config\default.json` (feedback & community links only)
  - `F:\Users\Daemon\AppData\Local\Programs\ZCode\resources\config\provider\zcode-builtin.json`

### 2.4 CLI, URI Scheme, Named-Pipe & Local Socket Inventory (Paths / Ports Only)

| Surface type | Observed path / endpoint | Documented external API? |
|---|---|---|
| Public CLI on `PATH` | None (`where.exe zcode`, `zcode-cli`, `glm` all returned not found; `C:\Users\Daemon\.zcode\preinstalled-tools\production\bin\` contains only document/helper shims `pandoc`, `pdf*`, `qpdf`, `zcode-python`, `zcode-soffice`) | **No** — vendor docs document no standalone CLI |
| Bundled internal CLI script | `F:\Users\Daemon\AppData\Local\Programs\ZCode\resources\glm\zcode.cjs` (15,913,634 bytes; `electron-node` bundle built from `apps/zcode-cli/packages/cli/dist/zcode.cjs`) | **No** — internal desktop runtime artifact; not invoked |
| Bundled helper executables | `F:\Users\Daemon\AppData\Local\Programs\ZCode\resources\tools\runtime-host\zcode-runtime-host.exe` (`180,120` bytes), `zcode-installer-process-helper.exe`, `F:\Users\Daemon\AppData\Local\Programs\ZCode\resources\preinstalled-entry-shim\zcode-preinstalled-entry-shim.exe` (`159,640` bytes) | **No** — internal Electron/runtime helpers |
| Windows URI protocol | `HKEY_CURRENT_USER\Software\Classes\zcode` (`URL Protocol` set) -> `"F:\Users\Daemon\AppData\Local\Programs\ZCode\ZCode.exe" -- "%1"` | **No** — deep-link launch handler only; no documented task-control URI schema |
| Active Windows named pipes | `\\.\pipe\zcode-official-11304-a313a317ac68c8e2`<br>`\\.\pipe\zcode-runtime-6fb04496-131c-4577-8132-275e548b9609`<br>`\\.\pipe\zcode-runtime-bbc77137-5a10-48fb-b401-d0932b97e3c1`<br>`\\.\pipe\zcode-node-repl-browser-86a0a1ae-ad25-41c6-a92e-b780284bc282`<br>`\\.\pipe\zcode-node-repl-cb1372a0-5a8d-43f8-88e7-3f94a71571d1`<br>`\\.\pipe\zcode-node-repl-fe4f8815-d644-4eea-a065-eb48d4ccc834` | **No** — undocumented internal IPC pipes between Electron, `zcode-runtime-host`, and `node-repl-host` |
| Active localhost TCP listener | `127.0.0.1:47821` (owned by `ZCode`, PID `16632`) | **No** — undocumented internal localhost socket; intentionally not probed |

---

## 3. Vendor Documentation Findings (Accessed `2026-12-04`)

### 3.1 Sources Accessed

| Page | URL | Access date | HTTP status | Key relevance |
|---|---|---|---|---|
| Remote Control | `https://zcode.z.ai/en/docs/remote-control` | `2026-12-04` | 200 OK | Primary official remote surface, pairing, task actions, reconnect, contention |
| Bot Channel | `https://zcode.z.ai/en/docs/bot-channel` | `2026-12-04` | 200 OK | Telegram / WeChat (Weixin) / Feishu & Lark channels, slash commands, yolo-mode lock, contention |
| Connect Models (Configuration) | `https://zcode.z.ai/en/docs/configuration` | `2026-12-04` | 200 OK | Unified Z.ai sign-in, China vs Global regions, plans, `~/.zcode/v2/provider_config.json` |
| Q&A / FAQ | `https://zcode.z.ai/en/docs/qa` | `2026-12-04` | 200 OK | Free desktop app + own plan/API key, Start Plan official-app restriction (`405`/`3012`), `~/.zcode/cli/config.json` |
| Task Management | `https://zcode.z.ai/en/docs/task-management` | `2026-12-04` | 200 OK | Task filter views, running/unread/archived/pinned states, right-click copy **session ID** |
| Remote Development | `https://zcode.z.ai/en/docs/remote-development` | `2026-12-04` | 200 OK | SSH/WSL/Docker remote service vs Remote Control boundary; HTTP proxy bypass for Web Remote Control |
| Safety Confirmation | `https://zcode.z.ai/en/docs/safety-confirm` | `2026-12-04` | 200 OK | Ask before changes / Autonomous / Full access / Plan modes; permission card vs 5-min question timeout |
| Install | `https://zcode.z.ai/en/docs/install` | `2026-12-04` | 200 OK | Release v4.1.2, Electron 44 / Chromium 152, Windows close-to-tray, no standalone CLI |
| ADE Tools | `https://zcode.z.ai/en/docs/ADE-tools` | `2026-12-04` | 200 OK | Confirms both Remote Control & Bot Channel drive an existing desktop session |
| Automations | `https://zcode.z.ai/en/docs/automations` | `2026-12-04` | 200 OK | Explicitly notes automations are not shown in mobile remote-control interface |
| Changelog (checked) | `https://zcode.z.ai/en/docs/changelog` | `2026-12-04` | 404 Not Found | Referenced in sidebar nav; returned 404 at access time |

### 3.2 Remote Control (`zcode.z.ai/en/docs/remote-control`)

- **What it provides:** A vendor-hosted mobile browser web interface that views and drives the running ZCode desktop (including its connected Local, SSH, WSL, and Docker projects). The phone/browser runs no local agent; the desktop remains the mandatory execution entry point. Explicitly states: *"There is no app to install — official access is a web page in your phone's browser. Third-party mobile apps are not official."*
- **Prerequisites (account, region, plan, host):**
  - Same ZCode / Z.ai account signed in on both desktop and mobile browser; **Account region must match** (English UI -> Z.ai Global; other languages -> Z.ai China `zchat.z.ai`; ZCode supports only one signed-in identity at a time).
  - No specific paid plan tier is required by the Remote Control doc itself; ZCode desktop is free (`qa` Q7), while model execution requires a configured Coding Plan (Start/Lite/Pro/Max/Team) or API key (`configuration` / `qa`). Note: `qa` Q11 restricts the free Start Plan strictly to the official ZCode app (other tools trigger suspension errors `405`/`3012`).
  - ZCode desktop must be running and online, with model setup completed; remote projects (SSH/WSL/Docker) must first be connected on desktop.
- **Pairing / authentication flow:**
  1. Desktop sidebar bottom-left phone icon -> **Mobile remote control** (sign in if prompted).
  2. Panel displays: (1) Connection status, (2) **Stop** (ends remote access & clears auto-restore), (3) **Copy link**, (4) Bot Channel entries & **Manage bots**; plus **Pull mobile logs** when a phone is connected.
  3. Scan QR code or click **Copy link** and open in browser. Docs emphasize: *"The QR code and link only locate your computer; they are not sign-in-free credentials."*
  4. If not signed in on browser, page shows **"Sign In To Continue"** -> select matching Account region -> **"Authorize in browser"** -> complete browser OAuth -> connection resumes.
  5. **"Choose a computer"** lists account computers under Online/Offline (and individual connections if multiple exist on one machine).
  6. No public hosted URL pattern or developer API endpoint is documented on the page.
- **Exact actions exposed:**
  - **List / discover computers & tasks:** Choose online computer; browse Task Home mirroring the desktop sidebar (pinned tasks, projects, other tasks, search, unread/running/needs-attention indicators) with 4 filter views (**By project**, **By group**, **Recently updated**, **Unread**).
  - **Select existing desktop task:** Open any existing desktop task to view replies, steps, and results. Picking a task on phone does **not** switch the desktop's active task view.
  - **Send follow-up / control run:** Type follow-up messages into the chat composer (follow-ups sent while running follow the current interaction mode); respond to **permission requests and questions in their card**; press **Stop** to halt generation for the current task only (separate from stopping remote access).
  - **Create projects / tasks:** Start **New task** (with project check, and *"whatever model and permission options the page currently offers"*) or **New project** on desktop-connected devices (including directories the desktop has not yet opened, or restoring via **Add to sidebar**).
  - **Observe code & runtime panels:** Side drawer (**New tab**) exposes **Files**, **Terminal**, and **Review** (code changes/diffs) against the project's actual runtime (Local/SSH/WSL/Docker).
  - **Settings & limits:** Bottom settings entry exposes only model/Agent settings open to the phone; Remote devices, Data sync, SSH/WSL/Docker creation, remote credentials/installs, and Automations remain desktop-only.
- **Reconnect & contention behavior:**
  - Closing the desktop panel hides it only (remote access remains active); clicking **Stop** turns off remote access and clears auto-restore.
  - **Auto-restore:** *"If remote control was on before the app restarted: It can come back automatically after sign-in and workspace restore; you do not have to toggle it every time."*
  - Desktop quit/sleep or phone backgrounding/network blips drop access temporarily while tasks may keep running; the page attempts to reconnect and resync (reopening the page may auto-reconnect to the last computer; stale/invalid links require a fresh QR/link).
  - **Controller contention (exact single-controller lock):** *"The same connection is taken by another phone or tab: One connection keeps one phone controller at a time. Close the extra pages, then retry on the page you want to use."*

### 3.3 Bot Channel (`zcode.z.ai/en/docs/bot-channel`)

- **What it provides:** Bridges an external chat app (**Telegram**, **WeChat / Weixin** via OpenClaw, or **Feishu / Lark**) to the running ZCode desktop so users can dispatch and follow up on desktop tasks via chat messages and slash commands. Slack, Discord, WeCom, and generic custom webhooks/HTTP APIs are **not** supported or documented.
- **Prerequisites:**
  1. Working model configured in ZCode desktop (bot reuses desktop model settings; no Z.ai account sign-in is explicitly stated as a prerequisite on the Bot Channel page, though model credentials/account are needed for execution).
  2. Target project already opened in ZCode desktop (bot can only access existing open workspaces, optionally restricted via **Project access: All projects** vs **Selected projects**).
  3. Chat app account and desktop network reachability to the chat service (e.g., `api.telegram.org`).
- **Pairing / binding flows (Desktop -> Mobile remote control -> Manage bots -> New bot):**
  - **Telegram (long polling):** Create bot with `@BotFather` (`/newbot`) -> paste HTTP API token into **Link bot** -> Save -> send `/bind <6-char-code>` in a private chat with the bot (code expires in 30s, auto-renews while panel is open; initial `/start` returns expected `"Unknown command: /start"` pre-binding) -> status `"Telegram long polling is running."`
  - **WeChat / Weixin (OpenClaw):** Scan QR (valid 120s, no auto-refresh) -> tap Connect -> send first message -> `"Weixin bot is active."` One WeChat account = one OpenClaw (new bind releases old).
  - **Feishu / Lark (WebSocket):** Scan QR -> create agent app on developer platform (ZCode receives App ID/App Secret) -> open app -> send `/bind <6-char-code>` in **private chat** (group bind refused) -> `"Feishu WebSocket is running."` Group usage requires admin scope `im:message.group_msg` (optional `im:chat.members:read`) and per-group enablement under **Bound groups**.
  - **Unbind:** Takes effect immediately without confirmation. Tokens are stored locally on the computer (`C:\Users\Daemon\.zcode\v2\bot-config.v3.json` observed on disk).
- **Exact actions exposed (slash commands & chat messages):**
  - `/project` — list and switch among allowed open workspaces.
  - `/task` — *"lists recent tasks in the current workspace, and after you pick one, your next messages continue that task"* (applies to existing workspace tasks, not solely bot-created tasks).
  - `/new`, `/clear` — start a fresh task draft without touching existing tasks.
  - Plain chat message — send instruction or follow-up to the selected task; replies and changed-files/Undo sync to the desktop task list.
  - `/status` — report current workspace, model, task, and run state.
  - `/model` — pick provider and model from desktop settings.
  - `/think` — change thinking level (`low` / `medium` / `high` / `max`).
  - `/reply` — set reply detail on Telegram/WeChat (`Standard` = agent messages, `Full` = adds tool-call progress, `Summary` = final result only; Feishu/Lark always uses live **Streaming card**).
  - `/stop` — stop the currently running task.
  - `/cancel` — dismiss current menu or question.
  - `/reconnect` — reattach a disconnected remote workspace.
  - `/help` — command guide; Feishu groups add `/enable`, `/disable`, `/history on|off`.
  - **Questions vs approvals:** Ordinary agent questions render as interactive buttons (Telegram/Feishu) or numbered menus (WeChat), answered with `"Question response submitted."` **Approvals are NOT supported:** bot tasks are **hard-locked to `yolo` mode** (equivalent to desktop **Full access**; `/mode` returns a locked notice).
- **Reconnect & contention behavior:**
  - **In-flight contention (hard reject, no queue):** *"While a task runs, new plain messages and /new, /project, /model, and /think get 'The current task is still running' and are not queued. Wait for it to finish, or send /stop first."* Only `/status`, `/stop`, `/reply`, `/help`, and pending-question responses are accepted mid-run.
  - **Cross-controller / group caveats:** WeChat enforces one OpenClaw per account (new bind releases old). Feishu groups share workspace files and warn concurrent requests can edit the same files.
  - **Disconnect / deleted task:** Desktop closed or PC asleep -> bot stops replying until ZCode returns. Disconnected remote workspace -> `/status` reports it; `/reconnect` reattaches before resending. Deleted task -> bot silently starts a new task (`"I created a new task for you"`).

---

## 4. Capability Mapping for Milestone 4 (QZ -> D5 / M4-10)

| M4 / QZ Requirement | Candidate 1: **Remote Control** (official hosted web) | Candidate 2: **Bot Channel** (Telegram / Feishu / WeChat) | Candidate 3: **Undocumented Local IPC / CLI** (`zcode.cjs`, pipes, `127.0.0.1:47821`, SQLite) |
|---|---|---|---|
| **Official / ToS-safe surface** | **Yes for human browser use**; third-party programmatic driving is **unproven** (docs state third-party mobile apps are not official; no public API documented) | **Yes for chat-app use**, but no generic webhook/API exists. Crucially, ZCode holds the bot token (e.g. Telegram long polling as the bot); Telegram forbids bot-to-bot messaging, so Custom Harness cannot drive it via Telegram Bot API without a chat user-client/relay | **No** — undocumented internal Electron IPC / bundled CLI; FAQ Q11 warns Start Plan misuse via external tools causes `405`/`3012` suspension |
| **Task discovery & selection (existing desktop task)** | **Full match:** Choose computer -> desktop project/task sidebar, Search, 4 filter views (By project, By group, Recently updated, Unread), pinned/running/needs-attention indicators; does not disturb desktop's active task | **Partial match:** `/project` selects an already-open workspace (within Project access policy), `/task` lists recent tasks in that workspace and switches active chat binding to the chosen task | Not a supported control contract (`tasks-index.sqlite` exists locally but schema/locking is undocumented) |
| **Native task / session identity correlation** | Desktop exposes copyable **session ID** (`task-management` right-click menu). Whether Remote Control exposes the identical session ID in URL/payload is **unproven (needs live probe)** | `/status` reports workspace, model, task, run state; whether `/status` or `/task` exposes the exact desktop session ID is **unproven (needs live probe)** | N/A (unsupported) |
| **Send follow-up on existing desktop task** | Open task -> send in composer; updates same desktop task; follow-ups during a run follow current interaction mode | Select via `/project` + `/task` -> send plain message; syncs to desktop task list & Undo; **rejected while running** (`"The current task is still running"`, not queued) | N/A |
| **Observe progress & final result in both clients** | **Full match:** streaming chat steps/replies + Files, Terminal, and Review (diff) drawer on real runtime | **Partial match:** chat text/cards with `/reply` (`Standard`/`Full`/`Summary` or Feishu Streaming card); no file/terminal/diff drawer (desktop shows changed files/Undo) | N/A |
| **Model selection** | Exposed in new-task draft & phone-visible settings (exact scope in v4.1.2 needs live confirmation) | Explicit `/model` (provider + model from desktop settings) and `/think` (`low`/`medium`/`high`/`max`); blocked while task runs | N/A |
| **Approvals & permissions** | **Supported:** permission requests & questions appear as actionable cards in chat (honors desktop Ask / Autonomous / Full access modes) | **Severely limited:** **locked to `yolo` (Full access)** — `/mode` locked; zero permission approval routing; only ordinary agent questions are interactive | N/A |
| **Disconnect & reconnect recovery** | **Documented:** desktop panel close keeps remote on; app restart auto-restores after sign-in/workspace restore; mobile network drop auto-reconnects & resyncs; Stop clears auto-restore | **Documented:** desktop sleep/exit pauses bot; remote workspace drop recovered via `/status` + `/reconnect`; deleted task creates a new task instead of failing closed | N/A |
| **Controller contention** | **Explicitly documented single-controller lock:** one phone/tab controller per connection; second controller taking over blocks/evicts the first until extra pages close and retry — directly maps to M4-10 contention requirement | **Run-level contention only:** concurrent messages/switches rejected with `"The current task is still running"`; WeChat 1-to-1 OpenClaw release; Feishu shared-workspace file race warning | N/A |

---

## 5. Conclusion for D5

### 5.1 First Route to Exercise

1. **Primary route for D5 qualification:** **Official ZCode Remote Control** (`https://zcode.z.ai/en/docs/remote-control`) against the installed **ZCode 4.1.2 (`4.1.2.11125`)** desktop.
   - **Why first:** It is the **only** documented ZCode surface that simultaneously satisfies all M4-10 / `MILESTONE-4.md` requirements: listing/selecting arbitrary existing desktop tasks across projects without disturbing the desktop view, routing both permission/approval cards and questions, observing progress and Review diffs in both clients, auto-restoring after desktop restart/reconnect, and exhibiting deterministic **single-controller contention** ("one phone controller at a time").
   - **Critical caveat:** While Remote Control establishes the exact workflow, vendor docs currently expose it **only as a hosted mobile web page** behind same-account Z.ai browser OAuth — **no third-party programmatic API, SDK, or ACP adapter is documented**. D5 must therefore first resolve whether an authorized programmatic transport or vendor-approved hosted-surface integration exists before writing adapter code under `integrations/t3/drivers/zcode/`.
2. **Secondary / comparative fallback (only if Remote Control has no authorized programmatic path):** **Official Bot Channel** (Telegram or Feishu/Lark) — viable only if the integration owner explicitly accepts three documented degradations in the M4 acceptance register: (a) **locked `yolo` mode (no approval prompts)**, (b) **third-party chat-platform user/relay dependency** (since ZCode consumes the bot token itself, Custom Harness cannot send messages via standard Telegram Bot API), and (c) **no in-flight queuing or diff drawer**.
3. **Do NOT use:** Internal `zcode.cjs`, Windows named pipes (`\\.\pipe\zcode-*`), localhost port `127.0.0.1:47821`, or direct writes to `tasks-index.sqlite` / `cli\db\db.sqlite`. None are documented external APIs, and `qa` Q11 warns that using ZCode Start Plan credentials outside the official ZCode app can trigger account suspension (`405`/`3012`).

### 5.2 Proven vs Missing

- **Proven in QZ/01:**
  - Installed desktop binary & package metadata: **ZCode 4.1.2 (`4.1.2.11125`)** at `F:\Users\Daemon\AppData\Local\Programs\ZCode` (upgraded from 4.0.0 on `2026-12-03`), running live with `ZCode.exe` and `zcode-runtime-host.exe`.
  - Complete official documentation map (10 vendor pages accessed `2026-12-04`) for Remote Control, Bot Channel, authentication/regions/plans, task management, safety approvals, reconnect, and contention.
  - Confirmation that no public CLI (`zcode`/`zcode-cli`) or documented local API/ACP server ships with ZCode 4.1.2; local config files (`bot-config.v3.json`, `bot-state.v3.json`, `provider_config.json`, `credentials.json`, `tasks-index.sqlite`) and internal IPC pipes/ports exist solely as private app internals.
  - Exact disposable-task test protocol written in `docs/evidence/milestone-4/QZ/01/probe-steps.md`.
- **Missing / Unanswered Operations:**
  1. **No live authenticated probe executed yet** (strictly prohibited by read-only / no-credential-use rules for QZ/01).
  2. **Programmatic third-party access to Remote Control is unproven:** Exact hosted URL, wire transport, session-ID visibility, and whether third-party programmatic driving is permitted/supported by Z.ai remain open.
  3. **Live session-ID correlation is unproven:** Desktop right-click copy **session ID** has not yet been matched against a live Remote Control task handle or Bot Channel `/status` + `/task` output.
  4. **Live model picker, approval card, disconnect/reconnect, and single-controller takeover behaviors** on ZCode `4.1.2.11125` have not yet been observed end-to-end on a disposable task.

### 5.3 Blockers & Exact Unblock Criteria

| Blocker | Precise unanswered operation | Exact unblock criteria for D5 |
|---|---|---|
| **B1 · Authenticated Z.ai test account & user pairing approval** | Enabling **Mobile remote control** on the host ZCode `4.1.2` desktop and authenticating a second controller with the same Z.ai account & matching region (Global or China) via the QR / **Copy link** -> **"Authorize in browser"** OAuth flow (or approving a disposable Telegram/Feishu test bot for Bot Channel comparison). | User explicitly approves a live probe window, provides/authorizes the signed-in Z.ai account (and region), and toggles **Mobile remote control** on for a **separate disposable workspace & desktop task** (isolated from the user's live ZCode work). |
| **B2 · Authorized programmatic driving mechanism** | Driving an existing ZCode desktop task from the Custom Harness client (not merely a manual mobile browser) without violating Z.ai terms or reverse-engineering undocumented internal pipes/sockets. | Confirm one of: (a) a vendor-documented / approved programmatic Remote Control transport or authorized embedded webview bridge, (b) an integration-owner decision accepting Bot Channel's `yolo`-mode & chat-relay limitations, or (c) per `MILESTONE-4-RUNBOOK.md`, leave **M4-10** open with this exact third-party programmatic access gap documented while continuing independent M4 slices. |
| **B3 · Version drift note (`4.0.0` vs `4.1.2`)** | Plan text cites **ZCode 4.0.0**, while the installed host has auto-updated to **4.1.2 (`4.1.2.11125`)**. | Integration owner notes installed target is **ZCode 4.1.2 (`4.1.2.11125`)** when launching D5 so receipts match the actual runtime binary. |

Once B1 and B2 are resolved, run the step-by-step live procedure in [`probe-steps.md`](probe-steps.md) against a disposable ZCode task before implementing `integrations/t3/drivers/zcode/` in card **D5**.
