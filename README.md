# Custom Windows Harness

Milestone 4 has a published plan and an existing build ledger. Resume implementation when the user requests it. The [strategy and acceptance register](docs/MILESTONE-4.md) cover the T3 review inbox, visual redesign, five connected harnesses and a native Android companion alongside Windows and the responsive web client. The [Android source map and acceptance journey](docs/MILESTONE-4.md#android-source-reuse-and-everyday-control) and [visual brief](docs/design/milestone-4/README.md) describe desktop-to-phone handoff. Give Codex, ZCode or another assistant the checkout or bundle at the published revision, the [parallel work cards](docs/MILESTONE-4-PARALLEL.md) and the [Milestone 4 handoff](docs/MILESTONE-4-RUNBOOK.md#handoff-to-codex-zcode-or-another-ai). The [build state](docs/BUILD-STATE.md) also records the Milestone 3 implementation and remaining qualifications.

The current build is a deterministic Windows prototype. Its background fixture runs for 20 checkpoints. The dashboard closes to the notification area and can reconnect to the same coordinator. Use /goal followed by text to start or revise a fixture run. Plain text records direction in the active run. /status shows progress, and /help lists the commands.

From the repository root in PowerShell, run:

```powershell
& ./eng/verify.ps1 -Scope Quick -Milestone M1
& ./eng/start-fixture.ps1
```

The Windows named pipe requires a regular process running as the same user. The fixture state lives under artifacts/fixture-state by default. The tray's Exit dashboard action exits the client. The separately started coordinator continues fixture work. Use Task Manager to stop Coordinator when finished.

The prototype stores its active run and mutation receipts in an atomic JSON snapshot. See docs/BUILD-STATE.md and docs/checkpoints for acceptance status.

For current development and qualification, start with the [Milestone 3 strategy and acceptance register](docs/MILESTONE-3.md), [tactical runbook](docs/BUILD-RUNBOOK.md) and [published plan and resume point](docs/BUILD-STATE.md).

## Extension author drill

The current extension host supports out-of-process provider and command contributions, trusted lifecycle hooks, and local manifest conformance checks. See the [extension author guide](docs/extensions.md) for the manifest format, example server, and coordinator commands. MCP configuration import records a disabled server and previews its requested privileges; tool execution and OS sandbox enforcement are still open work.

## DeepSeek connection probe

Use Windows Credential Manager to create a Generic Credential with a target name of your choice and the DeepSeek API key as its password. The coordinator reads the password by that target name and keeps it out of configuration and probe output.

After building, list available model IDs from PowerShell:

    dotnet run --project src/Coordinator --no-build -- probe-deepseek <credential-target>

Append an exact model ID from that list to send one live text completion. The completion uses the provider account and can incur token charges. It reports the requested and resolved model, completion ID, finish reason, and provider-reported usage.

For this release, use DeepSeek for credentialed harness tests. Offline adapter checks use deterministic HTTP fixtures. The [build state](docs/BUILD-STATE.md#deepseek-api-testing-in-the-custom-harness) links the qualified package's discovery, completion, and role evidence.

[DeepSeek model listing](https://api-docs.deepseek.com/api/list-models/) · [DeepSeek Chat Completions](https://api-docs.deepseek.com/api/create-chat-completion/)

## Offline project model profiles

Open **Application models** to set the planner, reviewer, and ordered worker pool shared by new launches. After selecting a project, use **Project models** to override any role. An empty project worker pool inherits the application pool. Add the same route more than once to give it multiple places in the pool. Open model settings update when the coordinator's catalog changes and mark withdrawn selections as unavailable.

Use /models to see exact connection and model IDs. The /app-profile and /profile commands accept planner, workers, or reviewer followed by route IDs. The worker pool accepts an ordered list of up to 20 routes. Run either command without arguments to inspect its saved settings. Active runs keep the effective profile captured at launch. Use /model for an explicit change to an active run target.

Use `/deadline 15d`, `/deadline 1mo`, or `/deadline YYYY-MM-DD` to revise an active run’s delivery target. Relative targets are measured from run start in the coordinator’s local time zone. A date means local midnight at the start of that date. Use `/deadline none` to clear the target. Where the plan has effort estimates, Auto uses the forecast to size the worker pool. `/workers N` pins the limit, and `/workers auto` restores automatic sizing.

Use `/estimate task:<id> <remaining-minutes>` to revise the remaining effort for an unfinished task in the active plan. Estimates accept 1 through 1,000,000 minutes. The forecast and automatic queue limit update with the saved estimate; Manual worker ownership keeps its pin. Started tasks count down while active, and approval waits or a paused run stop the task clock. Integrated tasks cannot be changed.

When the run has a reviewer, planned tasks include `ReviewEstimatedMinutes` as the reviewer portion of the total `EstimatedMinutes`. A forecast needs both estimates for every remaining task and simulates work and review phases against the shared run slots and each provider's saved capacity. Use `/estimate-review task:<id> <remaining-minutes>` to revise an unfinished task's remaining reviewer effort; it must be no greater than that task's remaining total. `/estimate` and `/estimate-review` each establish a new effort baseline.

Use `/tasks` for a local summary of every planned task, its state, prerequisites, and remaining estimate, including its work and review split when available. Use `/task <id>` to inspect its outcome, acceptance criteria, worker and reviewer effort, worker route, worktree, latest candidate or publication evidence, and recorded blockers. These inspection commands read the saved journal and do not call a provider.

Use `/planning` to inspect the active planning policy. `/planning instructions <text>` saves direct instructions for subsequent planner turns. `/planning reset` clears those instructions, and `/planning unload` clears the saved skill.

Open **Planning** on the dashboard to edit the target, pin the worker limit or return to Auto, and edit instructions. **Preview a Markdown skill** opens a local file chooser and shows the selected text and digest before you activate it.

The pinned planner shows the current model binding above **Conversation**, **Plan**, and **Activity**. Use **Project settings** to select a repository and revision, configure models, or launch the offline CSV fixture.

To create a dependency plan for a selected Git project, configure a provider planner in **Project models** and enter `/plan-project <goal>` in the run composer. The planner receives the selected commit's file list and root `AGENTS.md` and `README.md` when present. Each task must name exact tracked paths in its `Files` list. Estimates should include setup, review, provider throttling, checks, integration, and coordination effort; when a reviewer is configured, its effort is recorded as a subset of the total. Keep tightly coupled work together when splitting would cost more than the time saved. The accepted graph stays open for dispatch and appears in **Plan** and `/status` after restart.

To dispatch an accepted plan, configure provider worker routes in **Project models**, then enter `/execute-plan "<absolute .exe path>" [arguments...]`. For example, use PowerShell with `-NoProfile -Command "dotnet test"` to run a project check. The executable and arguments are saved with the run and execute in disposable candidate worktrees as the coordinator user. Workers return full replacement text only for their task's owned files. Review each proposal in `/approvals`, then use `/approve <action-id>` or `/deny <action-id>`. A configured reviewer also checks each candidate. Use `/model task:<id> <connection>/<model>` to queue a worker model override. Independent tasks can run in parallel. Tasks that own the same file wait for the earlier task to finish. A project worker gets one bounded repair after a merge conflict or failed acceptance check; only a passing replacement integrates.

After execution starts, changing planning instructions or sending a planner direction pauses new task admission at the next safe boundary. Already-started tasks and their saved approvals or candidates settle under the previous plan. The planner receives completed task evidence and the current integration revision, then proposes replacement tasks only for unfinished work. The coordinator keeps completed results, records a plan diff and revision history, and delivers planner directions only when the new graph is accepted. Broader recovery cases involving simultaneous policy, capacity, and publication changes remain open.

The selectable project catalog currently contains offline fixture routes. A separate DeepSeek probe tests a credentialed connection when configured. Z.ai GLM-5.3-Flash can be added as a manual model route below.

## Shared provider catalog

Create a Generic Credential in Windows Credential Manager and put the provider key in its password field. In the dashboard command input, enter /provider add-deepseek followed by a connection ID and the Credential Manager target name. The coordinator discovers models on connection setup and startup. Use /provider refresh followed by a connection ID to repeat discovery. /providers shows refresh status and the last successful refresh time. /models includes discovered routes alongside the fixture catalog. After a failed refresh, the last successful list remains available and the failure is reported.

### Z.ai GLM-5.3-Flash

This optional connection is for users who want to run Z.ai models. The release tests use DeepSeek for live calls and fixtures for Z.ai.

For a Z.ai **Standard API key**, create a Generic Credential in Windows Credential Manager. Set **Internet or network address** to `Harness-ZAI-Standard-GLM`, **User name** to `glm`, and **Password** to the Standard API key. In the dashboard command input, enter `/provider add-zai glm Harness-ZAI-Standard-GLM`. This saves the exact manual model route `glm/glm-5.3-flash`; `/providers` labels it Z.ai and manual. The route is ready for the planner, workers, and reviewer through Project models. Add or replace manual IDs with `/provider set-models glm <model-id> [more-model-ids]`.

The adapter calls Z.ai's Standard API endpoint, `https://api.z.ai/api/paas/v4/chat/completions`, and stores only the Credential Manager target in the harness state. Do not use a GLM Coding Plan key with this endpoint: Z.ai restricts Coding Plan use to officially supported tools, and using the Standard endpoint can charge the account balance instead of the plan quota. This custom harness is not on Z.ai's supported-tool list. For an eligible future use, wait for Z.ai to confirm the harness is supported; changing only the endpoint is not enough. Live Standard API requests may incur account charges; `/budget` is a local admission budget, not a provider billing cap. Get an explicit spend limit before running a live smoke test.

[Z.ai Quick Start](https://docs.z.ai/guides/overview/quick-start) · [GLM-5.3-Flash model guide](https://docs.z.ai/guides/vlm/glm-5.3-flash) · [Chat Completion API](https://docs.z.ai/api-reference/llm/chat-completion)

After storing a Standard API key under `Harness-ZAI-Standard-GLM`, one bounded credentialed smoke call is available from PowerShell: `dotnet run --project src/Coordinator --no-build -- probe-zai Harness-ZAI-Standard-GLM`. It uses `glm-5.3-flash`, caps output at 64 tokens, and reports only the provider request ID, model, finish reason, and usage. The request can incur account charges.

Z.ai's Coding Plan supports GLM-5.3-Flash only in the officially listed tools and products. Keep a Coding Plan credential such as `Harness-ZAI-GLM` out of this Standard API connection and smoke command. [Supported tools and endpoint guide](https://docs.z.ai/devpack/tool/others) · [Coding Plan FAQ](https://docs.z.ai/devpack/faq) · [API key types and billing](https://docs.z.ai/devpack/notice/api-key-management)

For a connection that cannot list models, use `/provider add-deepseek-manual <id> <credential-target>`. Use `/provider set-models <id> <model-id> [more-model-ids]` to replace the full list, or omit model IDs to clear it. The exact IDs are case-sensitive and appear in the shared pickers. `/providers` labels the connection as manual. A launched run keeps its saved manual list and sends completion requests directly.

Declare a provider's concurrency limit with `/provider capacity <id> <1..20|none>`. `/providers` shows each configured limit. New runs snapshot provider settings; changing a limit does not change an active run. Project Auto forecasts sum the explicit capacities of distinct provider connections in the worker pool, capped at 20 slots, and the router enforces each configured limit across all models on that connection. An unspecified limit stays unrestricted for compatibility.

Provider routes can be saved in project profiles. The offline CSV launch requires fixture routes. To launch the fixed CSV workflow against a live provider, configure provider routes for the planner, workers, and reviewer, then enter /run-csv-live. This mode checks current discovery before any completion and can incur provider charges. Provider prompts cover the fixed CSV task graph, format, and review. The separate probe tests a single live model.

Provider-backed CSV launch accepts /run-csv-live <token-limit> <max-output-tokens>. Without arguments it uses 8192 total tokens and 1024 output tokens per request. /budget shows settled tokens, reservations, and available capacity. Reservations use a prompt-size estimate plus the requested output cap. Measured provider usage replaces the reservation when available. The estimate is a local admission control rather than a provider billing limit.

Use **Usage details** in the dashboard to group observed run usage by model, role, provider connection, or task. The same groups are available through `/usage --by model|role|connection|task`. Add `--role`, `--model`, or `--task` to filter on the command line. The detail view shows reported token subtotals, including cache and reasoning fields where measured. `/report` shows the final run summary and accepted commit when available.

## Verification scopes

Run eng/verify.ps1 with -Scope Quick for the automated suite, or -Scope Milestone -Milestone M0 through M5 for cumulative milestone coverage. M5 adds the unpacked package check. -Scope Package builds and smoke-tests only the preview package. -Scope Release runs the automated and packaging checks and reports open runbook requirements in its manifest. A blocked release exits nonzero. Use a clean checkout when a scope builds the package.

While fixing a specific behavior, select its contract with `eng/verify.ps1 -Scope Focused -Check ProjectPlanning`, `-Check ProjectRecovery`, `-Check Policy`, `-Check ContextWindow`, `-Check ProviderSecrets`, or `-Check Zai`. The provider secrets check covers credential redaction from provider request bodies, coordinator messages, and persisted artifacts. The Zai check exercises the offline adapter, route metadata, and provider configuration. Add `-Worktree ../rc` to test the code in a sibling checkout. Each run builds the contract project and records its commands and results in a fresh evidence directory in the selected worktree. The planner contract exercises the runner present in that checkout. The focused policy check exercises the unmutated implementation. Run the cumulative milestone after integration.

Run eng/verify.ps1 -Scope Policy -Milestone M4 from a clean committed checkout to run the targeted mutation checks. Release also runs them. The verifier extracts disposable source copies and leaves the working tree untouched.

### Resume release acceptance

Running `./eng/release-acceptance.ps1 -Manifest $manifest` returns `originalPassed` out of `originalTotal` (14), `originalPercent`, `supportingPassed` out of `supportingTotal` (2), the number of automated commands passed, and the remaining requirements. Use these evidence-backed counts when reporting formal acceptance.

Run `eng/verify.ps1 -Scope Release` on the clean integrated candidate. When automation finishes, keep the printed manifest path, the package and the logs together. To record the remaining acceptance evidence across sessions, use that manifest in PowerShell.

```powershell
$manifest = Read-Host 'Path to the completed Release manifest.json'
./eng/release-acceptance.ps1 -Manifest $manifest -CreateIndex
./eng/release-acceptance.ps1 -Manifest $manifest | Select-Object -ExpandProperty openRequirements
./eng/release-acceptance.ps1 -Manifest $manifest -Finalize
```

Create the index once. It starts with the 14 original checklist rows plus the mutation report and handover bundle. After observing **all assertions in a row** on that candidate, set its status to `passed` in `acceptance-index.json`, describe the result in `observation`, and supply the `artifact` path and its SHA-256 in `sha256`. Use `(Get-FileHash -LiteralPath $artifact).Hash` to obtain the digest. For multiple pieces of evidence, attach a reviewed report or archive that identifies them. The handover ZIP includes the exact tested package. Compare the observations against the full criteria in section 9 and the mutation requirements in the handover.

At resumption, the middle command lists the open rows. Finalization rechecks the package and signed-off files, writes a separate dated decision, and exits with an error if any row is open. Evidence review can resume after the automation checkpoint, even if the verifier stopped before writing its final result. A change to source, dependencies, tests or verification scripts requires another qualification run. The original automation record remains available alongside the decision.

## Verified text edits

With a Git project selected, the coordinator client accepts edit-project followed by the pipe name, command ID, project-relative file path, original text, and replacement text. It verifies that the original text occurs exactly once in the selected committed version of a regular tracked UTF-8 file. The accepted revision appears in /report. The current checkout stays available for normal review and adoption.

Use propose-edit with the same pipe and command ID, followed by the file path, original fragment, instruction, and required replacement text. This uses the first configured provider worker and sends the selected fragment to that provider. Use /approvals to read the proposed replacement, then /approve or /deny with its action ID. An approved replacement is verified before integration. Append `--check <exe> [args...]` to run a project check on the approved candidate before publication.

The edit-project command accepts --check followed by an absolute executable path and optional arguments. The coordinator runs the check in the disposable integration worktree, records its exit status against the candidate commit, and publishes only after a passing check. Choose executables and project checks you trust. They run with the coordinator's Windows user permissions.
