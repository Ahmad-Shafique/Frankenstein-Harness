# Milestone 4 host environment inventory · 4 December 2026

Recorded by the integration owner at build start (base `25b8100`). Facts here feed the D1–D5, H, N and P card claims. Re-verify before relying on a row; record changes in the ledger.

## Toolchain on this host

| Tool | State | Location / note |
|---|---|---|
| Git 2.56.1 | installed | `F:\Tools\Git` (via `F:\Tools\harness-env.cmd`) |
| .NET SDK 9.0.300 | installed | `F:\Tools\dotnet`; NuGet cache `F:\Tools\nuget-packages` |
| Node.js | **not installed** | A0/N0 install under `F:\Tools\` when needed (Drive-F rule) |
| JDK / Android SDK / adb | **not installed** | N0 owns the spec; install to `F:\Tools\jdk`, `F:\Tools\android-sdk` |
| Network | reachable | github.com HTTP 200, registry.npmjs.org HTTP 200 (checked 4 Dec) |
| Docker Desktop 4.100.1 | installed | M3-06 qualified native Docker Desktop (`29.9.3`) |
| Python | installed | `C:\Users\Daemon\AppData\Local\Programs\Python` |

## Five harness targets — installed state

| Target | Installed? | Evidence | First-wave impact |
|---|---|---|---|
| **Codex** | Yes — Store app `OpenAI.Codex_26.1123.13983.0_x64__2p2nqsd0c76g0` + `OpenAI.CodexPrimaryRuntime.v26-1123-915-0` | `%LOCALAPPDATA%\Microsoft\WindowsApps` aliases: `codex-chrome-native-host.exe`, `codex-core-command-runner.exe`; data dir `C:\Users\Daemon\.codex` contains `auth.json` (previous sign-in; contents not read) and `config.toml` with `BROWSER_USE_CODEX_APP_VERSION = 26.1123.101703` | D1 live check is **plausible on this host**; locate the app-server entry point at D1 dispatch |
| **Claude Code** | **Not found** | no `claude` on PATH, no `.claude` data dir | D2 live check **blocked**: needs Claude Code CLI install + account sign-in. Fixture/contract work proceeds |
| **DeepSeek Harness** | Not installed; supplied installer `F:\Harnesses\deepseek-harness-0.2.2-rc.5-win-x64.exe` | install decision at D3 dispatch | DeepSeek **API** credential target `DeepSeek` (username `ds`) exists in Windows Credential Manager from M3 live evidence; DSH ACP route needs the product installed + account |
| **Kimi Desktop** | Not installed; supplied installer `F:\Harnesses\kimi_3.2.29--downloadid-0c1741898009804300be313f0cc0bbdb2c.exe` (449 MB) | QK attempt 01 owns the install/probe decision | QK records capability surface; sign-in wall expected |
| **ZCode (ZCode)** | Yes — `F:\Users\Daemon\AppData\Local\Programs\ZCode` | live session running (do not disturb) | QZ probes documented Remote Control / Bot Channel surfaces; account dependency expected |

## Reference assets

- Pinned T3 upstream checkout (read-only): `F:\Harnesses\vendor\t3code` @ `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb`, verified by `git rev-parse HEAD` on 4 Dec. Never modify or install inside it.
- Reference ZIPs (unextracted) in `F:\Harnesses`: `Claude iOS Aug 2026.zip`, `Claude Web May 2026.zip`, `ChatGPT Web Mar 2026.zip` with SHA-256 digests recorded in [MILESTONE-4-RUNBOOK.md](../../MILESTONE-4-RUNBOOK.md).
- Android physical device: none confirmed yet. M4-15 requires one — record serial + unblock when available.

## Blocked-live-check summary (updated as waves close)

| Row | Blocker | Unblock |
|---|---|---|
| M4-07 (Claude Code live) | Claude Code CLI + account not on host | install CLI, sign in with the user's account |
| M4-15 (physical Android) | no confirmed device/emulator | physical device with USB debugging, or emulator + hardware acceleration |
