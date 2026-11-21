# Custom Windows Harness

The current build is a deterministic Windows prototype. Its background fixture runs for 20 checkpoints. The dashboard closes to the notification area and can reconnect to the same coordinator. Use /goal followed by text to start or revise a fixture run. Plain text records direction in the active run. /status shows progress, and /help lists the commands.

From the repository root in PowerShell, run:

```powershell
& ./eng/verify.ps1 -Scope Quick -Milestone M1
& ./eng/start-fixture.ps1
```

The Windows named pipe requires a regular process running as the same user. The fixture state lives under artifacts/fixture-state by default. The tray's Exit dashboard action exits the client. The separately started coordinator continues fixture work. Use Task Manager to stop Coordinator when finished.

The prototype stores its active run and mutation receipts in an atomic JSON snapshot. See docs/BUILD-STATE.md and docs/checkpoints for acceptance status.

## DeepSeek connection probe

Use Windows Credential Manager to create a Generic Credential with a target name of your choice and the DeepSeek API key as its password. The coordinator reads the password by that target name and keeps it out of configuration and probe output.

After building, list available model IDs from PowerShell:

    dotnet run --project src/Coordinator --no-build -- probe-deepseek <credential-target>

Append an exact model ID from that list to send one live text completion. The completion uses the provider account and can incur token charges. It reports the requested and resolved model, completion ID, finish reason, and provider-reported usage.

The adapter uses DeepSeek's single-page model listing and non-streaming Chat Completions endpoints. Offline verification uses an in-process HTTP fixture. A live credentialed probe is pending.

[DeepSeek model listing](https://api-docs.deepseek.com/api/list-models/) · [DeepSeek Chat Completions](https://api-docs.deepseek.com/api/create-chat-completion/)

## Offline project model profiles

Open **Application models** to set the planner, reviewer, and ordered worker pool shared by new launches. After selecting a project, use **Project models** to override any role. An empty project worker pool inherits the application pool. Add the same route more than once to give it multiple places in the pool. Open model settings update when the coordinator's catalog changes and mark withdrawn selections as unavailable.

Use /models to see exact connection and model IDs. The /app-profile and /profile commands accept planner, workers, or reviewer followed by route IDs. The worker pool accepts an ordered list of up to 20 routes. Run either command without arguments to inspect its saved settings. Active runs keep the effective profile captured at launch. Use /model for an explicit change to an active run target.

Use `/deadline 15d`, `/deadline 1mo`, or `/deadline YYYY-MM-DD` to revise an active run’s delivery target. Relative targets are measured from run start in the coordinator’s local time zone. A date means local midnight at the start of that date. Use `/deadline none` to clear the target. Where the plan has effort estimates, Auto uses the forecast to size the worker pool. `/workers N` pins the limit, and `/workers auto` restores automatic sizing.

Use `/planning` to inspect the active planning policy. `/planning instructions <text>` saves direct instructions for subsequent planner turns. `/planning reset` clears those instructions, and `/planning unload` clears the saved skill.

Open **Planning** on the dashboard to edit the target, pin the worker limit or return to Auto, and edit instructions. **Preview a Markdown skill** opens a local file chooser and shows the selected text and digest before you activate it.

The pinned planner shows the current model binding above **Conversation**, **Plan**, and **Activity**. Use **Project settings** to select a repository and revision, configure models, or launch the offline CSV fixture.

The selectable project catalog currently contains offline fixture routes. The separate DeepSeek probe tests a credentialed connection when configured.

## Shared provider catalog

Create a Generic Credential in Windows Credential Manager and put the provider key in its password field. In the dashboard command input, enter /provider add-deepseek followed by a connection ID and the Credential Manager target name. The coordinator discovers models on connection setup and startup. Use /provider refresh followed by a connection ID to repeat discovery. /providers shows refresh status and the last successful refresh time. /models includes discovered routes alongside the fixture catalog. After a failed refresh, the last successful list remains available and the failure is reported.

For a connection that cannot list models, use `/provider add-deepseek-manual <id> <credential-target>`. Use `/provider set-models <id> <model-id> [more-model-ids]` to replace the full list, or omit model IDs to clear it. The exact IDs are case-sensitive and appear in the shared pickers. `/providers` labels the connection as manual. A launched run keeps its saved manual list and sends completion requests directly.

Provider routes can be saved in project profiles. The offline CSV launch requires fixture routes. To launch the fixed CSV workflow against a live provider, configure provider routes for the planner, workers, and reviewer, then enter /run-csv-live. This mode checks current discovery before any completion and can incur provider charges. Provider prompts cover the fixed CSV task graph, format, and review. The separate probe tests a single live model.

Provider-backed CSV launch accepts /run-csv-live <token-limit> <max-output-tokens>. Without arguments it uses 8192 total tokens and 1024 output tokens per request. /budget shows settled tokens, reservations, and available capacity. Reservations use a prompt-size estimate plus the requested output cap. Measured provider usage replaces the reservation when available. The estimate is a local admission control rather than a provider billing limit.

Use **Usage details** in the dashboard to group observed run usage by model, role, provider connection, or task. The same groups are available through `/usage --by model|role|connection|task`. Add `--role`, `--model`, or `--task` to filter on the command line. The detail view shows reported token subtotals, including cache and reasoning fields where measured. `/report` shows the final run summary and accepted commit when available.

## Verification scopes

Run eng/verify.ps1 with -Scope Quick for the automated suite, or -Scope Milestone -Milestone M0 through M5 for cumulative milestone coverage. M5 adds the unpacked package check. -Scope Package builds and smoke-tests only the preview package. -Scope Release runs the automated and packaging checks and reports open runbook requirements in its manifest. A blocked release exits nonzero. Use a clean checkout when a scope builds the package.

Run eng/verify.ps1 -Scope Policy -Milestone M4 from a clean committed checkout to run the targeted mutation checks. Release also runs them. The verifier extracts disposable source copies and leaves the working tree untouched.

## Verified text edits

With a Git project selected, the coordinator client accepts edit-project followed by the pipe name, command ID, project-relative file path, original text, and replacement text. It verifies that the original text occurs exactly once in the selected committed version of a regular tracked UTF-8 file. The accepted revision appears in /report. The current checkout stays available for normal review and adoption.

Use propose-edit with the same pipe and command ID, followed by the file path, original fragment, instruction, and required replacement text. This uses the first configured provider worker and sends the selected fragment to that provider. Use /approvals to read the proposed replacement, then /approve or /deny with its action ID. An approved replacement is verified before integration. Append `--check <exe> [args...]` to run a project check on the approved candidate before publication.

The edit-project command accepts --check followed by an absolute executable path and optional arguments. The coordinator runs the check in the disposable integration worktree, records its exit status against the candidate commit, and publishes only after a passing check. Choose executables and project checks you trust. They run with the coordinator's Windows user permissions.
