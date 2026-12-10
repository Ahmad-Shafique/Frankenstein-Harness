using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    private const string SimulatedComparisonMarker = "SIMULATED — fixture-only data; no model calls were made.";
    public void Register(RegisteredTextCommand command)
    {
        lock (gate)
        {
            if (registeredCommands.Any(existing => existing.Name == command.Name))
                throw new InvalidOperationException($"Command '{command.Name}' is already registered.");
            registeredCommands.Add(command);
        }
    }
    public Reply? FindReceipt(Guid id)
    {
        lock (gate) return state.Receipts.GetValueOrDefault(id);
    }

    private Reply ExecuteLocked(Command command, ProjectContext? resolvedProject = null)
    {
        lock (gate)
        {
            var text = command.Text.Trim();
            var run = state.Run;
            if (state.Receipts.TryGetValue(command.Id, out var saved))
                return saved;
            if (command.ExpectedRunId is { } expectedRunId && expectedRunId != run?.Id)
            {
                var archived = (state.ArchivedSessions ?? []).Any(item => item.Run.Id == expectedRunId);
                return new(archived
                    ? "The selected run changed. Archived sessions are read-only."
                    : "The selected run changed. Reopen planning for the current run.", run);
            }
            if (command.LoadPlanningSkill is { } skill)
            {
                if (run == null || run.Steps == 20 || run.Id != skill.RunId)
                    return new("The selected run is no longer active.", run);
                if (string.IsNullOrWhiteSpace(skill.Name) || string.IsNullOrWhiteSpace(skill.Markdown))
                    return new("Choose a named Markdown skill with instructions.", run);
                var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(skill.Markdown)));
                return SavePlanningPolicy(command.Id, run, (run.Policy ?? new()) with
                {
                    Skill = new(skill.Name.Trim(), skill.Markdown, digest)
                });
            }
            if (command.SaveProfile is { } update)
            {
                if (update.Project != null && update.Project != state.Project)
                    return new("The selected project changed. Reopen project models.", run);
                if (update.Profile == null) return new("Provide a model profile.", run);
                var routes = Routes().ToHashSet();
                var profile = update.Profile;
                var fallbackRoutes = new[]
                {
                    profile.Fallbacks?.Planner, profile.Fallbacks?.Worker, profile.Fallbacks?.Reviewer
                }.OfType<ModelRoute>();
                if (profile.Workers is { Length: > 20 } ||
                    profile.Workers?.Any(route => route == null || !routes.Contains(route)) == true ||
                    profile.Planner != null && !routes.Contains(profile.Planner) ||
                    profile.Reviewer != null && !routes.Contains(profile.Reviewer) ||
                    fallbackRoutes.Any(route => !routes.Contains(route)))
                    return new("Choose available model routes and up to 20 workers.", run);
                return SaveModelProfile(command.Id, update.Project, profile, run);
            }
            if (command.SelectProject != null)
            {
                if (resolvedProject == null) return new("Select a Git repository and a valid base revision.", run);
                var selectedProject = new Reply("Project selected.", run, Project: resolvedProject);
                Save(state with { Project = resolvedProject, Receipts = new(state.Receipts) { [command.Id] = selectedProject } });
                return selectedProject;
            }
            if (command.EditProject is { } edit)
            {
                if (coding || activeProjectCancellation != null || run is { Steps: < 20 })
                    return new("Finish the active run before editing a project.", run);
                if (state.Project == null) return new("Select a Git project and base revision first.", run);
                if (string.IsNullOrWhiteSpace(edit.Path) || string.IsNullOrEmpty(edit.Before) || edit.Before == edit.After)
                    return new("Provide a file path and a nonempty, changed replacement.", run);
                var profile = EffectiveProfile();
                ProviderConnection[]? providers = null;
                ProviderRunBounds? bounds = null;
                if (edit.Instruction != null)
                {
                    if (string.IsNullOrWhiteSpace(edit.Instruction) || string.IsNullOrEmpty(edit.RequiredText))
                        return new("Provide an edit instruction and required replacement text.", run);
                    var route = profile?.Workers?.FirstOrDefault();
                    if (route == null)
                        return new("Select a discovered provider as the first project worker.", run);
                    var editRoutes = new[] { route, profile?.Fallbacks?.Worker }.OfType<ModelRoute>().Distinct().ToArray();
                    if (editRoutes.Any(candidate => fixtureRoutes.Contains(candidate)))
                        return new("Select provider models for the project edit and its fallback.", run);
                    var providerIds = editRoutes.Select(candidate => candidate.ConnectionId).ToHashSet(StringComparer.Ordinal);
                    providers = (state.Providers ?? []).Where(provider => providerIds.Contains(provider.Id)).ToArray();
                    if (providers.Length == 0)
                        return new("Configure the project edit model or fallback provider connection first.", run);
                    bounds = new(8192, 1024);
                }
                run = new FixtureRun(Guid.NewGuid(), $"Edit {edit.Path}", 0, [],
                    Project: state.Project, Models: profile, RunProviders: providers, ProviderBounds: bounds, TextEdit: edit,
                    Staffing: NewRunStaffing(), ProfileRevisions: CurrentProfileRevisions());
                run = Append(run, "Goal", run.Goal);
                var launch = new Reply("Project edit queued.", run, Project: state.Project);
                Save(state with
                {
                    Run = run, ArchivedSessions = ArchiveCurrent(state), WorkerLimit = state.WorkerLimitManual ? state.WorkerLimit : 2, Plan = null, FinalIntegration = null, FinalPublished = false, FormatIntegration = null, FormatPublished = false, TaskPublications = null, WorkerCandidates = null,
                    Bindings = null, IsolationRequirements = null, TokenBudget = bounds == null ? null : new(bounds.TokenLimit, 0), Receipts = new(state.Receipts) { [command.Id] = launch }
                });
                return launch;
            }
            if (registeredCommands.FirstOrDefault(registered => registered.Matches(text)) is { } registeredCommand)
                return registeredCommand.Handle(text, run);
            if (text == "/tasks")
                return InspectTasks(run);
            if (text is "/run-csv" or "/run-csv-live" || text.StartsWith("/run-csv-live ", StringComparison.Ordinal))
            {
                if (coding || activeProjectCancellation != null || run is { Steps: < 20 }) return new("Finish the active run before launching CSV.", run);
                if (state.Project == null) return new("Select a Git project and base revision first.", run);
                var profile = EffectiveProfile();
                ModelRoute[] configured = profile == null ? [] : ProfileRoutes(profile);
                ProviderConnection[]? providers = null;
                ProviderRunBounds? bounds = null;
                if (text != "/run-csv")
                {
                    var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 1) bounds = new(8192, 1024);
                    else if (parts.Length == 3 &&
                        long.TryParse(parts[1], System.Globalization.NumberStyles.None, null, out var limit) &&
                        int.TryParse(parts[2], System.Globalization.NumberStyles.None, null, out var output) &&
                        output > 0 && limit > output)
                        bounds = new(limit, output);
                    else return new("Use /run-csv-live <token-limit> <max-output-tokens>.", run);

                    if (profile is not { Planner: not null, Reviewer: not null, Workers.Length: > 0 } ||
                        configured.Any(route => fixtureRoutes.Contains(route)))
                        return new("Select discovered provider routes for planner, workers, and reviewer first.", run);
                    var connectionIds = configured.Select(route => route.ConnectionId).ToHashSet(StringComparer.Ordinal);
                    providers = (state.Providers ?? []).Where(provider => connectionIds.Contains(provider.Id)).ToArray();
                    if (providers.Length == 0)
                        return new("Configure the selected model providers before launch.", run);
                }
                else if (configured.Any(route => !fixtureRoutes.Contains(route)))
                    return new("Offline CSV requires fixture model routes in the project profile.", run);
                run = new FixtureRun(Guid.NewGuid(), "Verify a CSV round trip", 0, [],
                    Project: state.Project, ProjectCsv: true, Models: profile, RunProviders: providers, ProviderBounds: bounds,
                    Staffing: NewRunStaffing(), ProfileRevisions: CurrentProfileRevisions());
                run = Append(run, "Goal", run.Goal);
                runProviderRoutes = [];
                var launch = new Reply(providers == null ? "Offline CSV run queued." : "Provider-backed CSV run queued.", run, Project: state.Project);
                Save(state with
                {
                    Run = run, ArchivedSessions = ArchiveCurrent(state), WorkerLimit = state.WorkerLimitManual ? state.WorkerLimit : 2, Plan = null, FinalIntegration = null, FinalPublished = false, FormatIntegration = null, FormatPublished = false, TaskPublications = null, WorkerCandidates = null,
                    Bindings = null, TokenBudget = bounds == null ? null : new(bounds.TokenLimit, 0), Receipts = new(state.Receipts) { [command.Id] = launch }
                });
                return launch;
            }
            if (text.StartsWith("/plan-project ", StringComparison.Ordinal))
            {
                if (coding || activeProjectCancellation != null || run is { Steps: < 20 })
                    return new("Finish the active run before planning another project.", run);
                if (state.Project == null) return new("Select a Git project and base revision first.", run);
                var goal = text[14..].Trim();
                if (goal.Length == 0) return new("Use /plan-project <goal>.", run);
                var profile = EffectiveProfile();
                var route = profile?.Planner;
                ModelRoute[] profileRoutes = profile == null ? [] : ProfileRoutes(profile);
                if (route == null || profileRoutes.Any(candidate => fixtureRoutes.Contains(candidate)))
                    return new("Select an available provider planner in Project models first.", run);
                var providerIds = profileRoutes.Select(candidate => candidate.ConnectionId).ToHashSet(StringComparer.Ordinal);
                var providers = (state.Providers ?? []).Where(connection => providerIds.Contains(connection.Id)).ToArray();
                if (providers.Length == 0)
                    return new("Configure the selected planner or its fallback provider connection first.", run);
                var bounds = new ProviderRunBounds(32768, 4096);
                run = new FixtureRun(Guid.NewGuid(), goal, 0, [], Project: state.Project, Models: profile,
                    RunProviders: providers, ProviderBounds: bounds, Staffing: NewRunStaffing(), ProjectPlanning: true,
                    ProfileRevisions: CurrentProfileRevisions());
                run = Append(run, "Goal", goal);
                var launch = new Reply("Project planning queued.", run, Project: state.Project,
                    PlannerBinding: new(route, null, 0));
                runProviderRoutes = [];
                Save(state with
                {
                    Run = run, ArchivedSessions = ArchiveCurrent(state), WorkerLimit = state.WorkerLimitManual ? state.WorkerLimit : 2, Plan = null, FinalIntegration = null, FinalPublished = false,
                    FormatIntegration = null, FormatPublished = false, TaskPublications = null, WorkerCandidates = null,
                    Bindings = null, IsolationRequirements = null, TokenBudget = new(bounds.TokenLimit, 0),
                    Receipts = new(state.Receipts) { [command.Id] = launch }
                });
                return launch;
            }
            if (text == "/execute-plan" || text.StartsWith("/execute-plan ", StringComparison.Ordinal))
            {
                if (run is not { ProjectPlanning: true, Steps: < 20 } || state.Plan is not { Length: > 0 })
                    return new("Accept a project plan before dispatching it.", run);
                if (run.ProjectExecution) return new("Project plan execution is already queued.", run);
                if (run.Models?.Workers is not { Length: > 0 } workers ||
                    ProfileRoutes(run.Models).Any(route => fixtureRoutes.Contains(route)) ||
                    !ProfileRoutes(run.Models).Any(route => (run.RunProviders ?? []).Any(provider => provider.Id == route.ConnectionId)))
                    return new("Configure available provider worker routes in Project models before dispatch.", run);
                if (run.Models.Reviewer is not null && ProfileRoutes(run.Models).All(route =>
                        !(run.RunProviders ?? []).Any(provider => provider.Id == route.ConnectionId)))
                    return new("Configure the selected provider reviewer before dispatch.", run);
                if (state.Plan.Any(task => task.Files is not { Count: > 0 }))
                    return new("Every task must declare its tracked file ownership before dispatch.", run);
                if (!TryParseProjectCheck(text, out var check))
                    return new("Use /execute-plan \"<absolute executable path>\" [arguments...] or /execute-plan --sandbox <image> <command> [arguments...].", run);
                if (check!.SandboxImage == null && (state.IsolationRequirements ?? []).Any(item =>
                        item.Value == IsolationRequirement.Required && state.Plan.Any(task => item.Key == $"task:{task.Id}")))
                    return new("Required-isolation tasks need /execute-plan --sandbox <image> <command> [arguments...].", run);
                run = Append(run with { ProjectExecution = true, ExecutionCheck = check }, "Execution queued",
                    $"{state.Plan.Length} tasks · check {check!.Executable}");
                var launch = new Reply("Project plan execution queued. Each worker proposal will wait for approval.", run,
                    Project: run.Project, Plan: state.Plan);
                Save(state with { Run = run, Receipts = new(state.Receipts) { [command.Id] = launch } });
                return launch;
            }
            if (text == "/isolation" || text.StartsWith("/isolation ", StringComparison.Ordinal))
            {
                var values = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (values.Length != 3 || values[1].Length <= 5 || !values[1].StartsWith("task:", StringComparison.Ordinal) ||
                    !Enum.TryParse<IsolationRequirement>(values[2], true, out var requirement) || !Enum.IsDefined(requirement))
                    return new("Use /isolation task:<accepted-task-id> required|optional|none.", run);
                if (run is not { ProjectPlanning: true, Steps: < 20, ProjectExecution: false } ||
                    state.Plan?.Any(task => task.Id == values[1][5..]) != true)
                    return new("Isolation can be set only for a task in the current accepted plan before execution is queued.", run);
                SetTaskIsolation(values[1], requirement);
                run = Append(state.Run!, "Task isolation configured", $"{values[1]} · {requirement}", values[1]);
                var configured = new Reply($"Isolation for {values[1]} set to {requirement}.", run, Plan: state.Plan);
                Save(state with { Run = run, Receipts = new(state.Receipts) { [command.Id] = configured } });
                return configured;
            }
            if (text == "/profile" || text.StartsWith("/profile ", StringComparison.Ordinal))
                return ModelProfile(command.Id, text, run, application: false);
            if (text == "/app-profile" || text.StartsWith("/app-profile ", StringComparison.Ordinal))
                return ModelProfile(command.Id, text, run, application: true);
            if (text == "/price" || text.StartsWith("/price ", StringComparison.Ordinal))
                return Price(command.Id, text, run);
            if (text == "/charge" || text.StartsWith("/charge ", StringComparison.Ordinal))
                return ReconcileCharge(command.Id, text, run);
            if (text == "/help")
                return new("/goal <text>, /run-csv, /run-csv-live, /plan-project <goal>, /isolation task:<id> required|optional|none, /sandbox discover <image>, /execute-plan \"<absolute executable path>\" [args] or /execute-plan --sandbox <image> <command> [args], /status, /sessions [filter], /session <run-id> [cursor], /tasks, /task <id>, /workers, /estimate task:<id> <remaining-minutes>, /estimate-review task:<id> <remaining-minutes>, /deadline, /planning, /usage, /price [list|history|set], /charge <attempt> <amount> <currency>, /report, /budget, /models, /model, /profile [history|planner|workers|reviewer|planner-fallback|worker-fallback|reviewer-fallback], /app-profile [history|planner|workers|reviewer|planner-fallback|worker-fallback|reviewer-fallback], /providers, /provider add-deepseek|add-deepseek-manual|add-zai <id> <credential-target>, /provider add|add-manual <factory> <id> <credential-target>, /provider set-models <id> [models], /provider capacity <id> <1..20|none>, /provider refresh <id>, /extension list|skills|skill load <contribution-id>|enable|disable|trust|untrust|deny|import|changes, /assist start|observe|navigate|click|upload|download|send|capture|takeover|release|reconnect|status|stop, /pause, /resume, /cancel, /approvals, /approve <id>, /deny <id>, /undo <id>, /undo apply <id>, /comment <task:id|role> <text>, /comment resolve <id> <evidence>, /comments, /questions, /proposals, /proposal approve <id>, /proposal remove <id>, /proposal edit <id> <text>, /handoff export <directory>|inspect <directory>|preview, /changes, /doctor, /explain [turn|staffing|fallback|skill], /artifacts, /verdicts, /workflows, /search <text>, /help, /steer planner|task:<id> <text>. Use none to clear a fallback; project fallbacks otherwise inherit application settings. Plain text adds direction." + Announced(), run);
            if (text == "/task" || text.StartsWith("/task ", StringComparison.Ordinal))
                return InspectTask(text, run);
            if (text == "/workers" || text.StartsWith("/workers ", StringComparison.Ordinal))
                return Workers(command.Id, text, run);
            if (text == "/estimate" || text.StartsWith("/estimate ", StringComparison.Ordinal))
                return RemainingEffort(command.Id, text, run);
            if (text == "/estimate-review" || text.StartsWith("/estimate-review ", StringComparison.Ordinal))
                return RemainingReviewEffort(command.Id, text, run);
            if (text == "/deadline" || text.StartsWith("/deadline ", StringComparison.Ordinal))
                return Deadline(command.Id, text, run);
            if (text == "/planning" || text.StartsWith("/planning ", StringComparison.Ordinal))
                return Planning(command.Id, text, run);
            if (text == "/budget")
            {
                var budget = SummarizeBudget();
                return new(budget == null ? "No token limit configured." :
                    $"Token limit {budget.Limit}. Settled {budget.Settled}, reserved {budget.Reserved}, remaining {budget.Remaining}.",
                    run, Budget: budget);
            }
            if (text == "/usage" || text.StartsWith("/usage ", StringComparison.Ordinal))
                return QueryUsage(text, run);
            if (text == "/report")
            {
                if (run == null || run.Steps < 20) return new("The run has no final report yet.", run);
                var usage = UsageSummary.From(UsageFor(run));
                var revision = state.FinalPublished ? state.FinalIntegration?.Candidate :
                    state.TaskPublications?.LastOrDefault(item => item.Published)?.Intent.Candidate;
                var report = new RunReport(run.Id, run.Lifecycle, revision, usage);
                return new($"{run.Lifecycle}. Accepted commit {revision ?? "unavailable"}. {UsageText.Detailed(usage)}",
                    run, usage, Report: report);
            }
            if (text == "/approvals")
            {
                var pending = (state.Actions ?? []).Where(action => action.RunId == run?.Id &&
                    action.Approval == ApprovalDecision.Pending && run.Steps < 20).ToArray();
                return new(pending.Length == 0 ? "No pending approvals." : string.Join(Environment.NewLine,
                    pending.Select(action => action.ToolCallId == null
                        ? $"{action.Id:D} {action.Target} {action.Operation} {action.WorkspacePath} SHA-256 {action.ExpectedSha256}" +
                            (action.ProposedText == null ? "" : $"\nProposed replacement:\n{action.ProposedText}")
                        : $"{action.Id:D} {action.BindingTarget} extension {action.ExtensionId}@{action.ExtensionVersion} " +
                            $"{action.ContributionId} · {action.ToolName} · arguments {action.ArgumentsJson}")),
                    run, Approvals: pending);
            }
            if (text.StartsWith("/approve ", StringComparison.Ordinal) || text.StartsWith("/deny ", StringComparison.Ordinal))
                return DecideApproval(command.Id, text, run);
            if (text == "/undo" || text.StartsWith("/undo ", StringComparison.Ordinal))
                return UndoAction(command.Id, text, run);
            if (text is "/pause" or "/resume" or "/cancel" || text.StartsWith("/cancel ", StringComparison.Ordinal))
                return ChangeLifecycle(command.Id, text, run);
            if (text == "/providers")
                return InspectProviders(run);
            if (text == "/models" || (text.StartsWith("/models ", StringComparison.Ordinal) &&
                IsBindingTarget(text[8..])))
                return InspectModels(text, run);
            if (text.StartsWith("/model ", StringComparison.Ordinal))
                return SwitchModel(command.Id, text, run);
            if (text == "/status")
            {
                RefreshProgressForecast();
                run = state.Run;
                return new(run == null ? "No fixture run." : run.Lifecycle != RunLifecycle.Running ?
                    run.Lifecycle.ToString() : (coding || run.ProjectCsv || run.TextEdit != null || run.ProjectPlanning) ? run.Events[^1].Text : $"Checkpoint {run.Steps}/20", run,
                    Usage: UsageSummary.From(UsageFor(run)), Workers: CurrentWorkers(run), Project: state.Project,
                    PlannerBinding: state.Bindings?.GetValueOrDefault("planner"),
                    Plan: PlanWithRemainingEffort(state, DateTimeOffset.UtcNow),
                    Bindings: CopyBindings(state.Bindings));
            }
            if (text == "/sessions" || text.StartsWith("/sessions ", StringComparison.Ordinal))
                return InspectSessions(text, run);
            if (text == "/session" || text.StartsWith("/session ", StringComparison.Ordinal))
                return InspectSession(text, run);
            if (text.StartsWith("/steer ", StringComparison.Ordinal))
            {
                var parts = text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 3 || (parts[1] != "planner" && !IsBindingTarget(parts[1])))
                    return new("Use /steer planner|task:<id> <message>.", run);
                return RecordDirection(command.Id, run, parts[1], parts[2]);
            }
            if (text == "/comments")
                return InspectComments(run);
            if (text.StartsWith("/comment ", StringComparison.Ordinal))
                return CommentAction(command.Id, text, run);
            if (text == "/questions")
                return InspectQuestions(run);
            if (text == "/proposals")
                return InspectProposals(run);
            if (text.StartsWith("/proposal ", StringComparison.Ordinal))
                return ReviewProposal(command.Id, text, run);
            if (text == "/artifacts")
                return InspectArtifacts(run);
            if (text == "/verdicts")
                return InspectVerdicts(run);
            if (text == "/handoff" || text.StartsWith("/handoff ", StringComparison.Ordinal))
                return HandoffAction(command.Id, text, run);
            if (text == "/changes" || text.StartsWith("/changes ", StringComparison.Ordinal))
                return InspectChanges(text, run);
            if (text == "/doctor" || text.StartsWith("/doctor ", StringComparison.Ordinal))
                return RunDoctor(command.Id, text, run);
            if (text == "/explain" || text.StartsWith("/explain ", StringComparison.Ordinal))
                return InspectDecisions(text, run);
            if (text == "/activity")
                return InspectDesktopActivity(run);
            if (text == "/compare-fixture" || text.StartsWith("/compare-fixture ", StringComparison.Ordinal))
                return CompareFixtureCommand(command.Id, text, run);
            if (text == "/compare" || text.StartsWith("/compare ", StringComparison.Ordinal))
                return CompareCommand(command.Id, text, run);
            if (text == "/workflows")
                return InspectWorkflows();
            if (text == "/search" || text.StartsWith("/search ", StringComparison.Ordinal))
                return SearchHistory(text, run);
            if (text == "/goal")
                return new(run?.Goal ?? "No active goal.", run);
            if ((coding || run is { ProjectCsv: true, Steps: < 20 } or { ProjectPlanning: true, Steps: < 20 }) &&
                text.StartsWith("/goal ", StringComparison.Ordinal))
            {
                if (run == null || run.Steps == 20 || state.Plan != null)
                    return new("Goal can be revised before the plan is accepted.", run);
                var revised = Append(run with { Goal = text[6..].Trim() }, "Goal", text[6..].Trim());
                var revision = new Reply("Goal revised.", revised);
                Save(state with { Run = revised, Receipts = new(state.Receipts) { [command.Id] = revision } });
                return revision;
            }
            if (text.Length == 0 || (text.StartsWith('/') && !text.StartsWith("/goal ", StringComparison.Ordinal)))
                return new("Use /help for available commands.", run);

            if ((coding || activeProjectCancellation != null || run is { ProjectCsv: true, Steps: < 20 } or { TextEdit: not null, Steps: < 20 } or { ProjectPlanning: true, Steps: < 20 }) &&
                text.StartsWith("/goal ", StringComparison.Ordinal))
                return new("Wait for the current CSV run to settle.", run);
            if ((coding || run is { ProjectCsv: true, Steps: < 20 } or { ProjectPlanning: true, Steps: < 20 }) && !text.StartsWith('/'))
                return RecordDirection(command.Id, run, "planner", text);

            string kind;
            string detail;
            if (text.StartsWith("/goal ", StringComparison.Ordinal))
            {
                detail = text[6..].Trim();
                if (run is null || run.Steps == 20)
                    run = new(Guid.NewGuid(), detail, 0, [], Project: state.Project, Staffing: NewRunStaffing());
                else
                    run = run with { Goal = detail };
                kind = "Goal";
            }
            else
            {
                if (run is null || run.Steps == 20)
                    return new("Start an active run with /goal.", run);
                kind = "Direction recorded";
                detail = text;
            }

            run = Append(run, kind, detail);
            var reply = new Reply(kind, run);
            var receipts = new Dictionary<Guid, Reply>(state.Receipts) { [command.Id] = reply };
            Save(state.Run?.Id != run.Id
                ? state with { Run = run, ArchivedSessions = ArchiveCurrent(state), Bindings = null, WorkerLimit = state.WorkerLimitManual ? state.WorkerLimit : 2, Plan = null, Receipts = receipts }
                : state with { Run = run, Receipts = receipts });
            return reply;
        }
    }
}

public sealed class RunCancelledException : OperationCanceledException { }
public sealed class ToolApprovalDeniedException : InvalidOperationException { }
public sealed class TokenBudgetExceededException : InvalidOperationException { }
