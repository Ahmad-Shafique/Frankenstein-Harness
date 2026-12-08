using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed class FixtureJournal
{
    private const string SimulatedComparisonMarker = "SIMULATED — fixture-only data; no model calls were made.";
    public sealed record State(FixtureRun? Run, Dictionary<Guid, Reply> Receipts, ModelAttempt[]? Attempts = null,
        Dictionary<string, ModelBinding>? Bindings = null, ToolAction[]? Actions = null, PlannedTask[]? Plan = null, VerifiedIntegration? FinalIntegration = null, bool FinalPublished = false, TokenBudget? TokenBudget = null, int WorkerLimit = 2, ProjectContext? Project = null,
        Dictionary<string, ProjectModelProfile>? Profiles = null, ProviderConnection[]? Providers = null,
        ProviderCatalogStatus[]? ProviderCatalogs = null, VerifiedIntegration? FormatIntegration = null, bool FormatPublished = false, TaskPublication[]? TaskPublications = null, WorkerCandidate[]? WorkerCandidates = null,
        ProjectModelProfile? ApplicationProfile = null, ModelProfileRevision[]? ProfileHistory = null,
        bool WorkerLimitManual = false, ModelPriceRevision[]? PriceRevisions = null,
        int PlanRevision = 0, long? PlanPolicyRevision = null, PlanRevisionSnapshot[]? PlanHistory = null,
        ExtensionRecord[]? Extensions = null, Dictionary<string, string>? ExtensionPins = null,
        string[]? ExtensionHookReceipts = null, PlanComment[]? Comments = null, PermissionRule[]? Permissions = null,
        Artifact[]? Artifacts = null, GoalVerdict[]? Verdicts = null, WorkflowDefinition[]? Workflows = null,
        Dictionary<string, IsolationRequirement>? IsolationRequirements = null, SandboxBackend[]? SandboxBackends = null,
        bool GoalReviewRequired = false, AssistanceSession[]? AssistanceSessions = null,
        ClientSession[]? Clients = null, ToolCatalogEntry[]? ToolCatalog = null,
        BackgroundJob[]? BackgroundJobs = null, bool TelemetryOptIn = false,
        ToolScriptRun[]? ToolScripts = null, bool PermissionCoverageRequired = false,
        Dictionary<string, string>? ProviderHolds = null, Dictionary<string, bool>? CacheWarmingOptIn = null,
        WorkflowSchedule[]? Schedules = null, SideQuestion[]? SideQuestions = null,
        InstructionProposal[]? Proposals = null, ArchivedSession[]? ArchivedSessions = null,
        DecisionRecord[]? Decisions = null, DesktopActivityEntry[]? DesktopActivities = null,
        ComparisonReport[]? Comparisons = null);

    public sealed record WorkerCandidate(string Task, string Base, string Commit, string Worktree);
    public sealed record PlanRevisionSnapshot(int Revision, long PolicyRevision, string RequestId,
        PlannedTask[] Plan, string[] CompletedTasks, string[] PreservedActions, DateTimeOffset AcceptedAt);

    public WorkerCandidate[] WorkerCandidates()
    {
        lock (gate) return (state.WorkerCandidates ?? []).ToArray();
    }

    public void RecordWorkerCandidate(WorkerCandidate candidate)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var candidates = state.WorkerCandidates ?? [];
            var existing = Array.FindLastIndex(candidates, entry => entry.Task == candidate.Task);
            if (existing >= 0 && candidates[existing] == candidate) return;
            var updated = candidates.ToArray();
            if (existing >= 0) updated[existing] = candidate;
            else updated = [.. updated, candidate];
            SaveWithStaffing(state with
            {
                WorkerCandidates = updated,
                Run = Append(run, "Worker candidate ready", candidate.Commit, candidate.Task)
            });
        }
    }

    public sealed record TaskPublication(string Task, VerifiedIntegration Intent, bool Published = false);

    private readonly string path;
    private State state;
    private readonly object gate = new();

    private readonly bool coding;
    private WorkQueue? workQueue;
    private CancellationTokenSource? activeProjectCancellation;
    private TaskCompletionSource limitChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource bindingChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ModelRoute[] fixtureRoutes = [];
    private ModelRoute[] runProviderRoutes = [];
    private ModelRoute[] Routes() => [.. fixtureRoutes,
        .. (state.ProviderCatalogs ?? []).SelectMany(entry => entry.Snapshot?.Models ?? []).Select(model => model.Route),
        .. (state.Providers ?? []).SelectMany(provider => (provider.ManualModelIds ?? []).Select(id => new ModelRoute(provider.Id, id)))];
    private readonly List<RegisteredTextCommand> registeredCommands = [];

    public void Register(RegisteredTextCommand command)
    {
        lock (gate)
        {
            if (registeredCommands.Any(existing => existing.Name == command.Name))
                throw new InvalidOperationException($"Command '{command.Name}' is already registered.");
            registeredCommands.Add(command);
        }
    }

    public FixtureJournal(string directory, bool coding = false)
    {
        this.coding = coding;
        Directory.CreateDirectory(directory);
        path = Path.Combine(directory, "fixture.json");
        if (File.Exists(path))
        {
            var raw = File.ReadAllBytes(path);
            var migrated = MigrateLegacyClientTokens(raw);
            if (!raw.AsSpan().SequenceEqual(migrated))
            {
                // Remove legacy plaintext bearer tokens from disk immediately, not only
                // on the next mutation.
                AtomicJsonFile.Write(path, migrated);
            }
            state = JsonSerializer.Deserialize<State>(migrated)
                ?? throw new InvalidDataException("Empty fixture journal.");
        }
        else
        {
            state = new(null, []);
        }
    }

    public Reply? FindReceipt(Guid id)
    {
        lock (gate) return state.Receipts.GetValueOrDefault(id);
    }

    public Reply Execute(Command command, ProjectContext? resolvedProject = null)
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
                    return new("Use /execute-plan \"<absolute .exe path>\" [arguments...] or /execute-plan --sandbox <image> <command> [arguments...].", run);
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
                    return new("/goal <text>, /run-csv, /run-csv-live, /plan-project <goal>, /isolation task:<id> required|optional|none, /sandbox discover <image>, /execute-plan \"<absolute .exe>\" [args] or /execute-plan --sandbox <image> <command> [args], /status, /sessions [filter], /session <run-id> [cursor], /tasks, /task <id>, /workers, /estimate task:<id> <remaining-minutes>, /estimate-review task:<id> <remaining-minutes>, /deadline, /planning, /usage, /price [list|history|set], /charge <attempt> <amount> <currency>, /report, /budget, /models, /model, /profile [history|planner|workers|reviewer|planner-fallback|worker-fallback|reviewer-fallback], /app-profile [history|planner|workers|reviewer|planner-fallback|worker-fallback|reviewer-fallback], /providers, /provider add-deepseek|add-deepseek-manual|add-zai <id> <credential-target>, /provider add|add-manual <factory> <id> <credential-target>, /provider set-models <id> [models], /provider capacity <id> <1..20|none>, /provider refresh <id>, /extension list|skills|skill load <contribution-id>|enable|disable|trust|untrust|deny|import|changes, /assist start|observe|navigate|click|upload|download|send|capture|takeover|release|reconnect|status|stop, /pause, /resume, /cancel, /approvals, /approve <id>, /deny <id>, /undo <id>, /undo apply <id>, /comment <task:id|role> <text>, /comment resolve <id> <evidence>, /comments, /questions, /proposals, /proposal approve <id>, /proposal remove <id>, /proposal edit <id> <text>, /handoff export <directory>|inspect <directory>|preview, /changes, /doctor, /explain [turn|staffing|fallback|skill], /artifacts, /verdicts, /workflows, /search <text>, /help, /steer planner|task:<id> <message>. Use none to clear a fallback; project fallbacks otherwise inherit application settings. Plain text adds direction." + Announced(), run);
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

    private ModelAttempt[] UsageFor(FixtureRun? run) =>
        (state.Attempts ?? []).Where(attempt => attempt.RunId == run?.Id &&
            attempt.Outcome is not (AttemptOutcome.Pending or AttemptOutcome.NotSent)).ToArray();

    private Reply QueryUsage(string text, FixtureRun? run)
    {
        const string help = "Use /usage [--all] [--run id] [--project path] [--since time] [--until time] [--timezone id] [--by model|role|connection|task|run|project] [--role planner|worker|reviewer] [--model connection/model] [--task id] [--attempt id] [--purpose \"operation purpose\"]. Quote paths and purpose text that contain spaces. Times may be ISO 8601 with an offset, or local wall time interpreted in --timezone.";
        if (!TrySplitUsageQuery(text, out var fields))
            return new(help, run);
        var filters = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var offset = 1; offset < fields.Length;)
        {
            if (fields[offset] == "--all")
            {
                if (!filters.TryAdd("--all", "true")) return new(help, run);
                offset++;
                continue;
            }
            if (offset + 1 >= fields.Length || fields[offset] is not ("--run" or "--project" or "--since" or "--until" or "--timezone" or
                    "--by" or "--role" or "--model" or "--task" or "--attempt" or "--purpose") ||
                fields[offset + 1].StartsWith("--", StringComparison.Ordinal) ||
                !filters.TryAdd(fields[offset], fields[offset + 1]))
                return new(help, run);
            offset += 2;
        }
        var by = filters.GetValueOrDefault("--by");
        var role = filters.GetValueOrDefault("--role");
        var model = filters.GetValueOrDefault("--model");
        var task = filters.GetValueOrDefault("--task");
        var purpose = filters.GetValueOrDefault("--purpose");
        if (purpose is { Length: 0 }) return new(help, run);
        var allRuns = filters.ContainsKey("--all");
        Guid? runId = null;
        if (filters.TryGetValue("--run", out var runText))
        {
            if (!Guid.TryParse(runText, out var parsedRun)) return new(help, run);
            runId = parsedRun;
        }
        string? projectPath = null;
        if (filters.TryGetValue("--project", out var projectText))
        {
            if (string.IsNullOrWhiteSpace(projectText)) return new(help, run);
            try { projectPath = CanonicalProjectPath(projectText); }
            catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
            { return new(help, run); }
        }
        var timeZoneId = filters.GetValueOrDefault("--timezone") ?? "UTC";
        TimeZoneInfo timeZone;
        try { timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId); }
        catch (Exception error) when (error is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        { return new(help, run); }
        DateTimeOffset? since = null;
        if (filters.TryGetValue("--since", out var sinceText))
        {
            if (!TryParseUsageInstant(sinceText, timeZone, out var parsedSince)) return new(help, run);
            since = parsedSince;
        }
        DateTimeOffset? until = null;
        if (filters.TryGetValue("--until", out var untilText))
        {
            if (!TryParseUsageInstant(untilText, timeZone, out var parsedUntil)) return new(help, run);
            until = parsedUntil;
        }
        if (since is { } start && until is { } end && start > end) return new(help, run);
        Guid? attemptId = null;
        if (filters.TryGetValue("--attempt", out var attemptText))
        {
            if (!Guid.TryParse(attemptText, out var parsedAttempt)) return new(help, run);
            attemptId = parsedAttempt;
        }
        if (by is not (null or "model" or "role" or "connection" or "task" or "run" or "project") ||
            role is not (null or "planner" or "worker" or "reviewer"))
            return new(help, run);

        var allAttempts = (state.Attempts ?? []).Where(attempt =>
            attempt.Outcome is not (AttemptOutcome.Pending or AttemptOutcome.NotSent)).ToArray();
        var historicalScope = allRuns || runId != null || projectPath != null || since != null || until != null || attemptId != null;
        var all = historicalScope ? allAttempts : UsageFor(run);
        var firstByOperation = new HashSet<Guid>();
        var retryIds = allAttempts.Where(attempt => !firstByOperation.Add(attempt.OperationId)).Select(attempt => attempt.Id).ToHashSet();
        var selected = all.Where(attempt => (role == null || attempt.Role == role) &&
            (model == null || ModelKey(attempt) == model) && (task == null || attempt.TaskId == task) &&
            (attemptId == null || attempt.Id == attemptId) &&
            (purpose == null || string.Equals(attempt.Purpose, purpose, StringComparison.OrdinalIgnoreCase)) &&
            (runId == null || attempt.RunId == runId) &&
            (projectPath == null || attempt.ProjectRoot != null &&
                string.Equals(CanonicalProjectPath(attempt.ProjectRoot), projectPath, StringComparison.OrdinalIgnoreCase)) &&
            (since == null || attempt.CreatedAt >= since) && (until == null || attempt.CreatedAt <= until)).ToArray();
        var usage = UsageSummary.From(selected, retryIds);
        var groups = by == null ? [] : selected.GroupBy(attempt => by switch
            {
                "role" => attempt.Role,
                "connection" => attempt.Route.ConnectionId,
                "task" => attempt.TaskId ?? "(no task)",
                "run" => attempt.RunId.ToString("D"),
                "project" => attempt.ProjectRoot ?? "(no project)",
                _ => ModelKey(attempt)
            })
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new UsageGroup(group.Key, UsageSummary.From(group, retryIds))).ToArray();
        var details = selected.OrderBy(attempt => attempt.CreatedAt).ThenBy(attempt => attempt.Id)
            .Select(UsageAttemptDetail.From).ToArray();
        var filterSummary = new List<string>();
        if (allRuns) filterSummary.Add("all runs and projects");
        if (runId is { } selectedRun) filterSummary.Add($"run {selectedRun:D}");
        if (projectPath != null) filterSummary.Add($"project {projectPath}");
        if (since != null || until != null)
            filterSummary.Add($"window {since?.ToString("O") ?? "beginning"} through {until?.ToString("O") ?? "now"} ({timeZoneId})");
        var message = string.Join(Environment.NewLine,
            (filterSummary.Count == 0 ? Array.Empty<string>() : [$"Filters · {string.Join("; ", filterSummary)}"])
            .Append(UsageText.Detailed(usage))
            .Concat(groups.Select(group => $"{group.Key} · {UsageText.Detailed(group.Usage)}"))
            .Append(details.Length == 0 ? "Attempts: none" : "Attempts")
            .Concat(details.Select(UsageText.Attempt)));
        return new(message, run, usage, Breakdown: new(by, groups, role, model, task, details, purpose, attemptId,
            runId, projectPath, since, until, timeZoneId, allRuns));

        static string ModelKey(ModelAttempt attempt) =>
            $"{attempt.Route.ConnectionId}/{attempt.ResolvedModel ?? attempt.Route.ModelId}";
    }

    private static string CanonicalProjectPath(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool TryParseUsageInstant(string text, TimeZoneInfo timeZone, out DateTimeOffset instant)
    {
        if (HasExplicitOffset(text) && DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var withOffset))
        {
            instant = withOffset.ToUniversalTime();
            return true;
        }
        if (!DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var localTime))
        {
            instant = default;
            return false;
        }
        localTime = DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified);
        if (timeZone.IsInvalidTime(localTime) || timeZone.IsAmbiguousTime(localTime))
        {
            instant = default;
            return false;
        }
        instant = new DateTimeOffset(localTime, timeZone.GetUtcOffset(localTime)).ToUniversalTime();
        return true;
    }

    private static bool HasExplicitOffset(string text)
    {
        if (text.EndsWith('Z') || text.EndsWith('z')) return true;
        var timeStart = Math.Max(text.IndexOf('T'), text.IndexOf(' '));
        return timeStart >= 0 && Math.Max(text.LastIndexOf('+'), text.LastIndexOf('-')) > timeStart;
    }

    private static bool TrySplitUsageQuery(string text, out string[] fields)
    {
        var values = new List<string>();
        var value = new StringBuilder();
        var quoted = false;
        var started = false;
        foreach (var character in text)
        {
            if (character == '"')
            {
                quoted = !quoted;
                started = true;
            }
            else if (char.IsWhiteSpace(character) && !quoted)
            {
                if (!started) continue;
                values.Add(value.ToString());
                value.Clear();
                started = false;
            }
            else
            {
                value.Append(character);
                started = true;
            }
        }
        if (quoted)
        {
            fields = [];
            return false;
        }
        if (started) values.Add(value.ToString());
        fields = values.ToArray();
        return fields.Length > 0;
    }

    private Reply Price(Guid commandId, string text, FixtureRun? run)
    {
        var fields = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        const string help = "Use /price list, /price history <connection> <model>, or /price set <connection> <model> <currency> <input-per-million> <output-per-million> [cached-input-per-million].";
        if (fields.Length == 1 || fields is ["/price", "list"])
        {
            var latest = (state.PriceRevisions ?? []).GroupBy(price => price.Route)
                .Select(group => group.OrderByDescending(price => price.Revision).First())
                .OrderBy(price => price.Route.ConnectionId, StringComparer.Ordinal)
                .ThenBy(price => price.Route.ModelId, StringComparer.Ordinal).ToArray();
            return new(latest.Length == 0 ? "No model prices configured." : string.Join(Environment.NewLine,
                latest.Select(FormatPrice)), run);
        }
        if (fields is ["/price", "history", var connection, var model])
        {
            var history = (state.PriceRevisions ?? []).Where(price => price.Route == new ModelRoute(connection, model))
                .OrderBy(price => price.Revision).ToArray();
            return new(history.Length == 0 ? "No price history for that exact model route." :
                string.Join(Environment.NewLine, history.Select(FormatPrice)), run);
        }
        if (fields.Length is < 7 or > 8 || fields[1] != "set") return new(help, run);
        var route = new ModelRoute(fields[2], fields[3]);
        var currency = fields[4].ToUpperInvariant();
        if (!Routes().Contains(route)) return new("Choose a model route from /models before setting its price.", run);
        if (!ValidCurrency(currency) || !TryPriceRate(fields[5], out var input) ||
            !TryPriceRate(fields[6], out var output) ||
            (fields.Length == 8 && !TryPriceRate(fields[7], out _)))
            return new(help + " Rates must be nonnegative decimal amounts in the selected currency per million tokens.", run);
        decimal? cached = fields.Length == 8 && TryPriceRate(fields[7], out var cacheRate) ? cacheRate : null;
        var revision = checked((state.PriceRevisions ?? []).Where(price => price.Route == route)
            .Select(price => price.Revision).DefaultIfEmpty().Max() + 1);
        var price = new ModelPriceRevision(route, revision, currency, input, output, cached, DateTimeOffset.UtcNow, commandId);
        var reply = new Reply($"Saved price revision {revision}: {FormatPrice(price)}", run);
        Save(state with
        {
            PriceRevisions = [.. state.PriceRevisions ?? [], price],
            Receipts = new(state.Receipts) { [commandId] = reply }
        });
        return reply;

        static string FormatPrice(ModelPriceRevision price) =>
            $"{price.Route.ConnectionId}/{price.Route.ModelId} rev {price.Revision} · {price.Currency} " +
            $"input {FormatRate(price.InputPerMillion)}/M · output {FormatRate(price.OutputPerMillion)}/M" +
            (price.CachedInputPerMillion is { } cache ? $" · cached input {FormatRate(cache)}/M" : "") +
            $" · saved {price.SavedAt:O}";

        static string FormatRate(decimal rate) => rate.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
    }

    private Reply ReconcileCharge(Guid commandId, string text, FixtureRun? run)
    {
        var fields = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        const string help = "Use /charge <attempt-id> <amount> <currency> to record a late provider-reported charge.";
        if (fields.Length != 4 || !Guid.TryParse(fields[1], out var attemptId) ||
            !decimal.TryParse(fields[2], System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture, out var amount) || amount < 0 ||
            !ValidCurrency(fields[3].ToUpperInvariant()))
            return new(help, run);
        var attempts = (state.Attempts ?? []).ToArray();
        var index = Array.FindIndex(attempts, attempt => attempt.Id == attemptId && attempt.RunId == run?.Id);
        if (index < 0) return new("No attempt with that ID exists in the selected run.", run);
        var existing = attempts[index].ProviderCharges ?? [];
        var charge = new ProviderCharge(new(amount, fields[3].ToUpperInvariant()),
            "manual provider reconciliation", DateTimeOffset.UtcNow, commandId);
        var reply = new Reply($"Recorded provider charge {FormatMoney(charge.Amount.Amount)} {charge.Amount.Currency} for attempt {attemptId:D}. " +
            "It replaces the estimate for spend while the original estimate and price revision remain in the ledger.", run);
        Save(state with
        {
            Attempts = [.. attempts.Take(index), attempts[index] with { ProviderCharges = [.. existing, charge] }, .. attempts.Skip(index + 1)],
            Receipts = new(state.Receipts) { [commandId] = reply }
        });
        return reply;
    }

    private ModelPriceRevision? CurrentPrice(ModelRoute route) => (state.PriceRevisions ?? [])
        .Where(price => price.Route == route).OrderByDescending(price => price.Revision).FirstOrDefault();

    private static CostEstimate? EstimateCost(ModelPriceRevision? price, TokenUsage? tokens)
    {
        if (price == null || tokens is not { Input: { } input, Output: { } output }) return null;
        decimal inputCost;
        if (price.CachedInputPerMillion is { } cachedRate)
        {
            if (tokens.CacheHitsIncludedInInput is not { } cacheHits || cacheHits < 0 || cacheHits > input) return null;
            inputCost = checked((decimal)(input - cacheHits) * price.InputPerMillion + (decimal)cacheHits * cachedRate);
        }
        else inputCost = checked((decimal)input * price.InputPerMillion);
        var amount = decimal.Round(checked((inputCost + (decimal)output * price.OutputPerMillion) / 1_000_000m),
            6, MidpointRounding.AwayFromZero);
        return new(new(amount, price.Currency), price.Revision, DateTimeOffset.UtcNow);
    }

    private static bool TryPriceRate(string text, out decimal rate) =>
        decimal.TryParse(text, System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out rate) && rate >= 0;

    private static bool ValidCurrency(string currency) => currency.Length == 3 &&
        currency.All(character => character is >= 'A' and <= 'Z');

    private static string FormatMoney(decimal amount) =>
        amount.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);

    private ProjectModelProfile? SelectedProfile() =>
        state.Project == null ? null : state.Profiles?.GetValueOrDefault(state.Project.Root.ToUpperInvariant());

    private ProjectModelProfile? EffectiveProfile()
    {
        var project = SelectedProfile();
        var application = state.ApplicationProfile;
        if (project == null) return application;
        if (application == null) return project;
        var projectFallbacks = project.Fallbacks ?? new ModelFallbackProfile();
        var applicationFallbacks = application.Fallbacks ?? new ModelFallbackProfile();
        return new(project.Planner ?? application.Planner,
            project.Workers is { Length: > 0 } ? project.Workers : application.Workers,
            project.Reviewer ?? application.Reviewer, project.Revision,
            new(projectFallbacks.Planner ?? applicationFallbacks.Planner,
                projectFallbacks.Worker ?? applicationFallbacks.Worker,
                projectFallbacks.Reviewer ?? applicationFallbacks.Reviewer));
    }

    private static ModelRoute[] ProfileRoutes(ProjectModelProfile profile) =>
        new[] { profile.Planner, profile.Reviewer, profile.Fallbacks?.Planner, profile.Fallbacks?.Worker, profile.Fallbacks?.Reviewer }
            .OfType<ModelRoute>().Concat(profile.Workers ?? []).Distinct().ToArray();

    private ModelProfileRevisionSnapshot CurrentProfileRevisions() =>
        new(state.ApplicationProfile?.Revision ?? 0, SelectedProfile()?.Revision ?? 0);

    private ModelProfileRevision[] ProfileRevisions(string scope, ProjectContext? project) =>
        (state.ProfileHistory ?? []).Where(revision => revision.Scope == scope &&
            (scope == "application" || project != null &&
                string.Equals(revision.ProjectRoot, project.Root, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(revision => revision.Revision).ToArray();

    private Reply ModelProfile(Guid id, string text, FixtureRun? run, bool application)
    {
        var project = application ? null : state.Project;
        if (!application && project == null) return new("Select a project first.", run);
        var profile = (application ? state.ApplicationProfile : SelectedProfile()) ?? new ProjectModelProfile();
        var command = application ? "/app-profile" : "/profile";
        if (text == $"{command} history")
        {
            var history = ProfileRevisions(application ? "application" : "project", project);
            var scope = application ? "application" : "project";
            var message = history.Length == 0 ? $"No saved {scope} model profile revisions." :
                string.Join(Environment.NewLine, history.Select(revision =>
                    $"r{revision.Revision} · {revision.SavedAt.UtcDateTime:u} · command {revision.CommandId:D}"));
            return new(message, run, Project: project, Profile: profile, ProfileHistory: history);
        }
        if (text == command)
            return new(JsonSerializer.Serialize(profile), run, Project: project, Models: Routes(), Profile: profile,
                ProfileHistory: ProfileRevisions(application ? "application" : "project", project));
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var profileRole = parts.Length > 1 ? parts[1] : "";
        var fallbackRole = profileRole switch
        {
            "planner-fallback" => "planner",
            "worker-fallback" => "worker",
            "reviewer-fallback" => "reviewer",
            _ => null
        };
        var fallbackCommand = fallbackRole != null;
        if (parts.Length < 3 || parts[1] is not ("planner" or "workers" or "reviewer" or
                "planner-fallback" or "worker-fallback" or "reviewer-fallback") ||
            (parts[1] != "workers" && parts.Length != 3) || parts.Length > 22)
            return new($"Use {command} planner|workers|reviewer|planner-fallback|worker-fallback|reviewer-fallback <connection>/<model> [...]. Use none to clear this profile's fallback; project profiles otherwise inherit the application fallback.", run);

        if (fallbackCommand && parts[2] == "none")
        {
            var fallbacks = profile.Fallbacks ?? new ModelFallbackProfile();
            profile = profile with
            {
                Fallbacks = fallbackRole switch
                {
                    "planner" => fallbacks with { Planner = null },
                    "worker" => fallbacks with { Worker = null },
                    _ => fallbacks with { Reviewer = null }
                }
            };
            return SaveModelProfile(id, project, profile, run);
        }

        var selected = new List<ModelRoute>();
        foreach (var key in parts.Skip(2))
        {
            var route = Routes().FirstOrDefault(candidate => $"{candidate.ConnectionId}/{candidate.ModelId}" == key);
            if (route == null) return new($"Model route unavailable: {key}.", run);
            selected.Add(route);
        }
        profile = parts[1] switch
        {
            "planner" => profile with { Planner = selected[0] },
            "workers" => profile with { Workers = selected.ToArray() },
            "reviewer" => profile with { Reviewer = selected[0] },
            "planner-fallback" => profile with { Fallbacks = (profile.Fallbacks ?? new()) with { Planner = selected[0] } },
            "worker-fallback" => profile with { Fallbacks = (profile.Fallbacks ?? new()) with { Worker = selected[0] } },
            _ => profile with { Fallbacks = (profile.Fallbacks ?? new()) with { Reviewer = selected[0] } }
        };
        return SaveModelProfile(id, project, profile, run);
    }

    private Reply SaveModelProfile(Guid id, ProjectContext? project, ProjectModelProfile profile, FixtureRun? run)
    {
        if (project == null)
        {
            var revisionNumber = checked(Math.Max(state.ApplicationProfile?.Revision ?? 0,
                (state.ProfileHistory ?? []).Where(item => item.Scope == "application")
                    .Select(item => item.Revision).DefaultIfEmpty(0).Max()) + 1);
            var savedProfile = profile with { Revision = revisionNumber, Workers = profile.Workers?.ToArray() };
            var revision = new ModelProfileRevision("application", revisionNumber, DateTimeOffset.UtcNow, id, savedProfile);
            ModelProfileRevision[] history = [.. state.ProfileHistory ?? [], revision];
            var applicationReply = new Reply("Application model profile saved.", run,
                Profile: savedProfile, ProfileHistory: history.Where(item => item.Scope == "application").ToArray());
            Save(state with { ApplicationProfile = savedProfile, ProfileHistory = history,
                Receipts = new(state.Receipts) { [id] = applicationReply } });
            return applicationReply;
        }
        var projectKey = project.Root.ToUpperInvariant();
        var currentProjectProfile = state.Profiles?.GetValueOrDefault(projectKey);
        var projectRevisionNumber = checked(Math.Max(currentProjectProfile?.Revision ?? 0,
            (state.ProfileHistory ?? []).Where(item => item.Scope == "project" &&
                    string.Equals(item.ProjectRoot, project.Root, StringComparison.OrdinalIgnoreCase))
                .Select(item => item.Revision).DefaultIfEmpty(0).Max()) + 1);
        var projectProfile = profile with { Revision = projectRevisionNumber, Workers = profile.Workers?.ToArray() };
        var projectRevision = new ModelProfileRevision("project", projectRevisionNumber, DateTimeOffset.UtcNow,
            id, projectProfile, project.Root);
        ModelProfileRevision[] nextHistory = [.. state.ProfileHistory ?? [], projectRevision];
        var profiles = new Dictionary<string, ProjectModelProfile>(state.Profiles ?? [])
        {
            [projectKey] = projectProfile
        };
        var reply = new Reply("Project model profile saved.", run,
            Project: project, Profile: projectProfile,
            ProfileHistory: nextHistory.Where(item => item.Scope == "project" &&
                string.Equals(item.ProjectRoot, project.Root, StringComparison.OrdinalIgnoreCase)).ToArray());
        Save(state with { Profiles = profiles, ProfileHistory = nextHistory,
            Receipts = new(state.Receipts) { [id] = reply } });
        return reply;
    }

    private Reply Workers(Guid id, string text, FixtureRun? run)
    {
        if (text == "/workers")
        {
            RefreshProgressForecast();
            run = state.Run;
            return WorkerReply(run, CurrentWorkers(run));
        }
        if (run == null || run.Steps == 20) return SaveNextRunWorkerLimit(id, text, run);
        var staffing = ExistingStaffing(run);
        if (text == "/workers auto")
            return ChangeStaffing(id, run, staffing with { Manual = false }, "Worker ownership", "Auto");
        if (!int.TryParse(text.AsSpan(9), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var limit) || limit is < 1 or > 20)
            return new("Use /workers with an integer from 1 through 20 or auto.", run);

        return ChangeStaffing(id, run, staffing with { Manual = true }, "Worker limit",
            limit.ToString(System.Globalization.CultureInfo.InvariantCulture), limit);
    }

    private Reply RemainingEffort(Guid id, string text, FixtureRun? run)
    {
        const string usage = "Use /estimate task:<id> <remaining-minutes> with an integer between 1 and 1000000 minutes.";
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !parts[1].StartsWith("task:", StringComparison.Ordinal) || parts[1].Length == 5 ||
            !int.TryParse(parts[2], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var minutes) ||
            minutes is < 1 or > StaffingForecast.MaximumTaskEstimateMinutes)
            return new(usage, run);
        if (run == null || run.Steps == 20) return new("No active run.", run);
        if (state.Plan is not { Length: > 0 } plan)
            return new("There is no saved task plan to update.", run);

        var taskId = parts[1][5..];
        var taskIndex = Array.FindIndex(plan, task => task.Id == taskId);
        if (taskIndex < 0) return new($"Task {taskId} is not in the active plan.", run, Plan: plan);
        if (CompletedPlanTasks(state).Contains(taskId))
            return new($"Task {taskId} is already integrated.", run, Plan: plan);
        if (plan[taskIndex].ReviewEstimatedMinutes is { } reviewMinutes && minutes < reviewMinutes)
            return new($"Total remaining effort for {taskId} cannot be lower than its {reviewMinutes}-minute review estimate.",
                run, Plan: plan);

        var priorMinutes = plan[taskIndex].EstimatedMinutes;
        if (priorMinutes == minutes)
        {
            var current = CurrentWorkers(run);
            var unchangedReply = new Reply($"Task {taskId} already has {minutes} remaining minutes.", run,
                Workers: current, Plan: plan);
            Save(state with { Receipts = new(state.Receipts) { [id] = unchangedReply } });
            return unchangedReply;
        }

        var updatedPlan = plan.ToArray();
        updatedPlan[taskIndex] = updatedPlan[taskIndex] with { EstimatedMinutes = minutes };
        var oldValue = priorMinutes?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";
        return UpdatePlanEffort(id, run, updatedPlan, taskId, "Task effort estimate",
            $"{oldValue} to {minutes} remaining minutes", $"Updated {taskId} remaining effort to {minutes} minutes.");
    }

    private Reply RemainingReviewEffort(Guid id, string text, FixtureRun? run)
    {
        const string usage = "Use /estimate-review task:<id> <remaining-minutes> with an integer between 1 and 1000000 minutes.";
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !parts[1].StartsWith("task:", StringComparison.Ordinal) || parts[1].Length == 5 ||
            !int.TryParse(parts[2], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var minutes) ||
            minutes is < 1 or > StaffingForecast.MaximumTaskEstimateMinutes)
            return new(usage, run);
        if (run == null || run.Steps == 20) return new("No active run.", run);
        if (run.Models?.Reviewer == null) return new("A reviewer is not configured for this run.", run);
        if (state.Plan is not { Length: > 0 } plan)
            return new("There is no saved task plan to update.", run);

        var taskId = parts[1][5..];
        var taskIndex = Array.FindIndex(plan, task => task.Id == taskId);
        if (taskIndex < 0) return new($"Task {taskId} is not in the active plan.", run, Plan: plan);
        if (CompletedPlanTasks(state).Contains(taskId))
            return new($"Task {taskId} is already integrated.", run, Plan: plan);
        if (plan[taskIndex].EstimatedMinutes is not { } totalMinutes)
            return new($"Task {taskId} needs a total remaining estimate before its review estimate can be set.", run, Plan: plan);
        if (minutes > totalMinutes)
            return new($"Review effort for {taskId} cannot exceed its {totalMinutes}-minute total estimate.", run, Plan: plan);

        var priorMinutes = plan[taskIndex].ReviewEstimatedMinutes;
        if (priorMinutes == minutes)
        {
            var current = CurrentWorkers(run);
            var unchanged = new Reply($"Task {taskId} already has {minutes} remaining review minutes.", run,
                Workers: current, Plan: PlanWithRemainingEffort(state, DateTimeOffset.UtcNow));
            Save(state with { Receipts = new(state.Receipts) { [id] = unchanged } });
            return unchanged;
        }

        var updatedPlan = plan.ToArray();
        updatedPlan[taskIndex] = updatedPlan[taskIndex] with { ReviewEstimatedMinutes = minutes };
        var oldValue = priorMinutes?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";
        return UpdatePlanEffort(id, run, updatedPlan, taskId, "Task review effort estimate",
            $"{oldValue} to {minutes} remaining review minutes", $"Updated {taskId} remaining review effort to {minutes} minutes.");
    }

    private Reply UpdatePlanEffort(Guid id, FixtureRun run, PlannedTask[] updatedPlan, string taskId,
        string eventKind, string eventText, string confirmation)
    {
        var previousStaffing = ExistingStaffing(run);
        var estimateRun = Append(run, eventKind, eventText, taskId);
        var forecastState = state with { Run = estimateRun, Plan = updatedPlan };
        var staffing = ForecastStaffing(previousStaffing, forecastState) with
        {
            Version = checked(previousStaffing.Version + 1)
        };
        var limit = EffectiveWorkerLimit(staffing);
        run = estimateRun with { Staffing = staffing };
        run = RecordAutomaticLimit(run, limit);
        var workerStatus = new WorkerStatus(workQueue?.Occupancy.Active ?? 0, limit, staffing);
        var replyWithWorkers = WorkerReply(run, workerStatus);
        var reply = new Reply($"{confirmation} {replyWithWorkers.Message}", run,
            Workers: workerStatus, Plan: PlanWithRemainingEffort(forecastState with { Run = run }, DateTimeOffset.UtcNow));
        var changedLimit = limit != state.WorkerLimit;
        Save(state with
        {
            Run = run,
            Plan = updatedPlan,
            WorkerLimit = limit,
            WorkerLimitManual = staffing.Manual,
            Receipts = new(state.Receipts) { [id] = reply }
        });
        if (changedLimit) ApplyWorkerLimit(limit);
        return reply;
    }

    private Reply SaveNextRunWorkerLimit(Guid id, string text, FixtureRun? run)
    {
        if (text == "/workers auto")
        {
            var staffing = new RunStaffing(DateTimeOffset.UtcNow);
            var reply = new Reply("Worker limit set to Auto for the next run.", run,
                Workers: new(0, 2, staffing));
            Save(state with
            {
                WorkerLimit = 2,
                WorkerLimitManual = false,
                Receipts = new(state.Receipts) { [id] = reply }
            });
            return reply;
        }
        if (!int.TryParse(text.AsSpan(9), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var limit) || limit is < 1 or > 20)
            return new("Use /workers with an integer from 1 through 20 or auto.", run,
                Workers: CurrentWorkers(run));

        var manual = new RunStaffing(DateTimeOffset.UtcNow, Manual: true);
        var saved = new Reply("Worker limit saved for the next run.", run, Workers: new(0, limit, manual));
        Save(state with
        {
            WorkerLimit = limit,
            WorkerLimitManual = true,
            Receipts = new(state.Receipts) { [id] = saved }
        });
        return saved;
    }

    private Reply Deadline(Guid id, string text, FixtureRun? run)
    {
        if (text == "/deadline")
            return new(CurrentWorkers(run).Staffing?.Deadline is { } deadline
                ? $"Delivery target {deadline.ToLocalTime():yyyy-MM-dd HH:mm zzz}." : "No delivery target.", run,
                Workers: CurrentWorkers(run));
        if (run == null || run.Steps == 20) return new("No active run.", run);
        var staffing = ExistingStaffing(run);
        if (!DeliveryDeadline.TryResolve(text[10..], staffing.StartedAt, TimeZoneInfo.Local, out var target))
            return new("Use /deadline with YYYY-MM-DD, a duration such as 15d or 1mo, or none.", run);
        return ChangeStaffing(id, run, staffing with { Deadline = target }, "Delivery target",
            target?.ToString("O") ?? "None");
    }

    private Reply Planning(Guid id, string text, FixtureRun? run)
    {
        var policy = run?.Policy ?? new PlanningPolicy();
        if (text == "/planning")
            return new(run == null ? "No active run." : DescribePolicy(policy), run);
        if (run == null || run.Steps == 20) return new("No active run.", run);
        if (text == "/planning unload") return SavePlanningPolicy(id, run, policy with { Skill = null });
        if (text == "/planning reset") return SavePlanningPolicy(id, run, policy with { Instructions = null });
        const string instructions = "/planning instructions ";
        if (text.StartsWith(instructions, StringComparison.Ordinal))
            return SavePlanningPolicy(id, run, policy with { Instructions = text[instructions.Length..].Trim() });
        return new("Use /planning, /planning instructions <text>, /planning reset, or /planning unload.", run);
    }

    private Reply SavePlanningPolicy(Guid id, FixtureRun run, PlanningPolicy policy)
    {
        policy = policy with { Revision = checked(policy.Revision + 1) };
        var summary = DescribePolicy(policy);
        run = Append(run with { Policy = policy }, "Planning policy", summary);
        var reply = new Reply(summary, run);
        var decision = NewDecision(state, run.Id, "skill-plan",
            policy.Skill != null ? $"Loaded planning skill {policy.Skill.Name} (policy r{policy.Revision})" : $"Updated planning policy r{policy.Revision}",
            summary,
            "user instructions > planning skill > built-in decomposition",
            recordedDeadline: run.Staffing?.Deadline,
            policyRevision: policy.Revision,
            skillName: policy.Skill?.Name,
            skillSha256: policy.Skill?.Sha256,
            planRevision: state.PlanRevision > 0 ? state.PlanRevision : null,
            policyInstructions: policy.Instructions);
        Save(state with { Run = run, Decisions = [.. state.Decisions ?? [], decision], Receipts = new(state.Receipts) { [id] = reply } });
        workQueue?.NotifyChanged();
        return reply;
    }

    private static string DescribePolicy(PlanningPolicy policy) =>
        $"Planning policy {policy.Revision} · " +
        (policy.Skill is { } skill ? $"{skill.Name} · SHA-256 {skill.Sha256}" : "Built-in decomposition") +
        (policy.Instructions == null ? "" : $"\nUser instructions: {policy.Instructions}");

    private RunStaffing NewRunStaffing() => new(DateTimeOffset.UtcNow, Manual: state.WorkerLimitManual);

    private RunStaffing ExistingStaffing(FixtureRun run) => run.Staffing ??
        new(DateTimeOffset.UtcNow, Manual: state.WorkerLimitManual || state.WorkerLimit != 2 ||
            run.Events.Any(item => item.Kind == "Worker limit"));

    private WorkerStatus CurrentWorkers(FixtureRun? run) =>
        new(workQueue?.Occupancy.Active ?? 0, state.WorkerLimit,
            run == null || run.Steps == 20 ? new(DateTimeOffset.UtcNow, Manual: state.WorkerLimitManual) : ExistingStaffing(run));

    private static Reply WorkerReply(FixtureRun? run, WorkerStatus status)
    {
        var ownership = status.Staffing?.Manual == true ? "Manual" : "Auto";
        var forecast = status.Staffing?.Recommendation;
        var guidance = forecast == null ? "" : $" Recommended {forecast.Workers}. {forecast.Reason}";
        return new($"Workers {status.Active}/{status.Limit}{(status.Draining ? " draining" : "")} · {ownership}.{guidance}",
            run, Workers: status);
    }

    private Reply ChangeStaffing(Guid id, FixtureRun run, RunStaffing staffing, string kind, string detail,
        int? pinned = null)
    {
        staffing = ForecastStaffing(staffing, state) with { Version = checked(staffing.Version + 1) };
        var limit = pinned ?? EffectiveWorkerLimit(staffing);
        run = Append(run with { Staffing = staffing }, kind, detail);
        run = RecordAutomaticLimit(run, limit);
        var reply = WorkerReply(run, new(workQueue?.Occupancy.Active ?? 0, limit, staffing));
        var decision = NewDecision(state, run.Id, "staffing",
            $"{kind}: {detail}",
            $"worker limit {limit} ({(staffing.Manual ? "Manual" : "Auto")})",
            staffing.Manual ? "user manual override > deadline forecast" : "deadline forecast > default limit",
            recordedDeadline: staffing.Deadline,
            manualOverride: staffing.Manual,
            workerLimit: limit,
            recommendedWorkers: staffing.Recommendation?.Workers);
        Save(state with { Run = run, WorkerLimit = limit, WorkerLimitManual = staffing.Manual,
            Decisions = [.. state.Decisions ?? [], decision],
            Receipts = new(state.Receipts) { [id] = reply } });
        ApplyWorkerLimit(limit);
        return reply;
    }

    private static RunStaffing ForecastStaffing(RunStaffing staffing, State next)
    {
        if (next.Plan == null) return staffing with { Recommendation = null };
        var completed = CompletedPlanTasks(next);
        var remaining = next.FinalPublished ? [] : PlanWithRemainingEffort(next, DateTimeOffset.UtcNow)
            .Where(task => !completed.Contains(task.Id))
            .Select(task => task with { Prerequisites = task.Prerequisites.Where(id => !completed.Contains(id)).ToArray() })
            .ToArray();
        var capacity = ForecastProviderCapacity(next.Run);
        return staffing with { Recommendation = StaffingForecast.Recommend(remaining,
            staffing.Deadline - DateTimeOffset.UtcNow, capacity.MaximumTotalTurns, capacity.Reason,
            reviewsEnabled: next.Run?.Models?.Reviewer != null,
            maximumWorkerTurns: capacity.MaximumWorkerTurns,
            maximumReviewerTurns: capacity.MaximumReviewerTurns,
            maximumProviderTurns: capacity.MaximumTotalTurns) };
    }

    private static PlannedTask[] PlanWithRemainingEffort(State snapshot, DateTimeOffset now)
    {
        var run = snapshot.Run;
        if (snapshot.Plan == null || run == null) return snapshot.Plan ?? [];
        var events = run.Events;
        var completed = CompletedPlanTasks(snapshot);
        return snapshot.Plan.Select(task =>
        {
            if (completed.Contains(task.Id) || task.EstimatedMinutes is not { } estimate) return task;
            var target = $"task:{task.Id}";
            var started = events.FirstOrDefault(item => item.Kind == "Coding" &&
                item.Text.StartsWith($"started {task.Id} ", StringComparison.Ordinal));
            if (started == null) return task;
            var latestEstimate = events.LastOrDefault(item =>
                (item.Kind is "Task effort estimate" or "Task review effort estimate") && item.Target == task.Id &&
                item.Number > started.Number);
            if (latestEstimate is { RecordedAt: null }) return task;
            var baseline = latestEstimate?.RecordedAt ?? started.RecordedAt;
            if (baseline == null) return task;

            var elapsed = TimeSpan.Zero;
            var workerElapsed = TimeSpan.Zero;
            var reviewElapsed = TimeSpan.Zero;
            var reviewBudget = run.Models?.Reviewer != null ? task.ReviewEstimatedMinutes : null;
            var workerComplete = false;
            var reviewComplete = false;
            DateTimeOffset? activeSince = null;
            var paused = false;
            var phase = EffortPhase.Work;
            var approvalActions = (snapshot.Actions ?? []).Where(action => action.RunId == run.Id &&
                (action.BindingTarget ?? action.Target) == target && action.Approval != ApprovalDecision.NotRequired)
                .ToDictionary(action => action.Id);
            var pendingApprovalActions = new HashSet<Guid>();
            foreach (var item in events.Where(item => item.Number >= started.Number))
            {
                if (item.Kind == "Lifecycle" && item.Text == RunLifecycle.Paused.ToString())
                {
                    AddInterval(activeSince, item.RecordedAt);
                    activeSince = null;
                    paused = true;
                    continue;
                }
                if (item.Kind == "Lifecycle" && item.Text == RunLifecycle.Cancelled.ToString())
                {
                    AddInterval(activeSince, item.RecordedAt);
                    activeSince = null;
                    paused = true;
                    break;
                }
                if (item.Kind == "Lifecycle" && item.Text == RunLifecycle.Running.ToString())
                {
                    var pendingApproval = pendingApprovalActions.Count > 0;
                    if (paused && !pendingApproval && phase != EffortPhase.Waiting) activeSince = item.RecordedAt;
                    paused = false;
                    continue;
                }

                if (item.Kind == "Coding" && item.Text.StartsWith($"started {task.Id} ", StringComparison.Ordinal))
                {
                    AddInterval(activeSince, item.RecordedAt);
                    phase = EffortPhase.Work;
                    workerComplete = false;
                    reviewComplete = false;
                    activeSince = item.RecordedAt;
                    continue;
                }

                if (item.Kind == "Coding" && item.Target == task.Id &&
                    item.Text.StartsWith($"review started {task.Id} ", StringComparison.Ordinal))
                {
                    AddInterval(activeSince, item.RecordedAt);
                    phase = EffortPhase.Review;
                    reviewComplete = false;
                    activeSince = item.RecordedAt;
                    continue;
                }

                if (item.Kind == "Coding" && item.Target == task.Id &&
                    item.Text.StartsWith($"review ended {task.Id} ", StringComparison.Ordinal))
                {
                    AddInterval(activeSince, item.RecordedAt);
                    activeSince = null;
                    phase = EffortPhase.Waiting;
                    reviewComplete = item.Text.EndsWith(" approved", StringComparison.Ordinal);
                    if (item.Text.EndsWith(" rejected", StringComparison.Ordinal)) workerComplete = false;
                    continue;
                }

                var approvalTarget = item.Target == target;
                if (item.Kind == "Tool intent" && approvalTarget && item.ActionId is { } actionId &&
                    approvalActions.ContainsKey(actionId))
                {
                    pendingApprovalActions.Add(actionId);
                    AddInterval(activeSince, item.RecordedAt);
                    activeSince = null;
                    continue;
                }
                var candidateReady = item.Kind == "Worker candidate ready" && item.Target == task.Id;
                var integrated = item.Kind == "Task integration published" && item.Target == task.Id ||
                    item.Kind == "Coding" && item.Text.StartsWith($"integrated {task.Id} ", StringComparison.Ordinal);
                if (candidateReady || integrated)
                {
                    AddInterval(activeSince, item.RecordedAt);
                    activeSince = null;
                    phase = EffortPhase.Waiting;
                    if (candidateReady) workerComplete = true;
                    continue;
                }

                if ((item.Kind is "Approval Allowed" or "Approval Denied") && approvalTarget &&
                    item.ActionId is { } resolvedActionId && pendingApprovalActions.Remove(resolvedActionId) &&
                    !paused && phase != EffortPhase.Waiting)
                    activeSince = item.RecordedAt;
            }
            var effectiveNow = run.Steps >= 20 && events.LastOrDefault()?.RecordedAt is { } terminalAt
                ? terminalAt : now;
            if (!paused) AddInterval(activeSince, effectiveNow);
            if (reviewBudget is { } reviewMinutes)
            {
                var workerMinutes = Math.Max(0, estimate - reviewMinutes - (int)Math.Floor(workerElapsed.TotalMinutes));
                var reviewRemaining = reviewComplete ? 0 :
                    Math.Max(0, reviewMinutes - (int)Math.Floor(reviewElapsed.TotalMinutes));
                var remainingMinutes = Math.Max(1, workerComplete ? reviewRemaining : workerMinutes + reviewRemaining);
                var remainingReviewMinutes = Math.Min(reviewRemaining, remainingMinutes);
                return remainingMinutes == estimate && remainingReviewMinutes == reviewMinutes ? task : task with
                {
                    EstimatedMinutes = remainingMinutes,
                    ReviewEstimatedMinutes = remainingReviewMinutes
                };
            }
            var consumed = (int)Math.Min(estimate - 1L, Math.Floor(elapsed.TotalMinutes));
            return consumed <= 0 ? task : task with { EstimatedMinutes = estimate - consumed };

            void AddInterval(DateTimeOffset? from, DateTimeOffset? to)
            {
                if (from == null || to == null || to <= from || to <= baseline) return;
                var effectiveStart = from < baseline ? baseline.Value : from.Value;
                if (to <= effectiveStart) return;
                var interval = to.Value - effectiveStart;
                elapsed += interval;
                if (phase == EffortPhase.Work) workerElapsed += interval;
                else if (phase == EffortPhase.Review) reviewElapsed += interval;
            }
        }).ToArray();
    }

    private enum EffortPhase { Work, Review, Waiting }

    private sealed record ForecastCapacity(int MaximumTotalTurns, int MaximumWorkerTurns,
        int MaximumReviewerTurns, string? Reason);

    private static ForecastCapacity ForecastProviderCapacity(FixtureRun? run)
    {
        if (run?.Models?.Workers is not { Length: > 0 } workers || run.RunProviders is not { Length: > 0 } providers)
            return new(20, 20, 20, null);
        var workerProviders = workers.Select(route => route.ConnectionId).Distinct(StringComparer.Ordinal).ToArray();
        var configured = workerProviders.Select(id => providers.FirstOrDefault(provider => provider.Id == id)).ToArray();
        // Missing or unspecified metadata cannot safely reduce the forecast's available capacity.
        var workerCapacityKnown = configured.All(provider => provider?.MaxConcurrentTurns != null);
        var maximumWorkerTurns = workerCapacityKnown
            ? (int)Math.Min(20, configured.Sum(provider => provider!.MaxConcurrentTurns!.Value)) : 20;

        var reviewerId = run.Models.Reviewer?.ConnectionId;
        var reviewerProvider = reviewerId == null ? null : providers.FirstOrDefault(provider => provider.Id == reviewerId);
        var reviewerCapacityKnown = reviewerId == null || reviewerProvider?.MaxConcurrentTurns != null;
        var maximumReviewerTurns = reviewerId == null || !reviewerCapacityKnown
            ? 20 : Math.Min(20, reviewerProvider!.MaxConcurrentTurns!.Value);

        var allProviderIds = reviewerId == null
            ? workerProviders
            : workerProviders.Append(reviewerId).Distinct(StringComparer.Ordinal).ToArray();
        var allProviders = allProviderIds.Select(id => providers.FirstOrDefault(provider => provider.Id == id)).ToArray();
        var totalCapacityKnown = allProviders.All(provider => provider?.MaxConcurrentTurns != null);
        var maximumTotalTurns = totalCapacityKnown
            ? (int)Math.Min(20, allProviders.Sum(provider => provider!.MaxConcurrentTurns!.Value)) : 20;

        var constraints = new List<string>();
        if (maximumWorkerTurns < 20)
            constraints.Add($"worker provider capacity allows at most {maximumWorkerTurns} worker turns");
        if (reviewerId != null && maximumReviewerTurns < 20)
            constraints.Add($"reviewer provider capacity allows at most {maximumReviewerTurns} review turns");
        if (maximumTotalTurns < 20)
            constraints.Add($"Provider capacity limits this forecast to at most {maximumTotalTurns} concurrent turns");
        return new(maximumTotalTurns, maximumWorkerTurns, maximumReviewerTurns,
            constraints.Count == 0 ? null : string.Join("; ", constraints) + ".");
    }

    private static HashSet<string> CompletedPlanTasks(State snapshot)
    {
        var completed = (snapshot.TaskPublications ?? []).Where(item => item.Published).Select(item => item.Task)
            .ToHashSet(StringComparer.Ordinal);
        if (snapshot.FormatPublished) completed.Add("format");
        if (snapshot.Run != null)
        {
            foreach (var item in snapshot.Run.Events.Where(item => item.Text.StartsWith("integrated ", StringComparison.Ordinal)))
            {
                var parts = item.Text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 3) completed.Add(parts[1]);
            }
        }
        if (snapshot.FinalPublished && snapshot.Plan != null)
            completed.UnionWith(snapshot.Plan.Select(task => task.Id));
        return completed;
    }

    internal Reply InspectModels(string text, FixtureRun? run)
    {
        var models = Routes();
        return new(string.Join("\n", models.Select(route => $"{route.ConnectionId}/{route.ModelId}")), run,
            Project: state.Project, Models: models, Profile: SelectedProfile(),
            ProfileHistory: ProfileRevisions("project", state.Project),
            Bindings: CopyBindings(state.Bindings));
    }

    internal Reply InspectProviders(FixtureRun? run)
    {
        var summaries = (state.Providers ?? []).Select(provider =>
        {
            var providerName = provider.Factory ?? (provider.Kind == ProviderKind.Zai ? "Z.ai" : "DeepSeek");
            var capacity = provider.MaxConcurrentTurns is { } maximum
                ? $" · max {maximum} concurrent turns" : " · concurrency unspecified";
            if (provider.ManualModelIds is { } manual)
                return $"{provider.Id} · {providerName} · manual · {manual.Length} models{capacity}";
            var catalog = (state.ProviderCatalogs ?? []).FirstOrDefault(item => item.Id == provider.Id);
            var freshness = catalog?.Failure ?? (catalog?.Snapshot == null ? "not refreshed" : "available");
            var lastSuccess = catalog?.Snapshot is { } snapshot ? $" · last refreshed {snapshot.RefreshedAt.UtcDateTime:u}" : "";
            return $"{provider.Id} · {providerName} · {freshness} · {catalog?.Snapshot?.Models.Count ?? 0} models{lastSuccess}{capacity}";
        }).ToArray();
        return new(summaries.Length == 0 ? "No provider connections configured." : string.Join("\n", summaries), run);
    }

    internal Reply InspectTasks(FixtureRun? run)
    {
        if (state.Plan is not { Length: > 0 }) return new("No saved task plan.", run);
        var plan = PlanWithRemainingEffort(state, DateTimeOffset.UtcNow);
        var lines = plan.Select(task =>
        {
            var status = TaskStatus(state, task);
            var dependencies = task.Prerequisites.Count == 0
                ? "none" : string.Join(", ", task.Prerequisites);
            var effort = FormatTaskEffort(task);
            return $"{task.Id} · {status} · depends on {dependencies} · remaining {effort}";
        });
        return new(string.Join(Environment.NewLine, lines), run, Plan: plan);
    }

    internal Reply InspectTask(string text, FixtureRun? run)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || parts[0] != "/task")
            return new("Use /task <id>.", run);
        if (state.Plan is not { Length: > 0 }) return new("No saved task plan.", run);
        var taskId = parts[1];
        var task = PlanWithRemainingEffort(state, DateTimeOffset.UtcNow)
            .SingleOrDefault(candidate => candidate.Id == taskId);
        if (task == null) return new($"Task {taskId} is not in the active plan.", run, Plan: state.Plan);

        var status = TaskStatus(state, task);
        var dependencies = task.Prerequisites.Count == 0
            ? "none" : string.Join(", ", task.Prerequisites);
        var effort = task.EstimatedMinutes is { } minutes ? $"{minutes} minutes" : "unknown";
        var reviewEffort = task.ReviewEstimatedMinutes is { } reviewMinutes
            ? $"{reviewMinutes} minutes" : run?.Models?.Reviewer == null ? "not required" : "unknown";
        var workerEffort = task.EstimatedMinutes is { } totalEffort && task.ReviewEstimatedMinutes is { } reviewShare
            ? $"{Math.Max(0, totalEffort - reviewShare)} minutes" : run?.Models?.Reviewer == null ? effort : "unknown";
        var binding = state.Bindings?.GetValueOrDefault($"task:{taskId}");
        var route = binding?.Pending is { } pending
            ? $"{FormatRoute(binding.Effective)} (pending {FormatRoute(pending)})"
            : FormatRoute(binding?.Effective);
        var candidate = (state.WorkerCandidates ?? []).LastOrDefault(item => item.Task == taskId);
        var publication = (state.TaskPublications ?? []).LastOrDefault(item => item.Task == taskId);
        var workspaceAction = (state.Actions ?? []).LastOrDefault(action => action.RunId == run?.Id &&
            action.Target == $"task:{taskId}" && action.WorkspacePath != null);
        var started = (run?.Events ?? []).LastOrDefault(item => item.Kind == "Coding" &&
            item.Text.StartsWith($"started {taskId} ", StringComparison.Ordinal));
        var evidence = new List<string>();
        if (candidate != null)
            evidence.Add($"Candidate commit {candidate.Commit} · worktree {candidate.Worktree}");
        else if (started != null) evidence.Add($"Start event: {started.Text}");
        if (publication != null)
            evidence.Add($"Publication {(publication.Published ? "published" : "pending")}: {publication.Intent.Candidate}");
        var blockers = new List<string>();
        var pendingApprovals = (state.Actions ?? []).Where(action => action.RunId == run?.Id &&
            (action.BindingTarget ?? action.Target) == $"task:{taskId}" && action.Approval == ApprovalDecision.Pending).ToArray();
        blockers.AddRange(pendingApprovals.Select(action => $"approval pending for {action.Operation}"));
        var incompleteDependencies = task.Prerequisites.Where(id => !CompletedPlanTasks(state).Contains(id)).ToArray();
        if (incompleteDependencies.Length > 0)
            blockers.Add($"waiting for prerequisites: {string.Join(", ", incompleteDependencies)}");
        if (run?.Lifecycle == RunLifecycle.Paused) blockers.Add("run is paused");
        else if (run?.Lifecycle == RunLifecycle.Cancelled) blockers.Add("run was cancelled");
        else if (run?.Steps == 20 && run.Lifecycle != RunLifecycle.Completed) blockers.Add("run ended before completion");
        if (candidate != null && publication is not { Published: true } && !CompletedPlanTasks(state).Contains(taskId))
            blockers.Add("candidate awaits integration publication");
        if (blockers.Count == 0) blockers.Add("none recorded");

        var details = new[]
        {
            $"Task {task.Id} · {status}",
            $"Outcome: {task.Outcome}",
            $"Acceptance: {task.Acceptance}",
            $"Dependencies: {dependencies}",
            $"Remaining estimate: {effort}",
            $"Worker effort: {workerEffort}",
            $"Reviewer effort: {reviewEffort}",
            $"Worker route: {route}",
            $"Worktree: {candidate?.Worktree ?? workspaceAction?.WorkspacePath ?? "not recorded"}",
            $"Evidence: {(evidence.Count == 0 ? "none recorded" : string.Join("; ", evidence))}",
            $"Blockers: {string.Join("; ", blockers)}"
        };
        return new(string.Join(Environment.NewLine, details), run, Plan: [task]);
    }

    private static string FormatTaskEffort(PlannedTask task)
    {
        if (task.EstimatedMinutes is not { } total) return "remaining unknown";
        if (task.ReviewEstimatedMinutes is not { } review) return $"remaining {total} min";
        return $"remaining {total} min ({Math.Max(0, total - review)} work + {review} review)";
    }

    private static string TaskStatus(State snapshot, PlannedTask task)
    {
        if (CompletedPlanTasks(snapshot).Contains(task.Id)) return "Integrated";
        if ((snapshot.Actions ?? []).Any(action => action.RunId == snapshot.Run?.Id &&
                (action.BindingTarget ?? action.Target) == $"task:{task.Id}" && action.Approval == ApprovalDecision.Pending))
            return "Approval pending";
        var incomplete = task.Prerequisites.Where(id => !CompletedPlanTasks(snapshot).Contains(id)).ToArray();
        if (incomplete.Length > 0) return $"Blocked by {string.Join(", ", incomplete)}";
        if ((snapshot.WorkerCandidates ?? []).Any(candidate => candidate.Task == task.Id)) return "Candidate ready";
        if ((snapshot.Run?.Events ?? []).Any(item => item.Kind == "Coding" &&
                item.Text.StartsWith($"started {task.Id} ", StringComparison.Ordinal)))
            return snapshot.Run?.Lifecycle == RunLifecycle.Paused ? "Paused" : "In progress";
        return "Waiting";
    }

    private static string FormatRoute(ModelRoute? route) => route == null
        ? "not assigned" : $"{route.ConnectionId}/{route.ModelId}";

    private void SaveWithStaffing(State next)
    {
        var run = next.Run!;
        var previous = ExistingStaffing(run);
        var staffing = ForecastStaffing(previous, next);
        if (staffing == previous)
        {
            Save(next);
            return;
        }
        staffing = staffing with { Version = checked(previous.Version + 1) };
        var limit = EffectiveWorkerLimit(staffing);
        run = RecordAutomaticLimit(run with { Staffing = staffing }, limit);
        var changedLimit = limit != state.WorkerLimit;
        Save(next with { Run = run, WorkerLimit = limit, WorkerLimitManual = staffing.Manual });
        if (changedLimit) ApplyWorkerLimit(limit);
    }

    private void RefreshProgressForecast()
    {
        if (state.Plan == null || state.Run is not { Steps: < 20 } run) return;
        var previous = ExistingStaffing(run);
        if (ForecastStaffing(previous, state) == previous) return;
        SaveWithStaffing(state);
    }

    private int EffectiveWorkerLimit(RunStaffing staffing) => staffing.Manual ? state.WorkerLimit : staffing.Recommendation?.Workers ?? 2;

    private FixtureRun RecordAutomaticLimit(FixtureRun run, int limit) =>
        run.Staffing is { Manual: false, Recommendation: { } forecast } && limit != state.WorkerLimit
            ? Append(run, "Automatic worker limit", $"{state.WorkerLimit} to {limit} · estimated {forecast.Duration} · {forecast.Reason}")
            : run;

    private void ApplyWorkerLimit(int limit)
    {
        workQueue?.SetLimit(limit);
        var signal = limitChanged;
        limitChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        signal.TrySetResult();
    }

    public void AttachQueue(WorkQueue? queue)
    {
        lock (gate)
        {
            queue?.SetLimit(state.WorkerLimit);
            workQueue = queue;
        }
    }

    public Task WorkerLimitChanged()
    {
        lock (gate) return limitChanged.Task;
    }

    private Reply DecideApproval(Guid commandId, string text, FixtureRun? run)
    {
        if (run == null || run.Steps == 20) return new("No active run.", run);
        var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (!Guid.TryParse(parts[1], out var id)) return new("Use /approve <action-id> or /deny <action-id>.", run);

        var actions = (state.Actions ?? []).ToArray();
        var index = Array.FindIndex(actions, action => action.Id == id && action.RunId == run.Id);
        if (index < 0) return new("No matching approval.", run);
        var action = actions[index];
        if (action.Approval != ApprovalDecision.Pending ||
            action.Generation != (state.Bindings?.GetValueOrDefault(action.BindingTarget ?? action.Target)?.Generation ?? 0))
            return new("Approval is no longer pending for that generation.", run);

        var decision = parts[0] == "/approve" ? ApprovalDecision.Allowed : ApprovalDecision.Denied;
        actions[index] = action with { Approval = decision };
        run = Append(run, "Approval " + decision, action.Operation, action.BindingTarget ?? action.Target, actionId: id);
        var reply = new Reply($"Approval {decision.ToString().ToLowerInvariant()} for {id:D}.", run);
        SaveWithStaffing(state with { Run = run, Actions = actions, Receipts = new(state.Receipts) { [commandId] = reply } });
        workQueue?.NotifyChanged();
        return reply;
    }

    public async Task WaitForApprovalAsync(Guid id, CancellationToken cancellationToken)
    {
        while (true)
        {
            await WaitUntilRunningAsync(cancellationToken);
            ApprovalDecision decision;
            lock (gate) decision = (state.Actions ?? []).Single(action => action.Id == id).Approval;
            if (decision == ApprovalDecision.Denied) throw new ToolApprovalDeniedException();
            if (decision != ApprovalDecision.Pending) return;
            await Task.Delay(50, cancellationToken);
        }
    }

    private Reply ChangeLifecycle(Guid id, string command, FixtureRun? run)
    {
        if (run == null || run.Steps == 20) return new("No active run.", run);
        if (command == "/cancel") return new($"Confirm cancellation with /cancel {run.Id:D}", run);
        if (state.FinalIntegration != null) return new("Final integration publication is already in progress.", run);

        RunLifecycle next;
        if (command.StartsWith("/cancel ", StringComparison.Ordinal))
        {
            if (!Guid.TryParse(command[8..], out var target) || target != run.Id)
                return new("The cancellation target does not match the active run.", run);
            next = RunLifecycle.Cancelled;
        }
        else
        {
            next = command == "/pause" ? RunLifecycle.Paused : RunLifecycle.Running;
        }

        run = Append(run with { Lifecycle = next, Steps = next == RunLifecycle.Cancelled ? 20 : run.Steps },
            "Lifecycle", next.ToString());
        var reply = new Reply(next.ToString(), run);
        Save(state with { Run = run, Receipts = new(state.Receipts) { [id] = reply } });
        return reply;
    }

    public CancellationTokenSource? StartProjectExecution(Guid runId, CancellationToken serverToken)
    {
        lock (gate)
        {
            if (state.Run is not { Steps: < 20 } run || run.Id != runId ||
                (!run.ProjectCsv && run.TextEdit == null && !run.ProjectPlanning))
                return null;
            if (activeProjectCancellation != null) throw new InvalidOperationException("A project run is already executing.");
            activeProjectCancellation = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
            return activeProjectCancellation;
        }
    }

    public Task NotifyProjectCancellation(Guid runId)
    {
        lock (gate)
        {
            return state.Run is { Lifecycle: RunLifecycle.Cancelled } run && run.Id == runId &&
                activeProjectCancellation != null ? activeProjectCancellation.CancelAsync() : Task.CompletedTask;
        }
    }

    public void FinishProjectExecution(CancellationTokenSource execution)
    {
        lock (gate)
        {
            if (ReferenceEquals(activeProjectCancellation, execution)) activeProjectCancellation = null;
        }
    }

    public async Task WaitUntilRunningAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var lifecycle = Snapshot()?.Lifecycle;
            if (lifecycle == RunLifecycle.Cancelled) throw new RunCancelledException();
            if (lifecycle != RunLifecycle.Paused) return;
            await Task.Delay(50, cancellationToken);
        }
    }

    private Reply RecordDirection(Guid id, FixtureRun? run, string target, string text)
    {
        if (run is null || run.Steps == 20) return new("No active run.", run);
        run = Append(run, "Direction recorded", text, target, id);
        var reply = new Reply($"Direction recorded for {target}.", run);
        Save(state with { Run = run, Receipts = new(state.Receipts) { [id] = reply } });
        workQueue?.NotifyChanged();
        return reply;
    }

    /// <summary>Records anchored plan comments — one anchor or a comma-separated recipient list — and delivers
    /// each to its anchor task once as a durable direction event; the stored receipt replays after restart.</summary>
    private Reply CommentAction(Guid id, string text, FixtureRun? run)
    {
        var parts = text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && parts[1] == "resolve")
            return ResolveComment(id, run, parts.Length > 2 ? parts[2] : "");
        var anchors = parts.Length >= 2
            ? parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToArray()
            : [];
        if (parts.Length < 3 || anchors.Length == 0 || anchors.Any(anchor => !IsBindingTarget(anchor)))
            return new("Use /comment <task:id|role>[,task:<id>] <direction>, /comments, or /comment resolve <comment-id> <evidence>.", run);
        if (run is null || run.Steps == 20) return new("No active run.", run);
        var recorded = new List<PlanComment>();
        var delivered = run;
        foreach (var anchor in anchors)
        {
            var comment = new PlanComment(Guid.NewGuid(), run.Id, state.PlanRevision, anchor, parts[2]);
            delivered = Append(delivered, "Comment delivered",
                $"comment {comment.Id:D} {comment.Anchor}@{comment.PlanRevision}: {comment.Direction}",
                comment.Anchor, messageId: id);
            recorded.Add(comment with { DeliveredEvent = delivered.Events.Length });
        }
        var reply = anchors.Length == 1
            ? new Reply(
                $"Comment {recorded[0].Id:D} recorded for {anchors[0]} at plan revision {state.PlanRevision} and delivered as event {recorded[0].DeliveredEvent}.",
                delivered, Comments: [.. (state.Comments ?? []), .. recorded])
            : new Reply(
                $"Comments recorded for {string.Join(", ", anchors)} at plan revision {state.PlanRevision} and delivered to each anchor once.",
                delivered, Comments: [.. (state.Comments ?? []), .. recorded]);
        Save(state with
        {
            Run = delivered,
            Comments = [.. (state.Comments ?? []), .. recorded],
            Receipts = new(state.Receipts) { [id] = reply }
        });
        workQueue?.NotifyChanged();
        return reply;
    }

    private Reply ResolveComment(Guid id, FixtureRun? run, string payload)
    {
        if (run is null || run.Steps == 20) return new("No active run.", run);
        var arguments = payload.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (arguments.Length < 2 || !Guid.TryParse(arguments[0], out var commentId))
            return new("Use /comment resolve <comment-id> <evidence>.", run);
        var comments = (state.Comments ?? []).ToArray();
        var index = Array.FindIndex(comments, item => item.Id == commentId && item.RunId == run.Id);
        if (index < 0) return new("No matching comment for the selected run.", run);
        if (comments[index].ResolutionEvidence != null)
            return new("The comment is already resolved.", run);
        comments[index] = comments[index] with { ResolutionEvidence = arguments[1] };
        run = Append(run, "Comment resolved", $"comment {commentId:D} resolved with {arguments[1]}",
            comments[index].Anchor, messageId: id);
        var reply = new Reply($"Comment {commentId:D} resolved with evidence {arguments[1]}.", run);
        Save(state with { Run = run, Comments = comments, Receipts = new(state.Receipts) { [id] = reply } });
        return reply;
    }

    private Reply InspectComments(FixtureRun? run)
    {
        var comments = (state.Comments ?? []).Where(item => item.RunId == run?.Id).ToArray();
        if (comments.Length == 0) return new(run == null ? "No active run." : "No comments recorded.", run);
        var walkthrough = string.Join(Environment.NewLine, comments.Select(item =>
            $"{item.Id:D} {item.Anchor}@{item.PlanRevision} · {item.Direction}" +
            (item.DeliveredEvent is { } number ? $" · delivered event {number}" : " · not delivered") +
            (RemovedAnchor(item) is { } removed ? $" · anchor removed at revision {removed}; resolve or re-anchor" : "") +
            (item.ResolutionEvidence == null ? " · unresolved" : $" · resolved with {item.ResolutionEvidence}")));
        var unresolved = comments.Count(item => item.ResolutionEvidence == null);
        return new($"{walkthrough}{Environment.NewLine}{unresolved} unresolved of {comments.Length}.", run, Comments: comments);
    }

    /// <summary>Returns the plan revision that removed a comment's task anchor, or null while the anchor
    /// is still planned: an ambiguous or removed anchor stays visible for resolution instead of relinking.</summary>
    private int? RemovedAnchor(PlanComment item)
    {
        if (state.Plan == null || !item.Anchor.StartsWith("task:", StringComparison.Ordinal)) return null;
        return state.Plan.Any(task => $"task:{task.Id}" == item.Anchor) ? null : state.PlanRevision;
    }

    private Reply InspectArtifacts(FixtureRun? run)
    {
        var artifacts = (state.Artifacts ?? []).Where(item => item.RunId == run?.Id).ToArray();
        if (artifacts.Length == 0) return new(run == null ? "No active run." : "No artifacts recorded.", run);
        var walkthrough = string.Join(Environment.NewLine, artifacts.Select(item =>
            $"{item.Id:D} {item.Name} · {item.Bytes} bytes · SHA-256 {item.Sha256}" +
            (item.Note == null ? "" : $" · {item.Note}")));
        return new(walkthrough, run, Artifacts: artifacts);
    }

    public TaskPublication[] TaskPublications()
    {
        lock (gate) return (state.TaskPublications ?? []).ToArray();
    }

    public void RecordTaskPublication(string task, VerifiedIntegration intent)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (run.Lifecycle == RunLifecycle.Cancelled) throw new RunCancelledException();
            var publications = state.TaskPublications ?? [];
            if (publications.Any(entry => entry.Task == task || !entry.Published))
                throw new InvalidOperationException("An intermediate publication is already recorded.");
            Save(state with
            {
                TaskPublications = [.. publications, new(task, intent)],
                Run = Append(run, "Task integration intent", intent.Candidate, task)
            });
        }
    }

    public void MarkTaskPublished(string task, string revision)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var publications = (state.TaskPublications ?? []).ToArray();
            var index = Array.FindIndex(publications, entry => entry.Task == task && entry.Intent.Candidate == revision);
            if (index < 0) throw new InvalidOperationException("Publication does not match task intent.");
            if (publications[index].Published) return;
            publications[index] = publications[index] with { Published = true };
            SaveWithStaffing(state with
            {
                TaskPublications = publications,
                Run = Append(run, "Task integration published", revision, task)
            });
        }
    }

    public (VerifiedIntegration? Intent, bool Published) FormatCheckpoint()
    {
        lock (gate) return (state.FormatIntegration, state.FormatPublished);
    }

    public void RecordFormatIntent(VerifiedIntegration intent)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (run.Lifecycle == RunLifecycle.Cancelled) throw new RunCancelledException();
            if (state.FormatIntegration != null) throw new InvalidOperationException("Format integration already prepared.");
            Save(state with
            {
                FormatIntegration = intent,
                Run = Append(run, "Format integration intent", intent.Candidate)
            });
        }
    }

    public void MarkFormatPublished(string revision)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (state.FormatIntegration?.Candidate != revision)
                throw new InvalidOperationException("Publication does not match format intent.");
            if (state.FormatPublished) return;
            SaveWithStaffing(state with { FormatPublished = true, Run = Append(run, "Format integration published", revision) });
        }
    }

    public (VerifiedIntegration? Intent, bool Published) IntegrationCheckpoint()
    {
        lock (gate) return (state.FinalIntegration, state.FinalPublished);
    }

    public void RecordIntegrationIntent(VerifiedIntegration intent)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (run.Lifecycle == RunLifecycle.Cancelled) throw new RunCancelledException();
            if (state.FinalIntegration != null) throw new InvalidOperationException("Final integration already prepared.");
            Save(state with
            {
                FinalIntegration = intent,
                Run = Append(run, "Integration intent", intent.Candidate)
            });
        }
    }

    /// <summary>Arms the goal-review requirement: final publication then needs an accepted judge verdict.</summary>
    public void ArmGoalReview()
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (state.GoalReviewRequired) return;
            Save(state with { GoalReviewRequired = true, Run = Append(run, "Goal review armed", "final publication needs an accepted verdict") });
        }
    }

    public void MarkIntegrationPublished(string revision)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (state.FinalIntegration?.Candidate != revision)
                throw new InvalidOperationException("Publication does not match integration intent.");
            if (state.FinalPublished) return;
            if (state.GoalReviewRequired && !(state.Verdicts ?? []).Any(item =>
                item.RunId == run.Id && item.Accepted && item.ReviewedCommit == revision))
                throw new InvalidOperationException(
                    "Publication requires an accepted goal review citing every acceptance criterion on " +
                    revision + "; run the judge until it accepts.");
            SaveWithStaffing(state with { FinalPublished = true, Run = Append(run, "Integration published", revision) });
        }
    }

    public FixtureRun? Snapshot()
    {
        lock (gate) return state.Run;
    }

    public PlannedTask[]? SavedPlan()
    {
        lock (gate) return state.Plan;
    }

    public int CurrentPlanRevision()
    {
        lock (gate) return AcceptedPlanRevision(state);
    }

    public long CurrentPlanPolicyRevision()
    {
        lock (gate) return AcceptedPolicyRevision(state);
    }

    public PlanRevisionSnapshot[] PlanHistory()
    {
        lock (gate) return (state.PlanHistory ?? []).ToArray();
    }

    public bool PlanRevisionNeeded()
    {
        lock (gate) return PlanRevisionNeeded(state);
    }

    public bool PlanRevisionRequestedAtBoundary()
    {
        lock (gate) return PlanRevisionNeeded(state);
    }

    public bool CanAcceptPlanRevisionAtBoundary()
    {
        lock (gate)
        {
            if (!PlanRevisionNeeded(state) || state.Plan == null) return false;
            var completed = CompletedPlanTasks(state);
            var unfinished = state.Plan.Where(task => !completed.Contains(task.Id)).Select(task => task.Id).ToHashSet(StringComparer.Ordinal);
            return !(state.TaskPublications ?? []).Any(entry => !entry.Published) &&
                !(state.WorkerCandidates ?? []).Any(candidate => unfinished.Contains(candidate.Task)) &&
                !(state.Actions ?? []).Any(action => action.RunId == state.Run?.Id &&
                    (action.BindingTarget ?? action.Target).StartsWith("task:", StringComparison.Ordinal) &&
                    unfinished.Contains((action.BindingTarget ?? action.Target)[5..]) &&
                    (UnresolvedToolAction(action)));
        }
    }

    public string[] TasksToResumeBeforePlanRevision()
    {
        lock (gate)
        {
            if (!PlanRevisionNeeded(state) || state.Plan == null) return [];
            var completed = CompletedPlanTasks(state);
            var recoverable = (state.WorkerCandidates ?? []).Where(candidate => !completed.Contains(candidate.Task))
                .Select(candidate => candidate.Task)
                .Concat((state.Actions ?? []).Where(action => action.RunId == state.Run?.Id &&
                        (action.BindingTarget ?? action.Target).StartsWith("task:", StringComparison.Ordinal) &&
                        (UnresolvedToolAction(action)))
                    .Select(action => (action.BindingTarget ?? action.Target)[5..]));
            return recoverable.Distinct(StringComparer.Ordinal).ToArray();
        }
    }

    private static bool PlanRevisionNeeded(State snapshot)
    {
        if (snapshot.Plan is not { Length: > 0 } || snapshot.Run is not { Steps: < 20 } run) return false;
        var completed = CompletedPlanTasks(snapshot);
        if (snapshot.Plan.All(task => completed.Contains(task.Id))) return false;
        return AcceptedPolicyRevision(snapshot) != (run.Policy?.Revision ?? 0) ||
            PendingFor(run.Events, "planner").Length > 0;
    }

    private static int AcceptedPlanRevision(State snapshot) => snapshot.Plan == null ? 0 :
        snapshot.PlanRevision > 0 ? snapshot.PlanRevision : Math.Max(1, snapshot.PlanHistory?.Length ?? 0);

    private static long AcceptedPolicyRevision(State snapshot)
    {
        if (snapshot.PlanPolicyRevision is { } revision) return revision;
        var accepted = snapshot.Run?.Events.LastOrDefault(item => item.Kind == "Plan accepted");
        const string marker = "policy revision ";
        if (accepted != null)
        {
            var index = accepted.Text.LastIndexOf(marker, StringComparison.Ordinal);
            if (index >= 0 && long.TryParse(accepted.Text[(index + marker.Length)..], out revision)) return revision;
        }
        return 0;
    }

    public void SavePlan(PlannedTask[] plan)
    {
        lock (gate)
        {
            if (state.Run == null) throw new InvalidOperationException("No active run.");
            SaveWithStaffing(state with { Plan = plan });
        }
    }

    public bool TryAcceptPlan(FixtureRun basis, PlannedTask[] plan, RunEvent[] messages, string requestId)
    {
        lock (gate)
        {
            var run = state.Run;
            if (run == null || run.Id != basis.Id || run.Steps == 20 || state.Plan != null ||
                run.Goal != basis.Goal || run.Policy?.Revision != basis.Policy?.Revision ||
                run.Staffing?.Version != basis.Staffing?.Version ||
                !PendingFor(run.Events, "planner").SequenceEqual(messages))
                return false;
            run = AppendDeliveries(run, messages, requestId);
            var planDecision = NewDecision(state, run.Id, "skill-plan",
                $"Accepted plan r1 ({plan.Length} tasks)",
                $"plan r1 accepted with {plan.Length} tasks under policy r{run.Policy?.Revision ?? 0}",
                "user instructions > planning skill > built-in decomposition",
                recordedDeadline: run.Staffing?.Deadline,
                policyRevision: run.Policy?.Revision ?? 0,
                skillName: run.Policy?.Skill?.Name,
                skillSha256: run.Policy?.Skill?.Sha256,
                planRevision: 1,
                policyInstructions: run.Policy?.Instructions);
            SaveWithStaffing(state with
            {
                Plan = plan,
                PlanRevision = 1,
                PlanPolicyRevision = run.Policy?.Revision ?? 0,
                PlanHistory = [new(1, run.Policy?.Revision ?? 0, requestId, plan, [], [], DateTimeOffset.UtcNow)],
                Decisions = [.. state.Decisions ?? [], planDecision],
                Run = Append(run, "Plan accepted", $"{plan.Length} tasks · policy revision {run.Policy?.Revision ?? 0}",
                    requestId: requestId)
            });
            return true;
        }
    }

    public bool TryAcceptPlanRevision(FixtureRun basis, PlannedTask[] previousPlan, int previousRevision,
        PlannedTask[] revisedTasks, RunEvent[] messages, string requestId)
    {
        lock (gate)
        {
            var run = state.Run;
            if (run == null || run.Id != basis.Id || run.Steps == 20 || state.Plan == null ||
                AcceptedPlanRevision(state) != previousRevision ||
                !JsonSerializer.Serialize(state.Plan).Equals(JsonSerializer.Serialize(previousPlan), StringComparison.Ordinal) ||
                run.Goal != basis.Goal || run.Policy?.Revision != basis.Policy?.Revision ||
                run.Staffing?.Version != basis.Staffing?.Version || !PlanRevisionNeeded(state) ||
                !CanAcceptPlanRevisionAtBoundary() || !PendingFor(run.Events, "planner").SequenceEqual(messages))
                return false;

            var completed = CompletedPlanTasks(state);
            if (completed.Any(id => !previousPlan.Any(task => task.Id == id)) || revisedTasks.Length == 0 ||
                revisedTasks.Any(task => previousPlan.Any(old => old.Id == task.Id) ||
                    task.Prerequisites.Any(id => previousPlan.Any(old => old.Id == id) && !completed.Contains(id))))
                return false;

            var merged = previousPlan.Where(task => completed.Contains(task.Id)).Concat(revisedTasks).ToArray();
            try { _ = new WorkQueue(merged); }
            catch (ArgumentException) { return false; }

            var revision = checked(previousRevision + 1);
            var policyRevision = run.Policy?.Revision ?? 0;
            var history = (state.PlanHistory ?? []).ToList();
            if (history.Count == 0)
                history.Add(new(previousRevision, AcceptedPolicyRevision(state), "legacy", previousPlan,
                    completed.Where(id => previousPlan.Any(task => task.Id == id)).ToArray(), [], DateTimeOffset.UtcNow));
            var preservedActions = (state.Actions ?? []).Where(action => action.RunId == run.Id &&
                    action.Target.StartsWith("task:", StringComparison.Ordinal))
                .Select(action => action.Id.ToString("D")).Distinct(StringComparer.Ordinal).ToArray();
            var snapshot = new PlanRevisionSnapshot(revision, policyRevision, requestId, merged,
                completed.Where(id => previousPlan.Any(task => task.Id == id)).Order(StringComparer.Ordinal).ToArray(),
                preservedActions, DateTimeOffset.UtcNow);
            history.Add(snapshot);

            var oldRemaining = previousPlan.Where(task => !completed.Contains(task.Id)).Select(task => task.Id).ToHashSet(StringComparer.Ordinal);
            var newIds = revisedTasks.Select(task => task.Id).ToHashSet(StringComparer.Ordinal);
            var added = newIds.Except(oldRemaining, StringComparer.Ordinal).Order(StringComparer.Ordinal);
            var removed = oldRemaining.Except(newIds, StringComparer.Ordinal).Order(StringComparer.Ordinal);
            var detail = $"revision {revision} · policy revision {policyRevision} · kept {snapshot.CompletedTasks.Length} completed · " +
                $"added [{string.Join(",", added)}] · replaced [{string.Join(",", removed)}]";
            run = AppendDeliveries(run, messages, requestId);
            SaveWithStaffing(state with
            {
                Plan = merged,
                PlanRevision = revision,
                PlanPolicyRevision = policyRevision,
                PlanHistory = history.ToArray(),
                Run = Append(run, "Plan revised", detail, requestId: requestId)
            });
            return true;
        }
    }

    public void StartCoding()
    {
        lock (gate)
        {
            if (state.Run != null) throw new InvalidOperationException("CSV fixture requires a new journal.");
            var run = new FixtureRun(Guid.NewGuid(), "Verify a CSV round trip", 0, [], Staffing: NewRunStaffing());
            Save(state with { Run = Append(run, "Goal", run.Goal) });
        }
    }

    public void RecordCodingEvent(string text, bool terminal = false, string? target = null,
        DateTimeOffset? recordedAt = null)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (terminal && run.Lifecycle == RunLifecycle.Cancelled) return;
            if (terminal) run = run with { Steps = 20, Lifecycle = text == "completed" ? RunLifecycle.Completed : RunLifecycle.Rejected };
            var next = state with { Run = Append(run, "Coding", text, target, recordedAt: recordedAt) };
            if (terminal || state.Plan == null) Save(next);
            else SaveWithStaffing(next);
        }
    }

    public RunEvent[] Pending(string target)
    {
        lock (gate) return PendingFor(state.Run?.Events ?? [], target);
    }

    private static RunEvent[] PendingFor(RunEvent[] events, string target)
    {
        var delivered = events.Where(e => e.Kind == "Direction delivered").Select(e => e.MessageId).ToHashSet();
        return events.Where(e => e.Kind == "Direction recorded" && e.Target == target &&
            !delivered.Contains(e.MessageId)).ToArray();
    }

    private static FixtureRun AppendDeliveries(FixtureRun run, RunEvent[] messages, string requestId)
    {
        foreach (var message in messages)
            run = Append(run, "Direction delivered", message.Text, message.Target, message.MessageId, requestId);
        return run;
    }

    public void MarkDelivered(RunEvent[] messages, string requestId)
    {
        if (messages.Length == 0) return;
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            Save(state with { Run = AppendDeliveries(run, messages, requestId) });
        }
    }

    private readonly List<(string Name, string Description)> announcedCommands = [];

    private string Announced() => announcedCommands.Count == 0 ? "" : " Extension commands: " +
        string.Join(", ", announcedCommands.Select(item => $"/{item.Name} ({item.Description})")) + ".";

    public void SetExtensionCommands(IEnumerable<ExtensionContribution> commands)
    {
        static string Clean(string value) => string.Concat(value.Where(character => !char.IsControl(character)).Take(256)).Trim();
        lock (gate)
        {
            announcedCommands.Clear();
            announcedCommands.AddRange(commands.Select(command =>
                (Clean(command.Name), Clean(command.Description ?? $"extension command {command.Name}"))));
        }
    }

    public ExtensionRecord[] Extensions()
    {
        lock (gate) return state.Extensions ?? [];
    }

    public IReadOnlyDictionary<string, Version> PinnedExtensions(Guid runId)
    {
        lock (gate)
        {
            if (!(state.ExtensionPins ?? []).TryGetValue(runId.ToString("N"), out var saved))
                return new Dictionary<string, Version>(StringComparer.Ordinal);
            return saved.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Select(item => item.Split('=', 2))
                .Where(item => item.Length == 2)
                .ToDictionary(item => item[0], item => Version.Parse(item[1]), StringComparer.Ordinal);
        }
    }

    public ModelAttempt? FindAttempt(Guid id)
    {
        lock (gate) return (state.Attempts ?? []).SingleOrDefault(attempt => attempt.Id == id);
    }

    public void SaveExtensions(IReadOnlyList<ExtensionRecord> records)
    {
        lock (gate) Save(state with { Extensions = records.ToArray() });
    }

    public void NoteExtension(string note)
    {
        lock (gate)
        {
            var run = state.Run;
            Save(run == null ? state : state with { Run = Append(run, "Extensions changed", note) });
        }
    }

    /// <summary>Stores an extension command's reply as a durable receipt, so a replayed command ID returns the same reply.</summary>
    public Reply SaveExtensionReceipt(Guid commandId, Reply reply, string? note)
    {
        lock (gate)
        {
            var run = state.Run;
            if (run != null && note != null) run = Append(run, "Extension command", note);
            reply = reply with { Run = run };
            Save(state with { Run = run, Receipts = new(state.Receipts) { [commandId] = reply } });
            return reply;
        }
    }

    /// <summary>Records which enabled extension versions a run started with. An existing record is returned unchanged.</summary>
    public IReadOnlyDictionary<string, Version> PinExtensions(Guid runId)
    {
        lock (gate)
        {
            var pins = new Dictionary<string, string>(state.ExtensionPins ?? [], StringComparer.Ordinal);
            static IReadOnlyDictionary<string, Version> Parse(string saved) => saved.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Select(item => item.Split('=')).ToDictionary(item => item[0], item => Version.Parse(item[1]), StringComparer.Ordinal);
            if (pins.TryGetValue(runId.ToString("N"), out var existing)) return Parse(existing);
            var enabled = Parse(string.Join(';', (state.Extensions ?? []).Where(record => record.Enabled)
                .Select(record => $"{record.Manifest.Id}={record.Manifest.Version}")));
            pins[runId.ToString("N")] = string.Join(';', enabled.Select(item => $"{item.Key}={item.Value}"));
            Save(state with { ExtensionPins = pins });
            return enabled;
        }
    }

    /// <summary>Claims one trusted hook delivery before dispatch, preventing a restart from replaying its side effect.</summary>
    public bool TryClaimExtensionHook(Guid runId, string extensionId, string contributionId, string eventName)
    {
        lock (gate)
        {
            var key = $"{runId:N}:{extensionId}:{contributionId}:{eventName}";
            var receipts = new HashSet<string>(state.ExtensionHookReceipts ?? [], StringComparer.Ordinal);
            if (!receipts.Add(key)) return false;
            Save(state with { ExtensionHookReceipts = [.. receipts.Order(StringComparer.Ordinal)] });
            return true;
        }
    }

    public ProviderConnection? Provider(string id)
    {
        lock (gate) return (state.Providers ?? []).FirstOrDefault(provider => provider.Id == id);
    }

    public ProviderConnection[] DiscoveryConnections()
    {
        lock (gate) return (state.Providers ?? []).Where(provider => provider.ManualModelIds == null).ToArray();
    }

    public Reply SaveProvider(Guid commandId, ProviderConnection connection)
    {
        lock (gate)
        {
            if (state.Receipts.TryGetValue(commandId, out var saved)) return saved;
            var run = state.Run;
            if (fixtureRoutes.Any(route => route.ConnectionId == connection.Id))
                return new("Choose a connection ID distinct from fixture connections.", run);
            var previous = (state.Providers ?? []).FirstOrDefault(provider => provider.Id == connection.Id);
            var catalog = state.ProviderCatalogs ?? [];
            if (previous != null && (previous.CredentialTarget != connection.CredentialTarget || previous.Kind != connection.Kind || previous.Factory != connection.Factory ||
                (previous.ManualModelIds == null) != (connection.ManualModelIds == null)))
                catalog = catalog.Where(item => item.Id != connection.Id).ToArray();
            if (previous != null && connection.MaxConcurrentTurns == null)
                connection = connection with { MaxConcurrentTurns = previous.MaxConcurrentTurns };
            if (previous?.Kind == connection.Kind && previous.ManualModelIds != null && connection.ManualModelIds != null)
                connection = connection with { ManualModelIds = previous.ManualModelIds };
            var nextCommand = connection.ManualModelIds == null ? "refresh" : "set-models";
            var reply = new Reply($"Provider connection saved. Use /provider {nextCommand} {connection.Id}.", run);
            Save(state with
            {
                Providers = [.. (state.Providers ?? []).Where(provider => provider.Id != connection.Id), connection],
                ProviderCatalogs = catalog,
                Receipts = new(state.Receipts) { [commandId] = reply }
            });
            return reply;
        }
    }

    public Reply SaveManualModels(Guid commandId, string id, string[] models)
    {
        lock (gate)
        {
            if (state.Receipts.TryGetValue(commandId, out var saved)) return saved;
            var providers = state.Providers ?? [];
            if (providers.FirstOrDefault(provider => provider.Id == id)?.ManualModelIds == null)
                return new("Configure a manual provider connection first.", state.Run);
            var reply = new Reply($"Saved {models.Length} manual models for {id}.", state.Run);
            Save(state with
            {
                Providers = providers.Select(provider => provider.Id == id ? provider with { ManualModelIds = models } : provider).ToArray(),
                Receipts = new(state.Receipts) { [commandId] = reply }
            });
            return reply;
        }
    }

    public Reply SaveProviderCapacity(Guid commandId, string id, int? maximumConcurrentTurns)
    {
        lock (gate)
        {
            if (state.Receipts.TryGetValue(commandId, out var saved)) return saved;
            if (maximumConcurrentTurns is < 1 or > 20)
                return new("Provider concurrency must be an integer from 1 through 20, or none.", state.Run);
            var providers = state.Providers ?? [];
            var existing = providers.FirstOrDefault(provider => provider.Id == id);
            if (existing == null) return new("Provider connection not configured.", state.Run);
            var updated = existing with { MaxConcurrentTurns = maximumConcurrentTurns };
            var reply = new Reply(maximumConcurrentTurns is { } limit
                ? $"Provider {id} capacity saved at {limit} concurrent turn{(limit == 1 ? "" : "s")}. New runs will use this capacity."
                : $"Provider {id} capacity cleared. New runs will treat its capacity as unspecified.", state.Run);
            Save(state with
            {
                Providers = providers.Select(provider => provider.Id == id ? updated : provider).ToArray(),
                Receipts = new(state.Receipts) { [commandId] = reply }
            });
            return reply;
        }
    }

    public Reply SaveProviderRefresh(Guid? commandId, ProviderConnection connection, CatalogSnapshot? snapshot, string? failure)
    {
        lock (gate)
        {
            if (commandId is { } id && state.Receipts.TryGetValue(id, out var saved)) return saved;
            if (!(state.Providers ?? []).Contains(connection)) return new("Provider configuration changed during refresh.", state.Run);
            var catalogs = state.ProviderCatalogs ?? [];
            var previous = catalogs.FirstOrDefault(item => item.Id == connection.Id);
            var status = new ProviderCatalogStatus(connection.Id, snapshot ?? previous?.Snapshot, failure);
            var reply = new Reply(failure == null ? $"Discovered {snapshot!.Models.Count} models for {connection.Id}." :
                $"Refresh failed for {connection.Id} ({failure}). Cached catalog retained if available.", state.Run);
            Save(state with
            {
                ProviderCatalogs = [.. catalogs.Where(item => item.Id != connection.Id), status],
                Receipts = commandId is { } receiptId ? new(state.Receipts) { [receiptId] = reply } : state.Receipts
            });
            return reply;
        }
    }

    public void SetRunProviderRoutes(IEnumerable<ModelRoute> routes)
    {
        lock (gate) runProviderRoutes = routes.Distinct().ToArray();
    }

    private ModelRoute[] RunRoutes() => state.Run?.RunProviders == null ? fixtureRoutes :
        runProviderRoutes.Length == 0 ? Routes() : runProviderRoutes;

    public void SetCatalog(IEnumerable<ModelRoute> entries)
    {
        lock (gate) fixtureRoutes = entries.Distinct().ToArray();
    }

    public async Task WaitForModelBindingChangeAsync(string target, ModelRoute rejectedRoute, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task wait;
            lock (gate)
            {
                if (state.Bindings?.GetValueOrDefault(target)?.Pending is { } pending && pending != rejectedRoute)
                    return;
                wait = bindingChanged.Task;
            }
            await wait.WaitAsync(cancellationToken);
        }
    }

    internal bool IsBindingTarget(string target) => target is "planner" or "reviewer" or "task:format" or "task:export" or "task:import" ||
        target.StartsWith("task:", StringComparison.Ordinal) &&
        ((state.Plan ?? []).Any(task => task.Id == target[5..]) ||
            target == "task:edit" && state.Run?.TextEdit != null);

    private Reply SwitchModel(Guid id, string text, FixtureRun? run)
    {
        if (run is null || (!coding && !run.ProjectCsv && !run.ProjectPlanning) || run.Steps == 20) return new("No active coding run.", run);
        var parts = text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !IsBindingTarget(parts[1]))
            return new("Use /model planner|reviewer|task:<id> <connection>/<model>.", run);
        var route = Routes().FirstOrDefault(route => $"{route.ConnectionId}/{route.ModelId}" == parts[2]);
        if (route == null || !RunRoutes().Contains(route))
            return new("Model route is unavailable for this run. Use /models.", run);

        var bindings = new Dictionary<string, ModelBinding>(state.Bindings ?? [], StringComparer.Ordinal);
        var binding = bindings.GetValueOrDefault(parts[1]) ?? new(null, null, 0);
        bindings[parts[1]] = binding with { Pending = route };
        run = Append(run, "Model switch queued", parts[2], parts[1]);
        var reply = new Reply("Model switch queued for the next turn.", run, Bindings: CopyBindings(bindings));
        Save(state with { Run = run, Bindings = bindings, Receipts = new(state.Receipts) { [id] = reply } });
        var previous = bindingChanged;
        bindingChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.TrySetResult();
        return reply;
    }

    public void ConfigureBudget(TokenBudget budget)
    {
        if (budget.Limit <= 0 || budget.ReservePerAttempt <= 0 || budget.ReservePerAttempt > budget.Limit)
            throw new ArgumentOutOfRangeException(nameof(budget));
        lock (gate)
        {
            if (state.Run is not { Steps: < 20, Lifecycle: RunLifecycle.Running } ||
                state.TokenBudget != null || (state.Attempts ?? []).Length > 0)
                throw new InvalidOperationException("Set the token budget before the first attempt.");
            Save(state with { TokenBudget = budget });
        }
    }

    private BudgetSummary? SummarizeBudget()
    {
        if (state.TokenBudget is not { } budget) return null;
        long settled = 0;
        long reserved = 0;
        foreach (var attempt in state.Attempts ?? [])
        {
            if (attempt.RunId != state.Run?.Id || attempt.ReservedTokens == 0 || attempt.Outcome == AttemptOutcome.NotSent) continue;
            var used = attempt.Tokens?.ProviderTotal ??
                (attempt.Tokens is { Input: { } input, Output: { } output } ? checked(input + output) : (long?)null);
            if (used == null) reserved = checked(reserved + attempt.ReservedTokens);
            else settled = checked(settled + used.Value);
        }
        return new(budget.Limit, settled, reserved, Math.Max(0, budget.Limit - settled - reserved));
    }

    private long ReserveTokens(long? required = null)
    {
        if (state.TokenBudget is not { } budget) return 0;
        var reserve = required ?? budget.ReservePerAttempt;
        if (reserve <= 0) throw new InvalidOperationException("A bounded request needs a positive reservation.");
        if (SummarizeBudget()!.Remaining < reserve)
            throw new TokenBudgetExceededException();
        return reserve;
    }

    public ModelAttempt BeginBoundAttempt(ModelRoute defaultRoute, string role, string? taskId, long? required = null,
        Func<ModelRoute, long?>? prepare = null, ModelRoute? fallbackRoute = null, string? purpose = null,
        IReadOnlyList<ModelToolDefinition>? tools = null)
    {
        if (tools is { Count: > 0 }) _ = ModelToolProtocol.DefinitionBytes(tools);
        lock (gate)
        {
            var target = taskId == null ? role : $"task:{taskId}";
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if ((state.ProviderHolds ?? []).TryGetValue(target, out var heldConnection))
                throw new InvalidOperationException(
                    $"Provider disconnected for {target}: reconnect with /provider refresh {heldConnection} before another turn.");
            if (IsolationHoldReason(target) is { } hold)
            {
                run = Append(run, "Task held", hold, target);
                Save(state with { Run = run });
                throw new InvalidOperationException("Task held: " + hold + ".");
            }
            var bindings = new Dictionary<string, ModelBinding>(state.Bindings ?? [], StringComparer.Ordinal);
            var binding = bindings.GetValueOrDefault(target) ?? new(null, null, 0);
            if ((state.Attempts ?? []).Any(attempt => attempt.RunId == run.Id && attempt.BindingTarget == target &&
                attempt.Outcome is AttemptOutcome.Pending or AttemptOutcome.Invoked or AttemptOutcome.Unknown))
                throw new InvalidOperationException("The previous model turn is unresolved.");

            if ((state.Actions ?? []).Any(action => action.RunId == run.Id &&
                (action.BindingTarget ?? action.Target) == target && UnresolvedToolAction(action)))
                throw new InvalidOperationException("The previous tool action is unresolved.");

            var requested = binding.Pending ?? binding.Effective ?? defaultRoute;
            var selected = requested;
            var fallbackApplied = false;
            string? fallbackReason = null;
            long reservation;
            try
            {
                reservation = ReserveFor(selected);
            }
            catch (ModelCapabilityException error) when (fallbackRoute is { } configured && configured != requested)
            {
                if (!RunRoutes().Contains(configured))
                    throw new ModelCapabilityException(
                        $"Model {requested.ConnectionId}/{requested.ModelId} cannot perform the requested operation, and its configured fallback " +
                        $"{configured.ConnectionId}/{configured.ModelId} is unavailable. Choose another route with a /model command.",
                        requested, "fallback_unavailable");
                selected = configured;
                try { reservation = ReserveFor(selected); }
                catch (ModelCapabilityException fallbackError)
                {
                    throw new ModelCapabilityException(
                        $"The configured fallback {selected.ConnectionId}/{selected.ModelId} for {requested.ConnectionId}/{requested.ModelId} " +
                        $"cannot perform the requested operation: {fallbackError.Message}", selected, fallbackError.Capability);
                }
                fallbackApplied = true;
                fallbackReason = error.Capability;
            }
            var generation = checked(binding.Generation + 1);
            bindings[target] = new(selected, null, generation);
            var decisions = state.Decisions;
            if (fallbackApplied)
            {
                run = Append(run, "Model fallback applied",
                    $"{requested.ConnectionId}/{requested.ModelId} -> {selected.ConnectionId}/{selected.ModelId} ({fallbackReason})", target);
                var fallbackDecision = NewDecision(state, run.Id, "model-fallback",
                    $"Model fallback for {target}: {requested.ConnectionId}/{requested.ModelId} -> {selected.ConnectionId}/{selected.ModelId}",
                    $"routed {target} to {selected.ConnectionId}/{selected.ModelId} ({fallbackReason})",
                    "configured fallback after capability or availability refusal",
                    target: target,
                    recordedDeadline: run.Staffing?.Deadline,
                    requestedRoute: requested,
                    selectedRoute: selected,
                    fallbackReason: fallbackReason,
                    policyRevision: run.Policy?.Revision,
                    skillName: run.Policy?.Skill?.Name,
                    skillSha256: run.Policy?.Skill?.Sha256);
                decisions = [.. decisions ?? [], fallbackDecision];
            }
            else if (binding.Pending != null)
                run = Append(run, "Model switch applied", $"{selected.ConnectionId}/{selected.ModelId}", target);
            var attempt = new ModelAttempt(Guid.NewGuid(), Guid.NewGuid(), run.Id, role, taskId, selected,
                DateTimeOffset.UtcNow, BindingTarget: target, BindingGeneration: generation, ReservedTokens: reservation,
                RequestedRoute: requested, PriceRevision: CurrentPrice(selected), Purpose: purpose ??
                    (taskId == null ? role : $"{role} task {taskId}"), ProjectRoot: run.Project?.Root,
                ToolDefinitions: tools?.Select(item => item with { Parameters = item.Parameters.Clone() }).ToArray());
            Save(state with { Run = run, Bindings = bindings, Attempts = [.. state.Attempts ?? [], attempt], Decisions = decisions });
            return attempt;

            long ReserveFor(ModelRoute candidate)
            {
                if (!RunRoutes().Contains(candidate))
                    throw new ModelCapabilityException(
                        $"Model {candidate.ConnectionId}/{candidate.ModelId} cannot perform the requested operation: the route is unavailable.",
                        candidate, "route_unavailable");
                return ReserveTokens(prepare == null ? required : prepare(candidate));
            }
        }
    }

    /// <summary>Replaces the run-level permission rules; task rules refine them under this ceiling.</summary>
    public void SetPermissionRules(params PermissionRule[] rules)
    {
        lock (gate)
        {
            if (rules.Any(rule => rule.Scope != "run"))
                throw new ArgumentException("Run-level rules must use the run scope.", nameof(rules));
            Save(state with { Permissions = rules });
        }
    }

    /// <summary>Sets one task-scoped rule; it may tighten but never relax the run-level ceiling.</summary>
    public void SetTaskPermission(string target, string operation, PermissionDecision decision)
    {
        lock (gate)
        {
            var rules = (state.Permissions ?? []).ToList();
            var ceiling = rules.SingleOrDefault(rule => rule.Scope == "run" && rule.Operation == operation);
            if (ceiling is { Decision: PermissionDecision.Block } && decision != PermissionDecision.Block)
                throw new InvalidOperationException($"A task rule cannot exceed the run authority ceiling for {operation}.");
            rules.RemoveAll(rule => rule.Scope == target && rule.Operation == operation);
            rules.Add(new(target, operation, decision));
            Save(state with { Permissions = [.. rules] });
        }
    }

    /// <summary>Resolves the effective permission decision for a target and operation, or null when no rule applies.</summary>
    private PermissionDecision? DecidePermission(string target, string operation)
    {
        var rules = state.Permissions ?? [];
        return rules.FirstOrDefault(rule => rule.Scope == target && rule.Operation == operation)?.Decision
            ?? rules.FirstOrDefault(rule => rule.Scope == "run" && rule.Operation == operation)?.Decision;
    }

    /// <summary>Requires every requested operation to match an explicit permission rule; an uncovered
    /// operation is unknown to the run policy and stops dispatch until a rule names it.</summary>
    public void RequirePermissionCoverage(bool required = true)
    {
        lock (gate)
        {
            if (state.PermissionCoverageRequired == required) return;
            Save(state with { PermissionCoverageRequired = required });
        }
    }

    /// <summary>Records an actionable reconnection prompt and holds the binding target after a
    /// disconnected-provider dispatch; /provider refresh releases the hold.</summary>
    public void RecordProviderDisconnection(string target, ModelRoute route, ProviderFailureKind kind)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var holds = new Dictionary<string, string>(state.ProviderHolds ?? [], StringComparer.Ordinal);
            holds[target] = route.ConnectionId;
            Save(state with
            {
                Run = Append(run, "Provider disconnected",
                    $"Model {route.ConnectionId}/{route.ModelId} failed ({kind}). Reconnect with /provider refresh {route.ConnectionId}; the eligible task resumes once the provider answers.", target),
                ProviderHolds = holds
            });
        }
    }

    /// <summary>Releases the reconnection holds of one provider once; replaying without holds changes nothing.</summary>
    public void MarkProviderReconnected(string connectionId)
    {
        lock (gate)
        {
            var holds = state.ProviderHolds ?? [];
            var remaining = holds.Where(pair => pair.Value != connectionId)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            if (remaining.Count == holds.Count) return;
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            Save(state with
            {
                Run = Append(run, "Provider reconnected",
                    $"/provider refresh {connectionId} answered; held targets resume.", null),
                ProviderHolds = remaining.Count == 0 ? null : remaining
            });
            workQueue?.NotifyChanged();
        }
    }

    /// <summary>Opts one discovered provider in or out of cache warming; enabling an unknown provider is
    /// refused, so warming never sends requests through an unconfigured connection.</summary>
    public void SetCacheWarming(string providerId, bool enabled)
    {
        lock (gate)
        {
            if (state.Run == null) throw new InvalidOperationException("No coding run.");
            if (enabled && !RunRoutes().Any(route => route.ConnectionId == providerId))
                throw new InvalidOperationException(
                    $"Provider {providerId} is not configured for this run; cache warming needs a discovered provider.");
            var optIn = new Dictionary<string, bool>(state.CacheWarmingOptIn ?? [], StringComparer.Ordinal);
            if (optIn.TryGetValue(providerId, out var current) && current == enabled) return;
            optIn[providerId] = enabled;
            Save(state with { CacheWarmingOptIn = optIn });
        }
    }

    /// <summary>Returns whether a provider is opted in for cache warming; callers issue the warm turn
    /// themselves, so every warm request stays a metered tracked attempt.</summary>
    public bool CacheWarmingEnabled(string providerId) =>
        (state.CacheWarmingOptIn ?? []).TryGetValue(providerId, out var enabled) && enabled;

    /// <summary>Persists complete content as a referenced artifact next to the journal and returns its descriptor.</summary>
    public Artifact SaveArtifact(string name, string content, string? note = null)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("Artifacts require a coding run.");
            var bytes = Encoding.UTF8.GetBytes(content);
            var artifact = new Artifact(Guid.NewGuid(), run.Id, name, bytes.Length,
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), note);
            File.WriteAllBytes(ArtifactPath(artifact.Id), bytes);
            Save(state with
            {
                Run = Append(run, "Artifact saved", $"artifact {artifact.Id:D} {name} ({bytes.Length} bytes)"),
                Artifacts = [.. (state.Artifacts ?? []), artifact]
            });
            return artifact;
        }
    }

    /// <summary>Returns the complete stored content of one artifact, or null when it is unknown.</summary>
    public string? LoadArtifact(Guid id)
    {
        lock (gate)
        {
            if ((state.Artifacts ?? []).Any(artifact => artifact.Id == id) && File.Exists(ArtifactPath(id)))
                return File.ReadAllText(ArtifactPath(id));
            return null;
        }
    }

    private string ArtifactPath(Guid id) => path + ".artifact-" + id.ToString("N");

    /// <summary>
    /// Records one independent goal-review verdict. A complete verdict must cite evidence on the reviewed
    /// commit for every plan acceptance criterion; a refusal downgrades to continue and names the tasks to
    /// reopen. Unchanged reviews are bounded and hold the run as blocked.
    /// </summary>
    public GoalVerdict RecordGoalVerdict(string verdict, string reason, string nextAction, string reviewedCommit,
        GoalCitation[] citations)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (state.FinalIntegration is { } integration && reviewedCommit != integration.Candidate)
                throw new InvalidOperationException(
                    $"The judge must review the accepted integration commit {integration.Candidate}.");
            var criteria = (state.Plan ?? []).Select(task => task.Acceptance)
                .Where(acceptance => !string.IsNullOrWhiteSpace(acceptance)).ToArray();
            var (accepted, unmet, message) = GoalReview.Evaluate(criteria, verdict, citations, reviewedCommit);
            if (!accepted && verdict != "complete") throw new InvalidOperationException(message);
            var history = (state.Verdicts ?? []).Where(item => item.RunId == run.Id).ToArray();
            var prior = history.Length > 0 ? history[^1] : null;
            var repeat = prior != null && prior.Verdict == verdict && prior.Reason == reason &&
                prior.Citations.SequenceEqual(citations) ? prior.Repeat + 1 : 1;
            var reopenedTasks = Array.Empty<string>();
            if (!accepted)
            {
                verdict = "continue";
                reopenedTasks = (state.Plan ?? [])
                    .Where(task => unmet.Contains(task.Acceptance, StringComparer.Ordinal))
                    .Select(task => task.Id).ToArray();
                if (repeat > 1) reason = $"{reason} · unchanged review {repeat}";
            }
            if (repeat >= GoalReview.NoProgressLimit && verdict is "continue" or "wait" or "paused")
            {
                verdict = "blocked";
                reason = $"{reason} · held: no progress after {repeat} identical reviews";
                accepted = false;
            }
            var entry = new GoalVerdict(Guid.NewGuid(), run.Id, verdict, reason, nextAction, reviewedCommit,
                citations, unmet, reopenedTasks, accepted && verdict == "complete", repeat, DateTimeOffset.UtcNow);
            Save(state with
            {
                Run = Append(run, "Goal reviewed", $"{verdict}: {reason}"),
                Verdicts = [.. (state.Verdicts ?? []), entry]
            });
            return entry;
        }
    }

    /// <summary>
    /// Saves a versioned workflow definition: identical content is idempotent at its version, changed
    /// content bumps the version. Definitions persist independently of any run.
    /// </summary>
    public WorkflowDefinition SaveWorkflow(string name, PlannedTask[] tasks, TokenBudget budget,
        ModelRoute? planner = null, ModelRoute? worker = null, ModelRoute? reviewer = null)
    {
        lock (gate)
        {
            if (budget.Limit <= 0 || budget.ReservePerAttempt <= 0 || budget.ReservePerAttempt > budget.Limit)
                throw new ArgumentOutOfRangeException(nameof(budget));
            var ids = tasks.Select(task => task.Id).ToHashSet(StringComparer.Ordinal);
            if (tasks.Length == 0 || ids.Count != tasks.Length ||
                tasks.Any(task => task.Prerequisites.Any(prerequisite => !ids.Contains(prerequisite))))
                throw new InvalidOperationException("A workflow needs unique task IDs with resolvable prerequisites.");
            var content = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { name, tasks, planner, worker, reviewer, budget }))));
            var existing = (state.Workflows ?? []).Where(definition => definition.Name == name).ToArray();
            var prior = existing.Length > 0 ? existing.MaxBy(definition => definition.Version) : null;
            if (prior?.ContentHash == content) return prior;
            var definition = new WorkflowDefinition(name, (prior?.Version ?? 0) + 1, tasks, budget, content,
                planner, worker, reviewer);
            Save(state with
            {
                Workflows = [.. (state.Workflows ?? []), definition],
                Run = state.Run == null ? null : Append(state.Run, "Workflow saved", $"{name} v{definition.Version}")
            });
            return definition;
        }
    }

    /// <summary>
    /// Starts a fresh run from the newest version of a saved workflow: its own plan, its own budget, and
    /// scoped role bindings, replacing any finished run in this journal.
    /// </summary>
    public FixtureRun StartWorkflow(string name)
    {
        lock (gate)
        {
            var definition = (state.Workflows ?? []).Where(item => item.Name == name)
                .MaxBy(item => item.Version)
                ?? throw new InvalidOperationException($"No saved workflow named {name}.");
            if (state.Run is { Lifecycle: RunLifecycle.Running or RunLifecycle.Paused } && state.Run.Steps < 20)
                throw new InvalidOperationException("Finish or cancel the active run before starting a workflow.");
            var run = new FixtureRun(Guid.NewGuid(), $"{definition.Name} v{definition.Version}", 0, [],
                Project: state.Project, Staffing: NewRunStaffing());
            var bindings = new Dictionary<string, ModelBinding>(StringComparer.Ordinal);
            if (definition.Planner != null) bindings["planner"] = new(definition.Planner, null, 0);
            if (definition.Worker != null) bindings["worker"] = new(definition.Worker, null, 0);
            if (definition.Reviewer != null) bindings["reviewer"] = new(definition.Reviewer, null, 0);
            Save(state with
            {
                Run = Append(run, "Goal", run.Goal),
                ArchivedSessions = ArchiveCurrent(state),
                Plan = definition.Tasks,
                PlanRevision = 0,
                PlanPolicyRevision = null,
                PlanHistory = null,
                TokenBudget = definition.Budget,
                Bindings = bindings.Count > 0 ? bindings : state.Bindings,
                Attempts = null,
                Actions = null,
                TaskPublications = null,
                WorkerCandidates = null,
                FinalIntegration = null,
                FinalPublished = false
            });
            workQueue?.NotifyChanged();
            return run;
        }
    }

    /// <summary>Schedules one future occurrence of a saved workflow with an explicit missed-run policy
    /// ("hold" keeps a blocked occurrence visible for retry; "skip" records it as missed).</summary>
    public WorkflowSchedule ScheduleWorkflow(string name, DateTimeOffset dueAt, string missedRunPolicy)
    {
        lock (gate)
        {
            if (missedRunPolicy is not ("hold" or "skip"))
                throw new InvalidOperationException("Choose a missed-run policy: hold or skip.");
            if ((state.Workflows ?? []).All(item => item.Name != name))
                throw new InvalidOperationException($"No saved workflow named {name}.");
            var schedule = new WorkflowSchedule(Guid.NewGuid(), name, dueAt, missedRunPolicy, "scheduled");
            Save(state with { Schedules = [.. (state.Schedules ?? []), schedule] });
            return schedule;
        }
    }

    /// <summary>Cancels a scheduled occurrence before it fires; fired, blocked and missed records are history.</summary>
    public void CancelSchedule(Guid id)
    {
        lock (gate)
        {
            var schedules = (state.Schedules ?? []).ToArray();
            var index = Array.FindIndex(schedules, item => item.Id == id);
            if (index < 0) throw new InvalidOperationException("No matching schedule.");
            if (schedules[index].Status != "scheduled")
                throw new InvalidOperationException("Only a scheduled occurrence can be cancelled.");
            schedules[index] = schedules[index] with { Status = "cancelled" };
            Save(state with { Schedules = schedules });
        }
    }

    /// <summary>
    /// Fires every due scheduled occurrence exactly once: one occurrence starts one fresh run with the
    /// definition's own budget and authority. A workflow whose worker provider has no saved credential is
    /// held visible as blocked (or marked missed under a skip policy) instead of silently starting.
    /// Restart replays the durable schedule records, so firing again after a restart duplicates nothing.
    /// </summary>
    public void FireDueSchedules(DateTimeOffset now)
    {
        lock (gate)
        {
            var schedules = (state.Schedules ?? []).ToArray();
            var changed = false;
            for (var index = 0; index < schedules.Length; index++)
            {
                var schedule = schedules[index];
                if (schedule.Status != "scheduled" || schedule.DueAt > now) continue;
                var definition = (state.Workflows ?? []).Where(item => item.Name == schedule.WorkflowName)
                    .MaxBy(item => item.Version);
                var connectionId = definition?.Worker?.ConnectionId;
                // Fixture-routed workers are always available; an external worker provider needs its
                // configured connection (credential) before the occurrence can start.
                if (connectionId != null && !fixtureRoutes.Any(route => route.ConnectionId == connectionId) &&
                    (state.Providers ?? []).All(provider => provider.Id != connectionId))
                {
                    schedules[index] = schedule with
                    {
                        Status = schedule.MissedRunPolicy == "skip" ? "missed" : "blocked",
                        Detail = $"credential unavailable for {connectionId}; add the provider to fire the occurrence."
                    };
                    changed = true;
                    continue;
                }
                var run = default(FixtureRun);
                if (state.Run is { Steps: < 20, Lifecycle: RunLifecycle.Running or RunLifecycle.Paused })
                    continue; // one occurrence at a time: a due occurrence waits while a run is active
                run = StartWorkflow(schedule.WorkflowName);
                schedules[index] = schedule with { Status = "fired", RunId = run.Id, FiredAt = DateTimeOffset.UtcNow };
                changed = true;
            }

            if (changed) Save(state with { Schedules = schedules });
        }
    }

    public WorkflowSchedule[] SchedulesSnapshot()
    {
        lock (gate) return (state.Schedules ?? []).ToArray();
    }

    /// <summary>Records one answered side question. The caller drives the read-only tracked turn; this
    /// boundary stores the question and answer without touching the plan, directions, or task state.</summary>
    public SideQuestion RecordSideQuestion(string question, string answer, string requestId)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (string.IsNullOrWhiteSpace(question) || string.IsNullOrWhiteSpace(answer))
                throw new InvalidOperationException("A side question needs the question and its answer.");
            var entry = new SideQuestion(Guid.NewGuid(), run.Id, question.Trim(), answer.Trim(), requestId,
                DateTimeOffset.UtcNow);
            Save(state with { SideQuestions = [.. (state.SideQuestions ?? []), entry] });
            return entry;
        }
    }

    private Reply InspectQuestions(FixtureRun? run)
    {
        var questions = (state.SideQuestions ?? []).Where(item => item.RunId == run?.Id).ToArray();
        if (questions.Length == 0) return new(run == null ? "No active run." : "No side questions recorded.", run);
        var walkthrough = string.Join(Environment.NewLine, questions.Select(item =>
            $"{item.Id:D} · {item.Question}{Environment.NewLine}  {item.Answer}"));
        return new(walkthrough, run, SideQuestions: questions);
    }

    /// <summary>Stages a proposal inferred from a document. It is durable and searchable as pending review,
    /// but it is not a user instruction until it is approved.</summary>
    public InstructionProposal ProposeInstruction(string proposal, string source)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (string.IsNullOrWhiteSpace(proposal) || string.IsNullOrWhiteSpace(source))
                throw new InvalidOperationException("A proposal needs its text and the document it was inferred from.");
            var entry = new InstructionProposal(Guid.NewGuid(), run.Id, proposal.Trim(), source.Trim(), "pending");
            Save(state with { Proposals = [.. (state.Proposals ?? []), entry] });
            return entry;
        }
    }

    private Reply InspectProposals(FixtureRun? run)
    {
        var proposals = (state.Proposals ?? []).Where(item => item.RunId == run?.Id).ToArray();
        if (proposals.Length == 0) return new(run == null ? "No active run." : "No proposals recorded.", run);
        var walkthrough = string.Join(Environment.NewLine, proposals.Select(item =>
            $"{item.Id:D} · {item.Proposal} · inferred from {item.Source}" +
            (item.Note == null ? "" : $" · {item.Note}") +
            (item.InstructionEvent is { } number ? $" · instruction event {number}" : "")));
        return new(walkthrough, run, Proposals: proposals);
    }

    /// <summary>Reviews one pending proposal: approve makes it a durable user instruction event; remove
    /// or a corrected edit update the durable record, and the search index follows the current text.</summary>
    private Reply ReviewProposal(Guid id, string text, FixtureRun? run)
    {
        if (run is null || run.Steps == 20) return new("No active run.", run);
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var action = parts.Skip(1).FirstOrDefault();
        if (action is not ("approve" or "remove" or "edit") ||
            !Guid.TryParse(parts.Skip(2).FirstOrDefault(), out var proposalId))
            return new("Use /proposal approve <id>, /proposal remove <id>, or /proposal edit <id> <corrected text>.", run);
        var proposals = (state.Proposals ?? []).ToArray();
        var index = Array.FindIndex(proposals, item => item.Id == proposalId && item.RunId == run.Id);
        if (index < 0) return new("No matching proposal for the selected run.", run);
        if (action == "edit")
        {
            var corrected = string.Join(' ', parts.Skip(3));
            if (corrected.Length == 0) return new("Provide the corrected proposal text.", run);
            proposals[index] = proposals[index] with { Proposal = corrected, Note = "corrected before review" };
            var editReply = new Reply($"Proposal {proposalId:D} corrected.", run);
            Save(state with { Proposals = proposals, Receipts = new(state.Receipts) { [id] = editReply } });
            return editReply;
        }
        if (proposals[index].Status != "pending")
            return new("Only a pending proposal can be reviewed.", run);
        Reply reply;
        if (action == "approve")
        {
            run = Append(run, "Instruction accepted", proposals[index].Proposal, "planner", messageId: id);
            proposals[index] = proposals[index] with
            {
                Status = "approved",
                Note = string.Join(' ', parts.Skip(3)),
                ReviewedAt = DateTimeOffset.UtcNow,
                InstructionEvent = run.Events.Length
            };
            reply = new Reply($"Proposal {proposalId:D} approved as a durable user instruction.", run);
        }
        else
        {
            proposals[index] = proposals[index] with
            {
                Status = "removed",
                Note = string.Join(' ', parts.Skip(3)) is { Length: > 0 } note ? note : "removed without review",
                ReviewedAt = DateTimeOffset.UtcNow
            };
            reply = new Reply($"Proposal {proposalId:D} removed; it never became an instruction.", run);
        }
        Save(state with { Run = run, Proposals = proposals, Receipts = new(state.Receipts) { [id] = reply } });
        return reply;
    }

    private Reply InspectWorkflows()
    {
        var workflows = (state.Workflows ?? []).ToArray();
        if (workflows.Length == 0) return new("No saved workflows.", state.Run);
        var walkthrough = string.Join(Environment.NewLine, workflows.Select(definition =>
            $"{definition.Name} v{definition.Version} · {definition.Tasks.Length} tasks · budget {definition.Budget.Limit}/{definition.Budget.ReservePerAttempt}" +
            (definition.Planner == null ? "" : $" · planner {definition.Planner.ConnectionId}/{definition.Planner.ModelId}") +
            (definition.Worker == null ? "" : $" · worker {definition.Worker.ConnectionId}/{definition.Worker.ModelId}") +
            (definition.Reviewer == null ? "" : $" · reviewer {definition.Reviewer.ConnectionId}/{definition.Reviewer.ModelId}")));
        return new(walkthrough, state.Run, Workflows: workflows);
    }

    /// <summary>
    /// Searches this project's durable history — run events, comments, goal-review verdicts, and tool
    /// actions — for a case-insensitive query, returning every match with its provenance.
    /// </summary>
    private Reply SearchHistory(string text, FixtureRun? run)
    {
        var query = text.Length > 8 ? text[8..].Trim() : "";
        if (query.Length < 3) return new("Use /search <text> with at least 3 characters.", run);
        var matches = new List<string>();
        foreach (var item in run?.Events ?? [])
            if (item.Text.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (item.Target?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
                matches.Add($"event {item.Number} at {item.RecordedAt:HH:mm:ss} ({item.Kind}): {item.Text}" +
                    (item.Target == null ? "" : $" · {item.Target}"));
        foreach (var comment in (state.Comments ?? []).Where(item => item.RunId == run?.Id))
            if (comment.Direction.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                comment.Anchor.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (comment.ResolutionEvidence?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
                matches.Add($"comment {comment.Id:D} · {comment.Anchor}@{comment.PlanRevision} · {comment.Direction}" +
                    (comment.ResolutionEvidence == null ? " · unresolved" : $" · resolved with {comment.ResolutionEvidence}"));
        foreach (var verdictItem in (state.Verdicts ?? []).Where(item => item.RunId == run?.Id))
            if (verdictItem.Reason.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                verdictItem.NextAction.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                verdictItem.Citations.Any(citation =>
                    citation.Criterion.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    citation.Evidence.Contains(query, StringComparison.OrdinalIgnoreCase)))
                matches.Add($"verdict {verdictItem.RecordedAt:HH:mm:ss} · {verdictItem.Verdict} · {verdictItem.Reason}" +
                    (verdictItem.Citations.Length == 0 ? "" :
                    $" · evidence {string.Join("; ", verdictItem.Citations.Select(c => $"{c.Criterion}: {c.Evidence} on {c.Commit[..12]}"))}"));
        foreach (var action in (state.Actions ?? []).Where(item => item.RunId == run?.Id))
            if (action.Operation.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                action.Target.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (action.WorkspacePath?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
                matches.Add($"action {action.Id:D} · {action.Operation} · {action.Target}" +
                    (action.ExpectedSha256 == null ? "" : $" · SHA-256 {action.ExpectedSha256[..12]}"));
        foreach (var question in (state.SideQuestions ?? []).Where(item => item.RunId == run?.Id))
            if (question.Question.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                question.Answer.Contains(query, StringComparison.OrdinalIgnoreCase))
                matches.Add($"side question {question.Id:D} · {question.Question} · {question.Answer}");
        foreach (var proposal in (state.Proposals ?? []).Where(item => item.RunId == run?.Id && item.Status != "removed"))
            if (proposal.Proposal.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                proposal.Source.Contains(query, StringComparison.OrdinalIgnoreCase))
                matches.Add($"proposal {proposal.Id:D} · {proposal.Proposal} · inferred from {proposal.Source}" +
                    (proposal.Status == "pending" ? " · pending review" : " · approved as instruction"));
        if (matches.Count == 0) return new($"No matches for '{query}' in this project.", run);
        return new(string.Join(Environment.NewLine, matches) +
            $"{Environment.NewLine}{matches.Count} provenance-tagged matches for '{query}'.", run);
    }

    private Reply InspectVerdicts(FixtureRun? run)
    {
        var verdicts = (state.Verdicts ?? []).Where(item => item.RunId == run?.Id).ToArray();
        if (verdicts.Length == 0) return new(run == null ? "No active run." : "No goal reviews recorded.", run);
        var walkthrough = string.Join(Environment.NewLine, verdicts.Select(item =>
            $"{item.RecordedAt:HH:mm:ss} {item.Verdict} · {item.Reason} · next {item.NextAction}" +
            (item.UnmetCriteria.Length == 0 ? "" : $" · unmet: {string.Join(", ", item.UnmetCriteria)}") +
            (item.ReopenedTasks.Length == 0 ? "" : $" · reopened: {string.Join(", ", item.ReopenedTasks)}") +
            (item.Accepted ? " · accepted" : "")));
        return new(walkthrough, run, Verdicts: verdicts);
    }

    /// <summary>
    /// Portable run handoff commands (S05). Export writes a self-verifying bundle for the active run;
    /// inspect reads such a bundle offline and read-only from any path — the original workspace can be
    /// gone, and reading it grants no execution authority over the exported run. Export replays through
    /// its saved receipt; inspect never writes state or the bundle.
    /// </summary>
    private Reply HandoffAction(Guid id, string text, FixtureRun? run)
    {
        var parts = text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        var action = parts.Length > 1 ? parts[1] : "";
        if (action is not ("export" or "inspect" or "preview"))
            return new("Use /handoff export <directory>, /handoff inspect <directory>, or /handoff preview.", run);
        try
        {
            if (action == "preview")
            {
                var preview = RunHandoff.Preview(state, path);
                return new($"Handoff preview for run {preview.RunId:D} ({preview.Lifecycle}): " +
                    $"{preview.Artifacts.Length} artifacts and {preview.Files.Length} files would be exported. " +
                    $"Redactions: {string.Join(", ", preview.Redactions)}. Export with /handoff export <directory>.", run);
            }
            if (parts.Length != 3) return new($"Use /handoff {action} <directory>.", run);
            var target = ResolveLocalPath(parts[2]);
            if (action == "inspect")
            {
                var report = RunHandoff.Inspect(target);
                return new(DescribeHandoff(report), run, Handoff: report);
            }
            var manifest = RunHandoff.Export(state, path, target);
            var exported = new Reply($"Handoff exported to {Path.GetFullPath(target)}: {manifest.Files.Length} files, " +
                $"{manifest.Artifacts.Length} artifacts. Redactions: {string.Join(", ", manifest.Redactions)}.", run);
            Save(state with { Receipts = new(state.Receipts) { [id] = exported } });
            return exported;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException)
        {
            return new($"Handoff {action} failed: {error.Message}", run);
        }
    }

    private static string DescribeHandoff(HandoffReport report)
    {
        var lines = new List<string>
        {
            $"Handoff run {report.RunId:D} ({report.Lifecycle}, exported {report.ExportedAt:yyyy-MM-dd HH:mm} UTC): {report.Goal}",
            $"Integration: {report.IntegrationRef ?? "none recorded"} — tested {report.TestedCommit ?? "unknown"}, integrated {report.IntegratedCommit ?? "unknown"}",
            $"Criteria: {report.Criteria.Length} ({report.Criteria.Count(entry => entry.Verdict != null)} cited by review)",
            "Worker outcomes: " + (report.WorkerOutcomes.Length == 0 ? "none recorded" :
                string.Join("; ", report.WorkerOutcomes.Select(entry =>
                    $"{entry.Task} {(entry.Published ? "published" : "unpublished")}" +
                    (entry.ReviewableChanges.Length > 0 ? $" with uncommitted {string.Join(", ", entry.ReviewableChanges)}" : "")))),
            "Blockers: " + (report.Blockers.Length == 0 ? "none" : string.Join("; ", report.Blockers)),
            $"Resume: {report.ResumeStep}",
            "Evidence: " + (report.HashesVerified
                ? $"{report.Artifacts.Length} artifacts, all hashes verified"
                : $"{report.Artifacts.Length} artifacts, damaged: {string.Join("; ", report.Damage)}"),
        };
        return string.Join('\n', lines);
    }

    private string ResolveLocalPath(string candidate) => Path.IsPathRooted(candidate)
        ? candidate
        : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, candidate));

    /// <summary>
    /// Doctor (S06): probes each planned task's prerequisites under the coordinator's identity with
    /// harmless operations only. A failed required-isolation probe records the backend as
    /// unavailable and holds just that task with a retry condition; independent tasks stay
    /// runnable. The reply is the redacted receipt, saved for idempotent replay. Contracts inject
    /// <see cref="DoctorDockerRunner"/> to make the Docker probe deterministic.
    /// </summary>
    public IDockerCommandRunner? DoctorDockerRunner { get; set; }

    private Reply RunDoctor(Guid id, string text, FixtureRun? run)
    {
        if (text.Trim() != "/doctor") return new("Use /doctor without arguments.", run);
        var identity = ReadinessDoctor.Identity();
        var docker = new DockerSandboxBackend(DoctorDockerRunner);
        var (dockerBackend, dockerRow) = ReadinessDoctor.ProbeDockerAsync("docker", docker, identity).Result;
        var pipeRow = ReadinessDoctor.ProbeLocalPipe("project", identity);
        var requirements = new Dictionary<string, IsolationRequirement>(
            state.IsolationRequirements ?? [], StringComparer.Ordinal);
        var probes = new List<ReadinessProbeResult>();
        var holds = new List<string>();
        var runnable = new List<string>();
        foreach (var task in state.Plan ?? [])
        {
            if (requirements.GetValueOrDefault(task.Id, IsolationRequirement.None) == IsolationRequirement.Required)
            {
                var row = dockerRow with { Target = task.Id };
                probes.Add(row);
                if (row.Ready) runnable.Add(task.Id);
                else holds.Add(task.Id);
            }
            else
            {
                probes.Add(pipeRow with { Target = task.Id });
                runnable.Add(task.Id);
            }
        }
        if ((state.Plan ?? []).Length == 0)
        {
            probes.Add(dockerRow);
            probes.Add(pipeRow);
        }
        var existing = (state.SandboxBackends ?? []).FirstOrDefault(item => item.Id == dockerBackend.Id);
        if (!ReadinessDoctor.SameBackend(existing, dockerBackend)) RecordSandboxBackend(dockerBackend);
        foreach (var target in holds)
            RecordSandboxHold(target, $"isolation is required for {target} but the doctor probe failed: " +
                $"{string.Join("; ", dockerBackend.MissingPrerequisites)}; retry when the engine answers and rerun /doctor");
        var blocked = dockerRow.Ready ? null :
            "restoring the engine and repeating its probe stays blocked until observed; rerun /doctor after starting the Docker engine";
        var report = new ReadinessReport(identity, probes.ToArray(), holds.ToArray(), runnable.ToArray(), blocked);
        var reply = new Reply(DescribeDoctor(report), run, Readiness: report);
        Save(state with { Receipts = new(state.Receipts) { [id] = reply } });
        return reply;
    }

    private static string DescribeDoctor(ReadinessReport report)
    {
        var lines = new List<string> { $"Doctor — identity {report.Identity} · {report.Probes.Length} probes" };
        foreach (var probe in report.Probes)
            lines.Add($"  task {probe.Target} · {probe.Prerequisite} · {probe.Probe} · " +
                (probe.Ready ? "ready" : $"failed: {probe.Detail}") +
                (probe.Remediation == null ? "" : $" · retry condition: {probe.Remediation}"));
        if (report.Holds.Length > 0) lines.Add("Held: " + string.Join(", ", report.Holds));
        if (report.Runnable.Length > 0) lines.Add("Runnable: " + string.Join(", ", report.Runnable));
        if (report.BlockedQualification != null) lines.Add("Blocked: " + report.BlockedQualification);
        return string.Join('\n', lines);
    }

    /// <summary>
    /// Read-only Git change inspection (S13) for the selected project worktree. Inspection never
    /// writes: the query runs under --no-optional-locks and this handler saves no receipt. Task
    /// scopes are named as unsupported until the desktop integration slice binds them.
    /// </summary>
    private Reply InspectChanges(string text, FixtureRun? run)
    {
        if (text.Contains(' '))
            return new("Use /changes for the selected project worktree; task scopes are unsupported until the desktop integration binds them.", run);
        var project = state.Project;
        if (project == null) return new("Select a Git project to inspect changes.", run);
        try
        {
            var report = WorktreeChanges.Query(project.Root);
            return new(DescribeChanges(report), run, Changes: report);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            return new($"Changes inspection failed: {error.Message}", run);
        }
    }

    private static string DescribeChanges(GitChangesReport report)
    {
        var lines = new List<string>
        {
            $"Changes — {report.Scope.Root} · branch {report.Scope.Branch} · HEAD {report.Scope.HeadCommit[..Math.Min(12, report.Scope.HeadCommit.Length)]} · comparison: {report.Scope.ComparisonLabel}",
            $"Paths: {report.Entries.Count(entry => entry.Staging == "staged")} staged, " +
                $"{report.Entries.Count(entry => entry.Staging == "unstaged")} unstaged, " +
                $"{report.Entries.Count(entry => entry.Staging == "untracked")} untracked" +
                (report.Entries.Length == 0 ? " — the tree is clean" : "") +
                (report.EntriesTruncated ? $" (entry list truncated at {GitChangesLimits.MaxEntries})" : ""),
        };
        foreach (var entry in report.Entries.Take(10))
            lines.Add($"  {entry.Staging,-9} {(entry.Binary ? "binary " : "       ")}{entry.Path}" +
                (entry.OldPath == null ? "" : $" (from {entry.OldPath})"));
        if (report.Entries.Length > 10) lines.Add($"  … {report.Entries.Length - 10} more paths");
        var bytes = System.Text.Encoding.UTF8.GetByteCount(report.UnifiedDiff);
        lines.Add($"Patch: {report.Scope.ComparisonLabel} — {bytes} bytes" +
            (report.DiffTruncated ? $" (abbreviated at {GitChangesLimits.MaxDiffBytes})" : (bytes == 0 ? " — empty" : "")));
        foreach (var note in report.Notes) lines.Add($"Note: {note}");
        return string.Join('\n', lines);
    }

    public ToolAction BeginAction(string target, string requestId, string operation, string expectedSha256,
        string? workspacePath = null, bool requireApproval = false, string? proposedText = null,
        string? originalSha256 = null, string? originalText = null, string? readSha256 = null)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (DecidePermission(target, operation) is { } decision)
            {
                if (decision == PermissionDecision.Block)
                    throw new InvalidOperationException($"Permission blocked: {operation} is not allowed for {target} by the run policy.");
                requireApproval = decision == PermissionDecision.Ask;
            }
            else if (state.PermissionCoverageRequired)
                throw new InvalidOperationException(
                    $"Permission unknown: {operation} is not covered by the run policy for {target}; add a permission rule before requesting it.");
            if (readSha256 != null && workspacePath != null && !MatchesFileSha256(workspacePath, readSha256))
                throw new InvalidOperationException("The file changed after the model read it; read it again before writing.");
            var generation = state.Bindings?.GetValueOrDefault(target)?.Generation;
            var attempt = (state.Attempts ?? []).SingleOrDefault(candidate => candidate.RunId == run.Id &&
                candidate.BindingTarget == target && candidate.BindingGeneration == generation &&
                candidate.Outcome == AttemptOutcome.Succeeded && candidate.RequestId == requestId)
                ?? throw new InvalidOperationException("Action requires the current completed model turn.");
            var actions = state.Actions ?? [];
            if (actions.Any(action => action.AttemptId == attempt.Id && action.Operation == operation))
                throw new InvalidOperationException("Tool action was already recorded.");
            var entry = new ToolAction(Guid.NewGuid(), run.Id, target, attempt.BindingGeneration,
                attempt.Id, operation, expectedSha256, Approval: requireApproval ? ApprovalDecision.Pending : ApprovalDecision.NotRequired,
                WorkspacePath: workspacePath, ProposedText: proposedText, OriginalSha256: originalSha256, OriginalText: originalText,
                ReadSha256: readSha256);
            SaveWithStaffing(state with
            {
                Run = Append(run, "Tool intent", operation, target, requestId: requestId, actionId: entry.Id),
                Actions = [.. actions, entry]
            });
            return entry;
        }
    }

    private static bool MatchesFileSha256(string path, string expected) =>
        SameHash(FileSha256(path), expected);

    private static string? FileSha256(string? path) =>
        path != null && File.Exists(path)
            ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)))
            : null;

    private static bool SameHash(string? left, string? right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    /// <summary>Classifies a settled file action for an auditable scoped restore; it never changes the file.</summary>
    public UndoPreview PreviewUndo(Guid actionId)
    {
        lock (gate) return PreviewUndoCore(actionId);
    }

    private UndoPreview PreviewUndoCore(Guid actionId)
    {
        var action = (state.Actions ?? []).SingleOrDefault(item => item.Id == actionId && item.RunId == state.Run?.Id);
        if (action == null) return new(null, "Unknown", "No matching action for the selected run.");
        if (action.ToolCallId != null)
            return new(action, "NotUndoable", "Extension tool intents have no file effect to restore.");
        if (action.VerifiedSha256 == null)
            return new(action, "NotUndoable", "The write has not settled; deny a pending approval instead.");
        if (action.WorkspacePath == null || action.OriginalText == null || action.OriginalSha256 == null)
            return new(action, "NotUndoable", "The action does not record the original content to restore.");
        var settledAt = (state.Run?.Events ?? []).LastOrDefault(item => item.ActionId == actionId && item.Kind == "Tool settled")?.Number ?? 0;
        var outside = CollectOutsideEffects(action, settledAt);
        var suffix = outside.Length > 0
            ? " Outside the restore (not undone): " + string.Join("; ", outside.Select(item => item.Detail))
            : "";
        var current = FileSha256(action.WorkspacePath);
        if (SameHash(current, action.OriginalSha256))
            return new(action, "AlreadyOriginal", "The file already matches the recorded original; nothing to undo.", outside);
        if (SameHash(current, action.ExpectedSha256))
            return new(action, "Restorable", $"/undo apply {action.Id:D} restores {action.WorkspacePath} to SHA-256 {action.OriginalSha256}.{suffix}", outside);
        return new(action, "Conflict", (current == null
            ? $"The workspace file {action.WorkspacePath} is missing; restore it externally before undoing."
            : $"The file changed after the write (SHA-256 {current} matches neither the recorded write nor the original); resolve the external edit before undoing.") + suffix, outside);
    }

    /// <summary>Identifies later settled writes on the same file and directions recorded for the same target
    /// after this write: effects the restore does not touch.</summary>
    private UndoEffect[] CollectOutsideEffects(ToolAction action, int settledAt)
    {
        if (settledAt <= 0) return [];
        var events = state.Run?.Events ?? [];
        var effects = new List<UndoEffect>();
        foreach (var other in state.Actions ?? [])
        {
            if (other.Id == action.Id || other.WorkspacePath != action.WorkspacePath || other.VerifiedSha256 == null) continue;
            if (events.LastOrDefault(item => item.ActionId == other.Id && item.Kind == "Tool settled") is not { } settlement ||
                settlement.Number <= settledAt) continue;
            effects.Add(new("Action",
                $"{other.Operation} (action {other.Id:D}) settled on the same file after this write.", settlement.Number));
        }
        var target = action.BindingTarget ?? action.Target;
        foreach (var item in events)
        {
            if (item.Number <= settledAt || item.Kind != "Direction recorded" || item.Target != target) continue;
            var quoted = item.Text.Length > 60 ? item.Text[..60] + "…" : item.Text;
            effects.Add(new("Direction", $"direction \"{quoted}\" recorded for {target} after this write.", item.Number));
        }
        return [.. effects.OrderBy(item => item.EventNumber)];
    }

    /// <summary>
    /// Undoes one settled file action through a user-initiated journal path: a fresh read-hash check, a durable
    /// reversal action, the restored content, and its settlement. BeginAction cannot be reused because a reversal
    /// is not model-originated.
    /// </summary>
    private Reply UndoAction(Guid commandId, string text, FixtureRun? run)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 2 or > 3 || (parts.Length == 3 && parts[1] != "apply"))
            return new("Use /undo <action-id> to preview, or /undo apply <action-id> to restore.", run);
        var apply = parts.Length == 3;
        if (!Guid.TryParse(parts[apply ? 2 : 1], out var id))
            return new("Use /undo <action-id> to preview, or /undo apply <action-id> to restore.", run);
        var preview = PreviewUndoCore(id);
        if (preview.Action == null) return new(preview.Message, run);
        if (!apply || preview.Status != "Restorable") return new(preview.Message, run);
        if (run == null || run.Steps == 20 || run.Lifecycle is not (RunLifecycle.Running or RunLifecycle.Paused))
            return new("Undo needs the selected active run.", run);
        var undone = preview.Action;
        if (undone.WorkspacePath == null || undone.OriginalText == null || undone.OriginalSha256 == null)
            return new("The action does not record the original content to restore.", run);
        var restoredBytes = Encoding.UTF8.GetBytes(undone.OriginalText);
        var restoredHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(restoredBytes));
        if (!SameHash(restoredHash, undone.OriginalSha256))
            return new("The recorded original content does not match its hash; restore the file externally.", run);

        var actions = (state.Actions ?? []).ToArray();
        var generation = state.Bindings?.GetValueOrDefault(undone.BindingTarget ?? undone.Target)?.Generation
            ?? undone.Generation;
        var reversal = new ToolAction(Guid.NewGuid(), run.Id, undone.Target, generation, undone.AttemptId,
            $"undo {undone.Id:D}", undone.OriginalSha256, Approval: ApprovalDecision.NotRequired,
            WorkspacePath: undone.WorkspacePath, ProposedText: undone.OriginalText,
            OriginalSha256: undone.ExpectedSha256, ReadSha256: undone.ExpectedSha256);
        run = Append(run, "Undo reversal", undone.Operation, undone.BindingTarget ?? undone.Target, actionId: reversal.Id);
        SaveWithStaffing(state with { Run = run, Actions = [.. actions, reversal] });
        File.WriteAllBytes(undone.WorkspacePath, restoredBytes);
        var observed = FileSha256(undone.WorkspacePath);
        if (!SameHash(observed, undone.OriginalSha256))
            throw new InvalidDataException("The restored file does not match its recorded original hash.");
        reversal = reversal with { VerifiedSha256 = observed };
        actions = (state.Actions ?? []).ToArray();
        var settled = Array.FindIndex(actions, item => item.Id == reversal.Id);
        if (settled < 0) throw new InvalidOperationException("The reversal action disappeared before settlement.");
        actions[settled] = reversal;
        run = Append(run, "Tool settled", undone.Operation, undone.BindingTarget ?? undone.Target, actionId: reversal.Id);
        var reply = new Reply($"Restored {undone.WorkspacePath} to SHA-256 {undone.OriginalSha256} as {reversal.Id:D}.", run);
        SaveWithStaffing(state with
        {
            Run = run,
            Actions = actions,
            Receipts = new(state.Receipts) { [commandId] = reply }
        });
        return reply;
    }

    /// <summary>Atomically records model tool calls as approval-gated extension actions; it never invokes an extension.</summary>
    public ToolAction[] StageExtensionToolCalls(Guid attemptId, IReadOnlyList<ExtensionToolIntentBinding> bindings)
    {
        if (bindings.Count is < 1 or > ModelToolProtocol.MaximumCalls)
            throw new ArgumentException("A staged tool intent needs a bounded nonempty call list.", nameof(bindings));
        ModelToolProtocol.ValidateCalls(bindings.Select(binding => binding.Call).ToArray());
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No active run.");
            if (run.Steps >= 20 || run.Lifecycle is not (RunLifecycle.Running or RunLifecycle.Paused))
                throw new InvalidOperationException("Tool intents require an active run.");
            var attempt = (state.Attempts ?? []).SingleOrDefault(item => item.Id == attemptId && item.RunId == run.Id)
                ?? throw new InvalidOperationException("Tool intents require a model attempt from the active run.");
            if (attempt.Outcome != AttemptOutcome.Succeeded || string.IsNullOrWhiteSpace(attempt.RequestId) ||
                attempt.BindingTarget == null ||
                state.Bindings?.GetValueOrDefault(attempt.BindingTarget)?.Generation != attempt.BindingGeneration)
                throw new InvalidOperationException("Tool intents require the current successful model attempt.");

            var calls = attempt.ToolCalls ?? [];
            var definitions = attempt.ToolDefinitions ?? [];
            if (calls.Length != bindings.Count || bindings.Select(item => item.Call.Id).Distinct(StringComparer.Ordinal).Count() != bindings.Count)
                throw new InvalidOperationException("Staged tool intents must cover the model attempt's exact call set.");
            foreach (var binding in bindings)
            {
                var call = calls.SingleOrDefault(item => item.Id == binding.Call.Id);
                if (call != binding.Call || binding.ToolName != call.Name)
                    throw new InvalidOperationException("A staged tool intent does not match the successful model response.");
                var definition = definitions.SingleOrDefault(item => item.Name == binding.ToolName);
                if (definition == null)
                    throw new InvalidOperationException($"Model returned unoffered tool '{binding.ToolName}'.");
                var record = (state.Extensions ?? []).SingleOrDefault(item => item.Manifest.Id == binding.ExtensionId);
                if (record is not { Enabled: true } || record.Manifest.Version != binding.ExtensionVersion)
                    throw new InvalidOperationException($"Tool extension '{binding.ExtensionId}' is disabled or changed version.");
                var pins = PinnedExtensions(run.Id);
                if (!pins.TryGetValue(binding.ExtensionId, out var pinned) ||
                    pinned != Version.Parse(binding.ExtensionVersion))
                    throw new InvalidOperationException($"Tool extension '{binding.ExtensionId}' was not pinned to this run version.");
                var contribution = record.Manifest.Contributions.SingleOrDefault(item =>
                    item.Id == binding.ContributionId && item.Kind == ExtensionContributionKind.Tool && item.ToolName == binding.ToolName);
                if (contribution?.ToolSchema is not { ValueKind: System.Text.Json.JsonValueKind.Object } schema ||
                    contribution.Description != definition.Description || schema.GetRawText() != definition.Parameters.GetRawText())
                    throw new InvalidOperationException($"Tool '{binding.ToolName}' no longer matches its registered contribution schema.");
            }

            var actions = (state.Actions ?? []).ToArray();
            var result = new ToolAction[bindings.Count];
            var added = new List<ToolAction>();
            for (var index = 0; index < bindings.Count; index++)
            {
                var binding = bindings[index];
                var target = $"extension:{binding.ContributionId}";
                var existing = actions.SingleOrDefault(item => item.AttemptId == attempt.Id && item.ToolCallId == binding.Call.Id);
                if (existing != null)
                {
                    if (existing.Target != target || existing.BindingTarget != attempt.BindingTarget ||
                        existing.ExtensionId != binding.ExtensionId || existing.ExtensionVersion != binding.ExtensionVersion ||
                        existing.ContributionId != binding.ContributionId || existing.ToolName != binding.ToolName ||
                        existing.ArgumentsJson != binding.Call.ArgumentsJson)
                        throw new InvalidDataException("A replayed tool intent changed its registered target or arguments.");
                    result[index] = existing;
                    continue;
                }

                var action = new ToolAction(Guid.NewGuid(), run.Id, target, attempt.BindingGeneration, attempt.Id,
                    $"call {binding.ToolName}", "", Approval: ApprovalDecision.Pending,
                    BindingTarget: attempt.BindingTarget, ExtensionId: binding.ExtensionId,
                    ExtensionVersion: binding.ExtensionVersion, ContributionId: binding.ContributionId,
                    ToolCallId: binding.Call.Id, ToolName: binding.ToolName, ArgumentsJson: binding.Call.ArgumentsJson);
                actions = [.. actions, action];
                added.Add(action);
                result[index] = action;
                run = Append(run, "Tool intent", $"{binding.ToolName} · call {binding.Call.Id}",
                    attempt.BindingTarget, requestId: attempt.RequestId, actionId: action.Id);
            }
            if (added.Count > 0) SaveWithStaffing(state with { Run = run, Actions = actions });
            return result;
        }
    }

    public void SettleAction(Guid id, string verifiedSha256)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var actions = (state.Actions ?? []).ToArray();
            var index = Array.FindIndex(actions, action => action.Id == id && action.RunId == run.Id);
            if (index < 0) throw new InvalidOperationException("Unknown tool action.");
            var action = actions[index];
            if (action.ToolCallId != null)
                throw new InvalidOperationException("Extension tool intents cannot be settled as file-hash actions.");
            if (action.Generation != state.Bindings?.GetValueOrDefault(action.BindingTarget ?? action.Target)?.Generation)
                throw new InvalidOperationException("Stale tool action.");
            if (action.Approval is ApprovalDecision.Pending or ApprovalDecision.Denied)
                throw new InvalidOperationException("Tool action was not approved.");
            if (verifiedSha256 != action.ExpectedSha256)
                throw new InvalidDataException("Tool effect does not match its recorded intent.");
            if (action.VerifiedSha256 == verifiedSha256) return;
            actions[index] = action with { VerifiedSha256 = verifiedSha256 };
            Save(state with
            {
                Run = Append(run, "Tool settled", action.Operation, action.Target, actionId: id),
                Actions = actions
            });
        }
    }

    public ToolAction[] ActionsFor(string target)
    {
        lock (gate)
            return (state.Actions ?? []).Where(action => action.RunId == state.Run?.Id && action.Target == target).ToArray();
    }

    /// <summary>Returns one action of the active run, or null when it is unknown.</summary>
    public ToolAction? FindAction(Guid id)
    {
        lock (gate)
            return (state.Actions ?? []).SingleOrDefault(action => action.Id == id && action.RunId == state.Run?.Id);
    }

    /// <summary>Records one approved extension tool intent's durable result or error; an identical replay is a no-op.</summary>
    public ToolAction RecordToolActionResult(Guid actionId, string? resultJson, string? toolError)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var actions = (state.Actions ?? []).ToArray();
            var index = Array.FindIndex(actions, action => action.Id == actionId && action.RunId == run.Id);
            if (index < 0) throw new InvalidOperationException("Unknown tool action.");
            var action = actions[index];
            if (action.ToolCallId == null)
                throw new InvalidOperationException("Only extension tool intents record tool results.");
            if (action.Approval != ApprovalDecision.Allowed)
                throw new InvalidOperationException("Tool action was not approved.");
            if (action.ToolResultJson != null || action.ToolError != null)
            {
                if (action.ToolResultJson == resultJson && action.ToolError == toolError) return action;
                throw new InvalidOperationException("The tool action already recorded a different result.");
            }
            actions[index] = action with { ToolResultJson = resultJson, ToolError = toolError };
            Save(state with
            {
                Run = Append(run, "Tool resolved", $"{action.ToolName} · call {action.ToolCallId}",
                    action.BindingTarget ?? action.Target, actionId: action.Id),
                Actions = actions
            });
            return actions[index];
        }
    }

    /// <summary>Returns the resolved extension tool results recorded for one binding target, in action order.</summary>
    public ToolAction[] ToolResultsFor(string target)
    {
        lock (gate)
            return (state.Actions ?? []).Where(action => action.RunId == state.Run?.Id &&
                (action.BindingTarget ?? action.Target) == target && action.ToolCallId != null &&
                (action.ToolResultJson != null || action.ToolError != null)).ToArray();
    }

    /// <summary>Returns resolved tool results for one target that no model turn has received yet.</summary>
    public ToolAction[] PendingToolResults(string target)
    {
        lock (gate)
            return (state.Actions ?? []).Where(action => action.RunId == state.Run?.Id &&
                (action.BindingTarget ?? action.Target) == target && action.ToolCallId != null &&
                (action.ToolResultJson != null || action.ToolError != null) && action.DeliveredTo == null).ToArray();
    }

    /// <summary>Marks every resolved tool result for one target as delivered to a model attempt.</summary>
    public void MarkToolResultsDelivered(string target, Guid attemptId)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var actions = (state.Actions ?? []).ToArray();
            var changed = false;
            for (var index = 0; index < actions.Length; index++)
            {
                var action = actions[index];
                if (action.RunId != run.Id || (action.BindingTarget ?? action.Target) != target ||
                    action.ToolCallId == null || action.DeliveredTo != null ||
                    (action.ToolResultJson == null && action.ToolError == null)) continue;
                actions[index] = action with { DeliveredTo = attemptId };
                changed = true;
            }
            if (!changed) return;
            Save(state with
            {
                Run = Append(run, "Tool results delivered", $"{target} · attempt {attemptId:D}", target),
                Actions = actions
            });
        }
    }

    /// <summary>Sets one target's sandbox-isolation requirement; Required holds dispatch until a backend is available.</summary>
    public void SetTaskIsolation(string target, IsolationRequirement requirement)
    {
        if (!Enum.IsDefined(requirement)) throw new ArgumentOutOfRangeException(nameof(requirement));
        lock (gate)
        {
            var requirements = new Dictionary<string, IsolationRequirement>(
                state.IsolationRequirements ?? [], StringComparer.Ordinal);
            if (requirement == IsolationRequirement.None) requirements.Remove(target);
            else requirements[target] = requirement;
            Save(state with { IsolationRequirements = requirements });
        }
    }

    /// <summary>Records one explicitly discovered sandbox backend and its missing prerequisites; a
    /// transition from available to unavailable is a durable event because required-isolation targets
    /// are held again from that point.</summary>
    public void RecordSandboxBackend(SandboxBackend backend)
    {
        lock (gate)
        {
            var backends = (state.SandboxBackends ?? []).ToList();
            var previous = backends.FirstOrDefault(item => item.Id == backend.Id);
            backends.RemoveAll(item => item.Id == backend.Id);
            backends.Add(backend);
            var run = state.Run;
            if (previous is { Available: true } && !backend.Available && run != null)
                run = Append(run, "Sandbox backend unavailable",
                    $"{backend.Id} is no longer available (missing: {string.Join(", ", backend.MissingPrerequisites)}); required-isolation targets are held.", null);
            if (run != null)
                run = Append(run, "Sandbox backend discovered",
                    backend.Available
                        ? $"{backend.Id} available for {backend.Configuration ?? "the selected image"}."
                        : $"{backend.Id} unavailable (missing: {string.Join(", ", backend.MissingPrerequisites)}).",
                    null);
            Save(state with { SandboxBackends = [.. backends], Run = run });
        }
    }

    public Reply RecordSandboxDiscovery(Guid commandId, SandboxBackend backend)
    {
        lock (gate)
        {
            if (state.Receipts.TryGetValue(commandId, out var saved)) return saved;
            var backends = (state.SandboxBackends ?? []).ToList();
            var previous = backends.FirstOrDefault(item => item.Id == backend.Id);
            backends.RemoveAll(item => item.Id == backend.Id);
            backends.Add(backend);
            var run = state.Run;
            if (run != null && previous is { Available: true } && !backend.Available)
                run = Append(run, "Sandbox backend unavailable",
                    $"{backend.Id} is no longer available (missing: {string.Join(", ", backend.MissingPrerequisites)}); required-isolation targets are held.", null);
            if (run != null)
                run = Append(run, "Sandbox backend discovered",
                    backend.Available
                        ? $"{backend.Id} available for {backend.Configuration ?? "the selected image"}."
                        : $"{backend.Id} unavailable (missing: {string.Join(", ", backend.MissingPrerequisites)}).",
                    null);
            var reply = new Reply(backend.Available
                ? $"Docker sandbox is available for image {backend.Configuration}."
                : $"Docker sandbox is unavailable: {string.Join("; ", backend.MissingPrerequisites)}.", run);
            Save(state with
            {
                SandboxBackends = [.. backends], Run = run,
                Receipts = new(state.Receipts) { [commandId] = reply }
            });
            return reply;
        }
    }

    public void RecordSandboxHold(string target, string reason)
    {
        lock (gate)
        {
            if (state.Run is not { } run) return;
            var previous = run.Events.LastOrDefault(item => item.Kind == "Task held" && item.Target == target);
            if (previous?.Text == reason) return;
            Save(state with { Run = Append(run, "Task held", reason, target) });
        }
    }

    public void RecordSandboxExecutionUnavailable(string target, SandboxBackend backend)
    {
        lock (gate)
        {
            var backends = (state.SandboxBackends ?? []).ToList();
            backends.RemoveAll(item => item.Id == backend.Id);
            backends.Add(backend);
            var run = state.Run;
            if (run != null)
            {
                run = Append(run, "Sandbox backend unavailable",
                    $"{backend.Id} became unavailable during {target} (missing: {string.Join(", ", backend.MissingPrerequisites)}).", target);
                if ((state.IsolationRequirements ?? []).GetValueOrDefault(target, IsolationRequirement.None) == IsolationRequirement.Required)
                {
                    var reason = $"isolation is required for {target} but {backend.Id} disappeared: {string.Join("; ", backend.MissingPrerequisites)}";
                    run = Append(run, "Task held", reason, target);
                }
            }
            Save(state with { SandboxBackends = [.. backends], Run = run });
        }
    }

    public SandboxBackend[] SandboxBackends()
    {
        lock (gate) return (state.SandboxBackends ?? []).ToArray();
    }

    public Dictionary<string, IsolationRequirement> IsolationRequirements()
    {
        lock (gate) return new(state.IsolationRequirements ?? [], StringComparer.Ordinal);
    }

    public string? TaskIsolationHoldReason(string target, string? image)
    {
        lock (gate)
        {
            if ((state.IsolationRequirements ?? []).GetValueOrDefault(target, IsolationRequirement.None) != IsolationRequirement.Required)
                return null;
            if (string.IsNullOrWhiteSpace(image))
                return $"isolation is required for {target} but the execution check has no sandbox image";
            var backend = (state.SandboxBackends ?? []).FirstOrDefault(item => item.Id == "docker");
            if (backend is not { Available: true }) return IsolationHoldReason(target);
            if (backend.Configuration != null && !string.Equals(backend.Configuration, image, StringComparison.Ordinal))
                return $"isolation is required for {target} but Docker image {image} was not explicitly discovered";
            return null;
        }
    }

    /// <summary>Returns the hold reason when a target requires isolation and no discovered backend is available.</summary>
    private string? IsolationHoldReason(string target)
    {
        var requirement = (state.IsolationRequirements ?? []).GetValueOrDefault(target, IsolationRequirement.None);
        if (requirement != IsolationRequirement.Required) return null;
        var backends = (state.SandboxBackends ?? []).ToArray();
        if (backends.Any(backend => backend.Available)) return null;
        var missing = backends.Length == 0 ? "none discovered" :
            string.Join("; ", backends.Select(backend =>
                $"{backend.Id} (missing: {string.Join(", ", backend.MissingPrerequisites)})"));
        return $"isolation is required for {target} but no sandbox backend is available ({missing})";
    }

    /// <summary>
    /// Assistance sessions: opt-in per-run browser/desktop tool sessions with scoped references,
    /// navigation generations, and user takeover of interactive control.
    /// </summary>
    public AssistanceSession StartAssistanceSession(string tool, string scope) =>
        StartAssistanceSession(tool, scope, ["node-1", "node-2"]);

    public AssistanceSession StartAssistanceSession(string tool, string scope, string[] knownReferences,
        string? targetId = null, string? url = null, string? title = null, string? transferRoot = null,
        string[]? allowedSendOrigins = null, string? artifactDirectory = null, string[]? referenceLabels = null,
        int? uiActionCount = null)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (run.Lifecycle is not (RunLifecycle.Running or RunLifecycle.Paused))
                throw new InvalidOperationException("Assistance requires an active run.");
            if ((state.AssistanceSessions ?? []).Any(session =>
                session.RunId == run.Id && session.ClosedAt == null))
                throw new InvalidOperationException("An assistance session is already active for this run.");
            var session = new AssistanceSession(Guid.NewGuid(), run.Id, tool, scope, 1,
                run.Id.ToString(), [.. knownReferences], DateTimeOffset.UtcNow, TargetId: targetId,
                Url: url, Title: title, TransferRoot: transferRoot,
                AllowedSendOrigins: [.. allowedSendOrigins ?? []], ArtifactDirectory: artifactDirectory,
                ReferenceLabels: [.. referenceLabels ?? []], UiActionCount: uiActionCount);
            Save(state with
            {
                AssistanceSessions = [.. (state.AssistanceSessions ?? []), session],
                Run = Append(run, "Assistance session", $"{tool} · scope {scope} · generation 1")
            });
            return session;
        }
    }

    public AssistanceSession[] AssistanceSessions()
    {
        lock (gate) return [.. state.AssistanceSessions ?? []];
    }

    public AssistanceSession? ActiveAssistanceSession()
    {
        lock (gate)
        {
            var runId = state.Run?.Id;
            return (state.AssistanceSessions ?? []).LastOrDefault(session =>
                session.RunId == runId && session.ClosedAt == null);
        }
    }

    private (AssistanceSession Session, AssistanceSession[] All) ActiveAssistanceSession(Guid sessionId)
    {
        var run = state.Run ?? throw new InvalidOperationException("No coding run.");
        var sessions = (state.AssistanceSessions ?? []).ToArray();
        var index = Array.FindIndex(sessions, session =>
            session.Id == sessionId && session.RunId == run.Id && session.ClosedAt == null);
        if (index < 0) throw new InvalidOperationException("No matching active assistance session.");
        return (sessions[index], sessions);
    }

    /// <summary>Checks ownership and the current observation before the adapter receives input permission.</summary>
    public AssistanceSession ValidateAssistanceInput(Guid sessionId, string reference)
    {
        lock (gate)
        {
            var (session, _) = ActiveAssistanceSession(sessionId);
            EnsureAssistanceControl(session);
            if (!session.KnownReferences.Contains(reference, StringComparer.Ordinal))
                throw new InvalidOperationException(
                    $"Stale or unknown reference '{reference}'; re-observe the session (generation {session.Generation}) before acting.");
            return session;
        }
    }

    public AssistanceSession EnsureAssistanceControl(Guid sessionId)
    {
        lock (gate)
        {
            var (session, _) = ActiveAssistanceSession(sessionId);
            EnsureAssistanceControl(session);
            return session;
        }
    }

    private static void EnsureAssistanceControl(AssistanceSession session)
    {
        if (session.Owner == "user")
            throw new InvalidOperationException("The user has control of this session; wait for release before acting.");
        if (session.Owner == "screen-lock")
            throw new InvalidOperationException("The screen is locked; interactive assistance is paused until the user releases control.");
    }

    /// <summary>Records an action only after ownership and the current accessibility reference are validated.</summary>
    public AssistanceSession ActOnReference(Guid sessionId, string reference, string operation)
    {
        lock (gate)
        {
            var (session, sessions) = ActiveAssistanceSession(sessionId);
            var run = state.Run!;
            EnsureAssistanceControl(session);
            if (!session.KnownReferences.Contains(reference, StringComparer.Ordinal))
                throw new InvalidOperationException(
                    $"Stale or unknown reference '{reference}'; re-observe the session (generation {session.Generation}) before acting.");
            var runAfter = Append(run, "Assistance action",
                $"{operation} on {reference} (generation {session.Generation})", sessionId.ToString());
            Save(state with { Run = runAfter, AssistanceSessions = sessions });
            return session;
        }
    }

    /// <summary>
    /// Navigates the session: bumps its generation, invalidates every known reference, and adopts the
    /// fresh observation of the new page's references reported by the tool.
    /// </summary>
    public AssistanceSession NavigateAssistanceSession(Guid sessionId, string to, string[] observedReferences,
        string? targetId = null, string? url = null, string? title = null, string[]? referenceLabels = null,
        int? uiActionCount = null)
    {
        lock (gate)
        {
            var (session, sessions) = ActiveAssistanceSession(sessionId);
            var run = state.Run!;
            if (session.Owner == "user" || session.Owner == "screen-lock")
                throw new InvalidOperationException("The user has control of this session; wait for release before navigating.");
            var navigated = session with
            {
                Generation = session.Generation + 1,
                KnownReferences = [.. observedReferences],
                TargetId = targetId ?? session.TargetId,
                Url = url ?? to,
                Title = title ?? session.Title,
                ReferenceLabels = [.. referenceLabels ?? []],
                UiActionCount = uiActionCount
            };
            sessions[Array.IndexOf(sessions, session)] = navigated;
            Save(state with
            {
                AssistanceSessions = sessions,
                Run = Append(run, "Assistance navigated",
                    $"{to} (generation {navigated.Generation}, {observedReferences.Length} references)",
                    sessionId.ToString())
            });
            return navigated;
        }
    }

    /// <summary>Adopts the adapter's current observation without changing the interaction generation.</summary>
    public AssistanceSession UpdateAssistanceObservation(Guid sessionId, string[] observedReferences,
        string? targetId, string? url, string? title, string[]? referenceLabels = null, int? uiActionCount = null)
    {
        lock (gate)
        {
            var (session, sessions) = ActiveAssistanceSession(sessionId);
            var run = state.Run!;
            var updated = session with
            {
                KnownReferences = [.. observedReferences],
                TargetId = targetId ?? session.TargetId,
                Url = url ?? session.Url,
                Title = title ?? session.Title,
                ReferenceLabels = [.. referenceLabels ?? []],
                UiActionCount = uiActionCount
            };
            sessions[Array.IndexOf(sessions, session)] = updated;
            Save(state with
            {
                AssistanceSessions = sessions,
                Run = Append(run, "Assistance observed",
                    $"{updated.Title ?? updated.Url ?? updated.TargetId ?? "target"} · generation {updated.Generation} · {observedReferences.Length} references",
                    sessionId.ToString())
            });
            return updated;
        }
    }

    /// <summary>Transfers interactive control: the user takes over, or the run regains it on release.</summary>
    public AssistanceSession SetAssistanceOwner(Guid sessionId, string owner)
    {
        lock (gate)
        {
            var (session, sessions) = ActiveAssistanceSession(sessionId);
            var run = state.Run!;
            if (owner != session.RunId.ToString() && owner is not ("user" or "screen-lock"))
                throw new InvalidOperationException("Assistance control can belong to the run, the user, or the screen lock.");
            if (session.Owner == owner) return session;
            var updated = session with { Owner = owner, Paused = owner is "user" or "screen-lock" };
            sessions[Array.IndexOf(sessions, session)] = updated;
            Save(state with
            {
                AssistanceSessions = sessions,
                Run = Append(run, "Assistance ownership", $"{session.Owner} -> {owner}", sessionId.ToString())
            });
            return updated;
        }
    }

    /// <summary>Closes one session (the tray stop action); its slot frees for a new session.</summary>
    public AssistanceSession CloseAssistanceSession(Guid sessionId)
    {
        lock (gate)
        {
            var (session, sessions) = ActiveAssistanceSession(sessionId);
            var run = state.Run!;
            var closed = session with { ClosedAt = DateTimeOffset.UtcNow, Paused = true };
            sessions[Array.IndexOf(sessions, session)] = closed;
            Save(state with
            {
                AssistanceSessions = sessions,
                Run = Append(run, "Assistance closed", session.Tool, sessionId.ToString())
            });
            return closed;
        }
    }

    /// <summary>
    /// Headless and remote clients: registered devices carry tokens; revocation cuts all client access;
    /// event pages replay from a saved cursor; commands run under the same receipts as local ones, so a
    /// client retry cannot approve the same action twice.
    /// </summary>
    public ClientSession RegisterClient(string device)
    {
        lock (gate)
        {
            if ((state.Clients ?? []).Any(client => client.Device == device && !client.Revoked))
                throw new InvalidOperationException($"Client '{device}' is already registered.");
            var rawToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var session = new ClientSession(Guid.NewGuid(), device, HashClientToken(rawToken),
                false, DateTimeOffset.UtcNow);
            Save(state with
            {
                Clients = [.. (state.Clients ?? []), session],
                Run = state.Run == null ? null : Append(state.Run, "Client registered",
                    $"{session.Device} on {FixtureProtocol.ClientProtocol}", messageId: session.Id)
            });
            return session with { Token = rawToken };
        }
    }

    public ClientSession RevokeClient(Guid clientId)
    {
        lock (gate)
        {
            var clients = (state.Clients ?? []).ToArray();
            var index = Array.FindIndex(clients, client => client.Id == clientId);
            if (index < 0) throw new InvalidOperationException("Unknown client.");
            if (clients[index].Revoked) return clients[index];
            clients[index] = clients[index] with { Revoked = true };
            Save(state with
            {
                Clients = clients,
                Run = state.Run == null ? null : Append(state.Run, "Client revoked", clients[index].Device)
            });
            return clients[index];
        }
    }

    private ClientSession ClientForToken(string token)
    {
        var presentedHash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        var session = (state.Clients ?? []).SingleOrDefault(client => FixedTimeTokenHashEquals(client.TokenHash, presentedHash))
            ?? throw new InvalidOperationException("Unknown client token.");
        if (session.Revoked) throw new InvalidOperationException("This device's access was revoked.");
        return session;
    }

    private static bool FixedTimeTokenHashEquals(string storedHash, byte[] presentedHash)
    {
        try
        {
            var storedBytes = Convert.FromHexString(storedHash);
            return storedBytes.Length == presentedHash.Length &&
                   CryptographicOperations.FixedTimeEquals(storedBytes, presentedHash);
        }
        catch (FormatException) { return false; }
    }

    private static string HashClientToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static byte[] MigrateLegacyClientTokens(byte[] json)
    {
        var root = JsonNode.Parse(json);
        if (root?["Clients"] is not JsonArray clients) return json;
        var changed = false;
        foreach (var client in clients.OfType<JsonObject>())
        {
            if (client["Token"] is not JsonValue tokenValue || !tokenValue.TryGetValue<string>(out var rawToken) ||
                string.IsNullOrEmpty(rawToken))
                continue;
            client["TokenHash"] = HashClientToken(rawToken);
            client.Remove("Token");
            changed = true;
        }
        return changed ? Encoding.UTF8.GetBytes(root.ToJsonString()) : json;
    }

    /// <summary>Replays run events after a client's saved cursor; the new cursor is the run's event count.</summary>
    public ClientEventPage ClientEvents(string token, int cursor)
    {
        lock (gate)
        {
            ClientForToken(token);
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (cursor < 0 || cursor > run.Events.Length)
                throw new InvalidOperationException("Cursor does not match this run's event history.");
            return new ClientEventPage(run.Events.Skip(cursor).ToArray(), run.Events.Length);
        }
    }

    /// <summary>Replays events for a specific active or archived run ID after a client's saved cursor.</summary>
    public SessionEventReplay ClientEvents(string token, Guid runId, int cursor)
    {
        lock (gate)
        {
            ClientForToken(token);
            return ReplaySessionEventsLocked(runId, cursor);
        }
    }

    /// <summary>Lists active and archived sessions, optionally filtered by project path, goal, or run ID. Read-only.</summary>
    public SessionListReport ListSessions(string? filter = null)
    {
        lock (gate) return ListSessionsLocked(filter);
    }

    /// <summary>Opens an active or archived session by run ID without mutating journal state. Read-only.</summary>
    public SessionSnapshot? OpenSession(Guid runId)
    {
        lock (gate) return OpenSessionLocked(runId);
    }

    /// <summary>Replays events for one run ID from a saved cursor without mutating journal state. Read-only.</summary>
    public SessionEventReplay ReplaySessionEvents(Guid runId, int cursor)
    {
        lock (gate) return ReplaySessionEventsLocked(runId, cursor);
    }

    private SessionListReport ListSessionsLocked(string? filter)
    {
        var query = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();
        var items = new List<SessionSummary>();
        if (state.Run is { } active)
            items.Add(SummarizeSession(active, state.Bindings, archived: false, fallbackRecorded: null, archivedAt: null));
        foreach (var archived in (state.ArchivedSessions ?? []).Reverse())
        {
            if (state.Run?.Id == archived.Run.Id) continue;
            items.Add(SummarizeSession(archived.Run, archived.Bindings, archived: true,
                archived.RecordedRoute, archived.ArchivedAt));
        }
        if (query != null)
        {
            items = items.Where(item =>
                item.Goal.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (item.ProjectRoot?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                item.RunId.ToString("D").Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.RouteDisplay.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        return new SessionListReport(items.ToArray(), query);
    }

    private SessionSummary SummarizeSession(FixtureRun run, Dictionary<string, ModelBinding>? bindings,
        bool archived, ModelRoute? fallbackRecorded, DateTimeOffset? archivedAt)
    {
        var (recorded, display) = SessionRouteDisplay.Resolve(run, bindings, state.Attempts, fallbackRecorded);
        var updatedAt = run.Events.LastOrDefault()?.RecordedAt ?? archivedAt ?? run.Staffing?.StartedAt;
        return new SessionSummary(
            run.Id,
            run.Goal,
            run.Lifecycle,
            archived,
            run.Project?.Root,
            run.Project?.BaseCommit,
            display,
            recorded,
            run.Events.Length,
            updatedAt);
    }

    private (FixtureRun Run, Dictionary<string, ModelBinding>? Bindings, PlannedTask[]? Plan,
        ModelRoute? FallbackRecorded, bool Archived)? FindSessionLocked(Guid runId)
    {
        if (state.Run is { } active && active.Id == runId)
            return (active, state.Bindings, state.Plan, null, false);
        var archived = (state.ArchivedSessions ?? []).LastOrDefault(item => item.Run.Id == runId);
        if (archived != null)
            return (archived.Run, archived.Bindings, archived.Plan, archived.RecordedRoute, true);
        return null;
    }

    private SessionSnapshot? OpenSessionLocked(Guid runId)
    {
        if (FindSessionLocked(runId) is not { } found) return null;
        var (run, bindings, plan, fallbackRecorded, archived) = found;
        var (recorded, display) = SessionRouteDisplay.Resolve(run, bindings, state.Attempts, fallbackRecorded);
        var readOnly = archived || run.Steps == 20 || run.Lifecycle is RunLifecycle.Completed or RunLifecycle.Cancelled or RunLifecycle.Rejected;
        return new SessionSnapshot(
            run.Id,
            run.Goal,
            run.Lifecycle,
            archived,
            readOnly,
            run.Project,
            display,
            recorded,
            CopyBindings(bindings) ?? new Dictionary<string, ModelBinding>(StringComparer.Ordinal),
            run.Events.Length,
            run.Events.ToArray(),
            (plan ?? []).ToArray(),
            archived ? [] : RunRoutes());
    }

    private SessionEventReplay ReplaySessionEventsLocked(Guid runId, int cursor)
    {
        if (FindSessionLocked(runId) is not { } found)
            throw new InvalidOperationException($"Unknown session {runId:D}.");
        var (run, _, _, _, archived) = found;
        if (cursor < 0 || cursor > run.Events.Length)
            throw new InvalidOperationException("Cursor does not match this run's event history.");
        return new SessionEventReplay(run.Id, run.Events.Skip(cursor).ToArray(), run.Events.Length, archived);
    }

    private Reply InspectSessions(string text, FixtureRun? run)
    {
        var filter = text.Length > "/sessions".Length ? text["/sessions".Length..].Trim() : null;
        var report = ListSessionsLocked(filter);
        if (report.Sessions.Length == 0)
            return new(filter == null ? "No sessions recorded." : $"No sessions matching '{filter}'.", run, Sessions: report);
        var lines = report.Sessions.Select(item =>
            $"{item.RunId:D} · {(item.Archived ? "archived" : "active")} · {item.Lifecycle} · route {item.RouteDisplay} · cursor {item.Cursor} · " +
            $"{(item.ProjectRoot ?? "no project")} · {item.Goal}");
        return new(string.Join(Environment.NewLine, lines), run, Sessions: report);
    }

    private Reply InspectSession(string text, FixtureRun? run)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 2 or > 3 || !Guid.TryParse(parts[1], out var runId))
            return new("Use /session <run-id> [cursor].", run);
        var cursor = 0;
        if (parts.Length == 3 && (!int.TryParse(parts[2], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out cursor) || cursor < 0))
            return new("Use /session <run-id> [cursor].", run);
        var snapshot = OpenSessionLocked(runId);
        if (snapshot == null)
            return new($"Unknown session {runId:D}.", run);
        if (cursor > snapshot.Cursor)
            return new("Cursor does not match this run's event history.", run, Session: snapshot);
        var replay = ReplaySessionEventsLocked(runId, cursor);
        var access = snapshot.Archived ? "archived · read-only" : snapshot.ReadOnly ? "read-only" : "active";
        var message = $"{snapshot.RunId:D} · {access} · {snapshot.Lifecycle} · route {snapshot.RouteDisplay} · cursor {replay.Cursor} · {snapshot.Goal}";
        return new(message, run, Session: snapshot, Replay: replay, Bindings: snapshot.Bindings);
    }

    private static ArchivedSession[]? ArchiveCurrent(State current)
    {
        var existing = (current.ArchivedSessions ?? []).ToList();
        if (current.Run is not { } previous)
            return existing.Count == 0 ? null : existing.ToArray();
        var (recorded, _) = SessionRouteDisplay.Resolve(previous, current.Bindings, current.Attempts);
        var entry = new ArchivedSession(previous, CopyBindings(current.Bindings), current.Plan?.ToArray(), recorded, DateTimeOffset.UtcNow);
        var index = existing.FindIndex(item => item.Run.Id == previous.Id);
        if (index >= 0) existing[index] = entry;
        else existing.Add(entry);
        return existing.ToArray();
    }

    private static Dictionary<string, ModelBinding>? CopyBindings(Dictionary<string, ModelBinding>? bindings) =>
        bindings == null ? null : new Dictionary<string, ModelBinding>(bindings, StringComparer.Ordinal);

    private static DecisionRecord NewDecision(
        State current,
        Guid runId,
        string kind,
        string summary,
        string resultingAction,
        string precedence,
        string? target = null,
        DateTimeOffset? recordedDeadline = null,
        bool? manualOverride = null,
        int? workerLimit = null,
        int? recommendedWorkers = null,
        ModelRoute? requestedRoute = null,
        ModelRoute? selectedRoute = null,
        string? fallbackReason = null,
        long? policyRevision = null,
        string? skillName = null,
        string? skillSha256 = null,
        int? planRevision = null,
        string? policyInstructions = null)
    {
        var sequence = (current.Decisions?.Length ?? 0) + 1;
        return new DecisionRecord(
            sequence,
            Guid.NewGuid(),
            runId,
            kind,
            summary,
            resultingAction,
            precedence,
            DateTimeOffset.UtcNow,
            target,
            recordedDeadline,
            manualOverride,
            workerLimit,
            recommendedWorkers,
            requestedRoute,
            selectedRoute,
            fallbackReason,
            policyRevision,
            skillName,
            skillSha256,
            planRevision,
            policyInstructions);
    }

    /// <summary>Returns historical decision explanations without mutating state. Missing legacy provenance is marked "unknown".</summary>
    public DecisionExplanation[] ExplainDecisions(string? selector = null, Guid? runId = null)
    {
        lock (gate) return ExplainDecisionsLocked(selector, runId);
    }

    private DecisionExplanation[] ExplainDecisionsLocked(string? selector, Guid? runId)
    {
        var targetRunId = runId ?? state.Run?.Id;
        var records = (state.Decisions ?? [])
            .Where(item => targetRunId == null || item.RunId == targetRunId.Value)
            .Select(DecisionExplanation.FromRecord)
            .ToList();

        if (records.Count == 0 && targetRunId is { } id && FindSessionLocked(id) is { } found)
        {
            foreach (var item in found.Run.Events)
            {
                if (item.Kind is "Model fallback applied" or "Planning policy" or "Plan accepted"
                    or "Worker limit" or "Worker ownership" or "Delivery target" or "Automatic worker limit")
                    records.Add(DecisionExplanation.FromLegacyEvent(id, item));
            }
        }

        if (string.IsNullOrWhiteSpace(selector))
            return records.ToArray();

        var token = selector.Trim();
        if (int.TryParse(token, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var number))
            return records.Where(item => item.Sequence == number).ToArray();

        if (Guid.TryParse(token, out var decisionId))
            return records.Where(item => item.DecisionId == decisionId).ToArray();

        var normalized = token.ToLowerInvariant() switch
        {
            "fallback" => "model-fallback",
            "skill" or "plan" => "skill-plan",
            _ => token.ToLowerInvariant()
        };

        return records.Where(item =>
            item.Kind.Equals(normalized, StringComparison.OrdinalIgnoreCase) ||
            item.Summary.Contains(token, StringComparison.OrdinalIgnoreCase) ||
            item.ResultingAction.Contains(token, StringComparison.OrdinalIgnoreCase) ||
            item.BindingDisplay.Contains(token, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    private Reply InspectDecisions(string text, FixtureRun? run)
    {
        var selector = text.Length > "/explain".Length ? text["/explain".Length..].Trim() : null;
        var explanations = ExplainDecisionsLocked(selector, run?.Id);
        if (explanations.Length == 0)
            return new(selector == null ? "No recorded decisions for this run." : $"No recorded decision matching '{selector}'.",
                run, Explanations: []);
        var formatted = string.Join(Environment.NewLine + Environment.NewLine, explanations.Select(item => item.FormatText()));
        return new(formatted, run, Explanations: explanations);
    }

    public DesktopActivityEntry[] DesktopActivities()
    {
        lock (gate) return (state.DesktopActivities ?? []).Where(item => state.Run == null || item.RunId == state.Run.Id).ToArray();
    }

    public DesktopActivityEntry AnnounceDesktopActivity(string worker, string requirement, string app, string reason,
        string authorityScope, bool playbackEnabled = false)
    {
        if (string.IsNullOrWhiteSpace(worker) || string.IsNullOrWhiteSpace(requirement) ||
            string.IsNullOrWhiteSpace(app) || string.IsNullOrWhiteSpace(reason) || string.IsNullOrWhiteSpace(authorityScope))
            throw new ArgumentException("Desktop activity requires worker, requirement, app, reason, and authority scope.");
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No active run.");
            var entry = new DesktopActivityEntry(
                Guid.NewGuid(), run.Id, worker.Trim(), requirement.Trim(), app.Trim(), reason.Trim(),
                Phase: "announced", ControlOwner: "run", AuthorityScope: authorityScope.Trim(),
                PlaybackEnabled: playbackEnabled, AnnouncedAt: DateTimeOffset.UtcNow);
            run = Append(run, "Desktop activity announced",
                $"{entry.Worker} · {entry.Requirement} · app {entry.App} · reason {entry.Reason} · owner {entry.ControlOwner} · scope {entry.AuthorityScope}",
                entry.Worker);
            Save(state with { Run = run, DesktopActivities = [.. state.DesktopActivities ?? [], entry] });
            return entry;
        }
    }

    public DesktopActivityEntry BeginDesktopFeatureTesting(Guid activityId, OwnedProcessIdentity ownedProcess)
    {
        lock (gate)
        {
            var (items, index, run) = LocateDesktopActivityLocked(activityId);
            var updated = items[index] with { Phase = "feature-testing", OwnedProcess = ownedProcess };
            items[index] = updated;
            run = Append(run, "Desktop activity testing",
                $"{updated.Worker} · phase feature-testing · app {updated.App} · pid {ownedProcess.ProcessId} · owner {updated.ControlOwner}",
                updated.Worker);
            Save(state with { Run = run, DesktopActivities = items });
            return updated;
        }
    }

    public DesktopActivityEntry SetDesktopActivityOwner(Guid activityId, string owner)
    {
        if (owner is not ("run" or "user" or "screen-lock"))
            throw new ArgumentException("Control owner must be run, user, or screen-lock.", nameof(owner));
        lock (gate)
        {
            var (items, index, run) = LocateDesktopActivityLocked(activityId);
            var updated = items[index] with { ControlOwner = owner };
            items[index] = updated;
            run = Append(run, "Desktop activity control",
                $"{updated.Worker} · app {updated.App} · control owner -> {owner}", updated.Worker);
            Save(state with { Run = run, DesktopActivities = items });
            return updated;
        }
    }

    public Artifact RecordDesktopPlayback(Guid activityId, string rawTranscript)
    {
        lock (gate)
        {
            var (items, index, _) = LocateDesktopActivityLocked(activityId);
            if (!items[index].PlaybackEnabled)
                throw new InvalidOperationException("Optional desktop playback is not enabled for this activity.");
            var redacted = OwnedProcessGuard.RedactPlayback(rawTranscript);
            var artifact = SaveArtifact($"desktop-playback-{items[index].App}.txt", redacted,
                "Redacted desktop activity playback (credentials and host paths masked).");
            items = (state.DesktopActivities ?? []).ToArray();
            index = Array.FindIndex(items, item => item.Id == activityId);
            items[index] = items[index] with { RedactedPlaybackArtifactId = artifact.Id };
            Save(state with { DesktopActivities = items });
            return artifact;
        }
    }

    public DesktopActivityEntry CompleteDesktopActivityCleanup(Guid activityId, string cleanupOutcome, bool interrupted = false)
    {
        lock (gate)
        {
            var (items, index, run) = LocateDesktopActivityLocked(activityId);
            var phase = interrupted ? "cleanup-interrupted" : "cleanup";
            var updated = items[index] with
            {
                Phase = "closed",
                CleanupOutcome = $"{phase}: {cleanupOutcome}",
                ClosedAt = DateTimeOffset.UtcNow
            };
            items[index] = updated;
            run = Append(run, "Desktop activity cleanup",
                $"{updated.Worker} · {updated.CleanupOutcome}", updated.Worker);
            Save(state with { Run = run, DesktopActivities = items });
            return updated;
        }
    }

    private (DesktopActivityEntry[] Items, int Index, FixtureRun Run) LocateDesktopActivityLocked(Guid activityId)
    {
        var run = state.Run ?? throw new InvalidOperationException("No active run.");
        var items = (state.DesktopActivities ?? []).ToArray();
        var index = Array.FindIndex(items, item => item.Id == activityId && item.RunId == run.Id);
        if (index < 0) throw new InvalidOperationException("Unknown desktop activity.");
        return (items, index, run);
    }

    private Reply InspectDesktopActivity(FixtureRun? run)
    {
        var items = (state.DesktopActivities ?? []).Where(item => run == null || item.RunId == run.Id).ToArray();
        if (items.Length == 0)
            return new("No visible desktop activity recorded.", run, DesktopActivities: []);
        var lines = items.Select(item =>
            $"{item.Worker} · {item.Phase} · app {item.App} · req {item.Requirement} · reason {item.Reason} · " +
            $"owner {item.ControlOwner} · scope {item.AuthorityScope}" +
            (item.OwnedProcess is { } proc ? $" · pid {proc.ProcessId} ({proc.StartedAtUtc:O})" : "") +
            (item.CleanupOutcome == null ? "" : $" · {item.CleanupOutcome}"));
        return new(string.Join(Environment.NewLine, lines), run, DesktopActivities: items);
    }

    public ComparisonReport[] Comparisons()
    {
        lock (gate) return (state.Comparisons ?? []).ToArray();
    }

    public void RecordComparison(ComparisonReport report)
    {
        lock (gate)
        {
            var run = state.Run == null
                ? null
                : Append(state.Run, "Model comparison recorded",
                    $"{report.Spec.Name} · {report.Trials.Length} trials · leader {report.Leader}");
            Save(state with { Run = run, Comparisons = [.. state.Comparisons ?? [], report] });
        }
    }

    private Reply CompareCommand(Guid commandId, string text, FixtureRun? run)
    {
        if (text == "/compare")
        {
            var latest = (state.Comparisons ?? []).LastOrDefault();
            return latest == null
                ? new("No model comparison recorded. A live comparison is unavailable.", run)
                : FormatSimulatedComparison(latest, run);
        }

        return new("A live comparison is unavailable. This command does not run fixture simulations.", run);
    }

    private Reply CompareFixtureCommand(Guid commandId, string text, FixtureRun? run)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("HARNESS_FIXTURE_COMPARE"), "1", StringComparison.Ordinal))
            return new("SIMULATED fixture-only comparison is disabled; set HARNESS_FIXTURE_COMPARE=1 to enable this test path.", run);
        return RunFixtureComparison(commandId, text, run);
    }

    private static ComparisonReport MarkComparisonSimulated(ComparisonReport report)
    {
        const string prefix = "SIMULATED fixture-only";
        var name = report.Spec.Name.StartsWith(prefix, StringComparison.Ordinal)
            ? report.Spec.Name
            : $"{prefix} · {report.Spec.Name}";
        return report with { Spec = report.Spec with { Name = name } };
    }

    private static Reply FormatSimulatedComparison(ComparisonReport report, FixtureRun? run)
    {
        var simulated = MarkComparisonSimulated(report);
        return new($"{SimulatedComparisonMarker}{Environment.NewLine}{simulated.FormatText()}", run,
            Comparison: simulated);
    }

    private Reply RunFixtureComparison(Guid commandId, string text, FixtureRun? run)
    {

        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 3 or > 5)
            return new("Use /compare-fixture <connectionA>/<modelA> <connectionB>/<modelB> [trials] [token-cap].", run);

        var available = Routes();
        var routeA = available.FirstOrDefault(r => $"{r.ConnectionId}/{r.ModelId}" == parts[1]);
        var routeB = available.FirstOrDefault(r => $"{r.ConnectionId}/{r.ModelId}" == parts[2]);
        if (routeA == null || routeB == null || routeA == routeB)
            return new("Choose two distinct configured model routes from /models for /compare-fixture.", run);

        var trialsPerRoute = 2;
        if (parts.Length >= 4 && (!int.TryParse(parts[3], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out trialsPerRoute) || trialsPerRoute is < 1 or > 10))
            return new("Trials per route must be an integer from 1 through 10.", run);

        long tokenCap = 4000;
        if (parts.Length == 5 && (!long.TryParse(parts[4], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out tokenCap) || tokenCap < 100))
            return new("Token cap must be an integer >= 100.", run);

        var project = state.Project;
        if (project == null)
            return new("Select a Git project first before running /compare-fixture.", run);

        var spec = new ComparisonSpec(
            Name: $"compare-{routeA.ConnectionId}-vs-{routeB.ConnectionId}",
            VariableUnderTest: "worker",
            BaselineCommit: project.BaseCommit,
            FixturePath: project.Root,
            AcceptanceCheck: "fixture worktree verification",
            CandidateRoutes: [routeA, routeB],
            TrialsPerRoute: trialsPerRoute,
            TotalTokenBudgetCap: tokenCap);

        var scratch = Path.Combine(Path.GetTempPath(), "hcmp-" + commandId.ToString("N")[..8]);
        ComparisonReport report;
        try
        {
            report = MarkComparisonSimulated(ModelComparisonRunner.Run(spec, scratch, reserveTokensPerTrial: 500,
                (route, trialIndex, worktree) =>
            {
                var price = CurrentPrice(route);
                var hasFixture = File.Exists(Path.Combine(worktree, "people.csv")) || Directory.Exists(worktree);
                var accepted = hasFixture && !(route == routeB && trialIndex == 2);
                var tokens = 500L;
                decimal? cost = price == null ? null : (price.InputPerMillion + price.OutputPerMillion) * 0.00025m;
                var provenance = price == null ? "unknown" : "configured-price";
                return new ModelComparisonRunner.TrialOutcome(
                    Accepted: accepted,
                    ElapsedMs: route == routeA ? 120 : 95,
                    Retries: accepted ? 0 : 1,
                    HumanInterventions: 0,
                    TokensUsed: tokens,
                    Cost: cost,
                    Currency: price?.Currency ?? "USD",
                    PricingProvenance: provenance,
                    FailureReason: accepted ? null : "simulated trial rejection");
            }));
        }
        finally
        {
            try { if (Directory.Exists(scratch)) Directory.Delete(scratch, recursive: true); } catch { }
        }

        var updatedRun = run == null
            ? null
            : Append(run, "Model comparison recorded", $"{report.Spec.Name} · {report.Trials.Length} trials · leader {report.Leader}");
        var reply = new Reply($"{SimulatedComparisonMarker}{Environment.NewLine}{report.FormatText()}", updatedRun,
            Comparison: report);
        Save(state with
        {
            Run = updatedRun,
            Comparisons = [.. state.Comparisons ?? [], report],
            Receipts = new(state.Receipts) { [commandId] = reply }
        });
        return reply;
    }

    /// <summary>Executes one command on behalf of a client; the command receipt makes retries idempotent.</summary>
    public Reply ExecuteForClient(string token, Command command)
    {
        lock (gate)
        {
            ClientForToken(token);
            return Execute(command);
        }
    }

    /// <summary>Replaces the large tool catalog; turns still offer only the definitions they discover.</summary>
    public void SetToolCatalog(IReadOnlyList<ToolCatalogEntry> entries)
    {
        lock (gate)
        {
            var list = entries.ToArray();
            if (list.Any(entry => !ModelToolProtocol.IsValidName(entry.Name) ||
                    string.IsNullOrWhiteSpace(entry.Description) || string.IsNullOrWhiteSpace(entry.Category)) ||
                list.Select(entry => entry.Name).Distinct(StringComparer.Ordinal).Count() != list.Length ||
                list.Any(entry => !IsBoundedSchema(entry.SchemaJson)))
                throw new ArgumentException(
                    "Catalog tools need unique valid names, descriptions, categories, and bounded JSON schema objects.",
                    nameof(entries));
            Save(state with { ToolCatalog = list });
        }
    }

    public ToolCatalogEntry[] ToolCatalog()
    {
        lock (gate) return (state.ToolCatalog ?? []).ToArray();
    }

    public BackgroundJob[] BackgroundJobs()
    {
        lock (gate) return (state.BackgroundJobs ?? []).ToArray();
    }

    /// <summary>On-demand discovery: resolves exactly the requested catalog entries into bounded tool definitions.</summary>
    public ModelToolDefinition[] SelectCatalogTools(IReadOnlyList<string> names)
    {
        lock (gate)
        {
            var catalog = state.ToolCatalog ?? [];
            var definitions = new List<ModelToolDefinition>(names.Count);
            foreach (var name in names)
            {
                var entry = catalog.FirstOrDefault(item => item.Name == name) ??
                    throw new InvalidOperationException(
                        $"Unknown catalog tool '{name}'. Discover tools from the catalog before offering them to a turn.");
                using var document = JsonDocument.Parse(entry.SchemaJson);
                definitions.Add(new ModelToolDefinition(entry.Name, entry.Description, document.RootElement.Clone()));
            }
            _ = ModelToolProtocol.DefinitionBytes(definitions);
            return [.. definitions];
        }
    }

    private static bool IsBoundedSchema(string schemaJson)
    {
        try
        {
            using var document = JsonDocument.Parse(schemaJson, new JsonDocumentOptions { MaxDepth = 32 });
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                Encoding.UTF8.GetByteCount(schemaJson) <= ModelToolProtocol.MaximumDefinitionBytes;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>Starts one background check; its completion is recorded once and links its output.</summary>
    public BackgroundJob StartBackgroundJob(string name)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var job = new BackgroundJob(Guid.NewGuid(), run.Id, name, "running", DateTimeOffset.UtcNow);
            Save(state with
            {
                BackgroundJobs = [.. (state.BackgroundJobs ?? []), job],
                Run = Append(run, "Background job started", $"{name} · {job.Id:D}")
            });
            return job;
        }
    }

    /// <summary>Completes one background job with linked output; an identical completion replays once, never twice.</summary>
    public BackgroundJob CompleteBackgroundJob(Guid jobId, string output)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var jobs = (state.BackgroundJobs ?? []).ToArray();
            var index = Array.FindIndex(jobs, job => job.Id == jobId && job.RunId == run.Id);
            if (index < 0) throw new InvalidOperationException("Unknown background job.");
            var job = jobs[index];
            var outputHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(output)));
            if (job.Status == "completed")
            {
                if (job.OutputSha256 == outputHash) return job;
                throw new InvalidOperationException("The background job already completed with different output.");
            }
            var bytes = System.Text.Encoding.UTF8.GetBytes(output);
            var outputPath = path + ".job-" + jobId.ToString("N");
            File.WriteAllBytes(outputPath, bytes);
            jobs[index] = job with
            {
                Status = "completed",
                CompletedAt = DateTimeOffset.UtcNow,
                OutputPath = outputPath,
                OutputBytes = bytes.Length,
                OutputSha256 = outputHash
            };
            Save(state with
            {
                BackgroundJobs = jobs,
                Run = Append(run, "Background job completed", $"{job.Name} ({bytes.Length} bytes)")
            });
            return jobs[index];
        }
    }

    /// <summary>Arms opt-in telemetry export.</summary>
    public void SetTelemetryOptIn(bool optIn)
    {
        lock (gate)
        {
            if (state.TelemetryOptIn == optIn) return;
            Save(state with
            {
                TelemetryOptIn = optIn,
                Run = state.Run == null ? null :
                    Append(state.Run, "Telemetry opt-in", optIn ? "enabled" : "disabled")
            });
        }
    }

    /// <summary>The durable per-step call identifier for one tool script step.</summary>
    public static string ToolScriptCallId(Guid scriptId, int stepIndex) => $"script-{scriptId:N}-{stepIndex}";

    /// <summary>Starts a bounded tool script; its steps then stage, get approved or denied, and dispatch
    /// through the same extension-tool boundaries as individual calls.</summary>
    public ToolScriptRun StartToolScript(string name, IReadOnlyList<ToolScriptStep> steps)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A tool script needs a name.", nameof(name));
        if (steps.Count is < 1 or > ModelToolProtocol.MaximumCalls)
            throw new ArgumentException($"A tool script carries 1 through {ModelToolProtocol.MaximumCalls} steps.", nameof(steps));
        foreach (var step in steps)
        {
            if (!ModelToolProtocol.IsValidName(step.ToolName))
                throw new ArgumentException("Every script step names a valid registered tool.", nameof(steps));
            try
            {
                using var arguments = JsonDocument.Parse(step.ArgumentsJson, new JsonDocumentOptions { MaxDepth = 32 });
                if (arguments.RootElement.ValueKind != JsonValueKind.Object)
                    throw new ArgumentException($"Script step '{step.ToolName}' arguments must be a JSON object.", nameof(steps));
            }
            catch (JsonException)
            {
                throw new ArgumentException($"Script step '{step.ToolName}' arguments are not valid JSON.", nameof(steps));
            }
            if (Encoding.UTF8.GetByteCount(step.ArgumentsJson) > ModelToolProtocol.MaximumArgumentBytes)
                throw new ArgumentException($"Script step '{step.ToolName}' arguments exceed the argument limit.", nameof(steps));
        }
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (run.Steps >= 20 || run.Lifecycle is not (RunLifecycle.Running or RunLifecycle.Paused))
                throw new InvalidOperationException("Tool scripts require an active run.");
            var script = new ToolScriptRun(Guid.NewGuid(), run.Id, name.Trim(), "running", [.. steps], 0, DateTimeOffset.UtcNow);
            Save(state with
            {
                ToolScripts = [.. (state.ToolScripts ?? []), script],
                Run = Append(run, "Tool script started", $"{script.Name} · {script.Steps.Length} steps")
            });
            return script;
        }
    }

    /// <summary>Stages the script's next step as a pending extension tool intent through the same durable
    /// enabled/pinned/schema boundaries as model-intent staging. A replayed step must match its record.</summary>
    public ToolAction StageToolScriptStep(Guid scriptId, ExtensionToolIntentBinding binding)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var scripts = (state.ToolScripts ?? []).ToArray();
            var scriptIndex = Array.FindIndex(scripts, item => item.Id == scriptId && item.RunId == run.Id);
            if (scriptIndex < 0) throw new InvalidOperationException("Unknown tool script.");
            var script = scripts[scriptIndex];
            if (script.Status != "running")
                throw new InvalidOperationException($"The tool script is {script.Status}; only a running script stages steps.");
            var stepIndex = script.CompletedSteps;
            if (stepIndex >= script.Steps.Length || script.Steps[stepIndex].ToolName != binding.ToolName ||
                script.Steps[stepIndex].ArgumentsJson != binding.Call.ArgumentsJson)
                throw new InvalidOperationException("A staged script step does not match the script's next step.");
            ModelToolProtocol.ValidateCalls([binding.Call]);
            if (binding.Call.Id != ToolScriptCallId(scriptId, stepIndex))
                throw new InvalidOperationException("A staged script step does not carry its durable call identifier.");
            var record = (state.Extensions ?? []).SingleOrDefault(item => item.Manifest.Id == binding.ExtensionId)
                ?? throw new InvalidOperationException($"Tool extension '{binding.ExtensionId}' is not registered.");
            if (record is not { Enabled: true } || record.Manifest.Version != binding.ExtensionVersion)
                throw new InvalidOperationException($"Tool extension '{binding.ExtensionId}' is disabled or changed version.");
            var pins = PinnedExtensions(run.Id);
            if (!pins.TryGetValue(binding.ExtensionId, out var pinned) ||
                pinned != Version.Parse(binding.ExtensionVersion))
                throw new InvalidOperationException($"Tool extension '{binding.ExtensionId}' was not pinned to this run version.");
            var contribution = record.Manifest.Contributions.SingleOrDefault(item =>
                item.Id == binding.ContributionId && item.Kind == ExtensionContributionKind.Tool && item.ToolName == binding.ToolName);
            if (contribution == null)
                throw new InvalidOperationException($"Tool '{binding.ToolName}' is not owned by the registered contribution.");
            var actions = (state.Actions ?? []).ToArray();
            var callId = ToolScriptCallId(scriptId, stepIndex);
            var existing = actions.SingleOrDefault(item => item.AttemptId == scriptId && item.ToolCallId == callId);
            if (existing != null)
            {
                if (existing.Target != $"script:{scriptId:D}" || existing.ExtensionId != binding.ExtensionId ||
                    existing.ExtensionVersion != binding.ExtensionVersion || existing.ContributionId != binding.ContributionId ||
                    existing.ToolName != binding.ToolName || existing.ArgumentsJson != binding.Call.ArgumentsJson)
                    throw new InvalidDataException("A replayed script step changed its registered target or arguments.");
                return existing;
            }
            var action = new ToolAction(Guid.NewGuid(), run.Id, $"script:{scriptId:D}", 0, scriptId,
                $"script step {stepIndex + 1} ({binding.ToolName})", "", Approval: ApprovalDecision.Pending,
                ExtensionId: binding.ExtensionId, ExtensionVersion: binding.ExtensionVersion,
                ContributionId: binding.ContributionId, ToolCallId: callId,
                ToolName: binding.ToolName, ArgumentsJson: binding.Call.ArgumentsJson);
            Save(state with
            {
                Actions = [.. actions, action],
                Run = Append(run, "Script tool intent", $"{binding.ToolName} · step {stepIndex + 1}",
                    $"script:{scriptId:D}", actionId: action.Id)
            });
            return action;
        }
    }

    /// <summary>Advances a script one completed step; completing the last step records completion once.</summary>
    public ToolScriptRun AdvanceToolScript(Guid scriptId)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var scripts = (state.ToolScripts ?? []).ToArray();
            var index = Array.FindIndex(scripts, item => item.Id == scriptId && item.RunId == run.Id);
            if (index < 0) throw new InvalidOperationException("Unknown tool script.");
            var script = scripts[index];
            if (script.Status != "running") return script;
            var stepAction = (state.Actions ?? []).SingleOrDefault(item => item.AttemptId == scriptId &&
                item.ToolCallId == ToolScriptCallId(scriptId, script.CompletedSteps));
            if (stepAction == null || (stepAction.ToolResultJson == null && stepAction.ToolError == null))
                throw new InvalidOperationException("The script's next step has no recorded result yet.");
            scripts[index] = script with { CompletedSteps = script.CompletedSteps + 1 };
            if (scripts[index].CompletedSteps == scripts[index].Steps.Length)
            {
                scripts[index] = scripts[index] with { Status = "completed", FinishedAt = DateTimeOffset.UtcNow };
                Save(state with
                {
                    ToolScripts = scripts,
                    Run = Append(run, "Tool script completed", $"{script.Name} · {script.Steps.Length} steps")
                });
            }
            else
            {
                Save(state with { ToolScripts = scripts });
            }
            return scripts[index];
        }
    }

    /// <summary>Ends a running script as refused or cancelled; its terminal state records once and replays.</summary>
    public ToolScriptRun FinishToolScript(Guid scriptId, string status, string detail)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var scripts = (state.ToolScripts ?? []).ToArray();
            var index = Array.FindIndex(scripts, item => item.Id == scriptId && item.RunId == run.Id);
            if (index < 0) throw new InvalidOperationException("Unknown tool script.");
            var script = scripts[index];
            if (script.Status != "running") return script;
            scripts[index] = script with { Status = status, FinishedAt = DateTimeOffset.UtcNow, Detail = detail };
            Save(state with
            {
                ToolScripts = scripts,
                Run = Append(run, status == "refused" ? "Tool script refused" : "Tool script cancelled",
                    $"{script.Name} · {detail}", $"script:{scriptId:D}")
            });
            return scripts[index];
        }
    }

    public ToolScriptRun[] ToolScripts()
    {
        lock (gate) return (state.ToolScripts ?? []).ToArray();
    }

    /// <summary>Exports opt-in redacted telemetry: counts only, never event or model text.</summary>
    public TelemetryExport ExportTelemetry(string directory)
    {
        lock (gate)
        {
            if (!state.TelemetryOptIn)
                throw new InvalidOperationException("Telemetry export is opt-in; enable it first.");
            var summary = new
            {
                protocol = FixtureProtocol.ClientProtocol,
                events = state.Run?.Events.Length ?? 0,
                attempts = (state.Attempts ?? []).Length,
                actions = (state.Actions ?? []).Length,
                comments = (state.Comments ?? []).Length,
                verdicts = (state.Verdicts ?? []).Length,
                completedJobs = (state.BackgroundJobs ?? []).Count(job => job.Status == "completed")
            };
            var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(summary));
            Directory.CreateDirectory(directory);
            var exportPath = Path.Combine(directory, $"telemetry-{Guid.NewGuid():N}.json");
            File.WriteAllBytes(exportPath, bytes);
            return new TelemetryExport(exportPath, bytes.Length, summary.events, summary.attempts,
                summary.actions, summary.comments, summary.verdicts, summary.completedJobs);
        }
    }

    /// <summary>
    /// A file action is unresolved until its verified effect; an extension tool intent is unresolved while
    /// pending, or approved without a recorded result or error. A denied intent never blocks.
    /// </summary>
    internal static bool UnresolvedToolAction(ToolAction action) =>
        action.ToolCallId == null ? action.VerifiedSha256 == null
        : action.Approval == ApprovalDecision.Pending ||
          (action.Approval == ApprovalDecision.Allowed && !ResolvedToolOutcome(action));

    private static bool ResolvedToolOutcome(ToolAction action) => action.ToolResultJson != null || action.ToolError != null;

    public Guid BeginAttempt(Guid operationId, ModelRoute route, string role, string? taskId, string? purpose = null)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No active coding run.");
            var attempt = new ModelAttempt(Guid.NewGuid(), operationId, run.Id, role, taskId, route,
                DateTimeOffset.UtcNow, ReservedTokens: ReserveTokens(), RequestedRoute: route,
                PriceRevision: CurrentPrice(route), Purpose: purpose ??
                    (taskId == null ? role : $"{role} task {taskId}"), ProjectRoot: run.Project?.Root);
            Save(state with { Attempts = [.. state.Attempts ?? [], attempt] });
            return attempt.Id;
        }
    }

    public void MarkNotSent(Guid id) => UpdateAttempt(id, attempt => attempt.Outcome == AttemptOutcome.Pending
        ? attempt with { Outcome = AttemptOutcome.NotSent, FinishedAt = DateTimeOffset.UtcNow }
        : throw new InvalidOperationException("Only a pending request can be marked unsent."));

    public void RecoverInterruptedProviderDispatch()
    {
        lock (gate)
        {
            var providersConfigured = state.Run is { RunProviders: { Length: > 0 } };
            if (state.Run is not { Steps: < 20 } run) return;
            var attempts = (state.Attempts ?? []).ToArray();
            for (var index = 0; index < attempts.Length; index++)
            {
                var attempt = attempts[index];
                if (attempt.RunId != run.Id || attempt.Outcome is not (AttemptOutcome.Invoked or AttemptOutcome.Unknown))
                    continue;
                // Provider runs reconcile every uncertain dispatch; fixture-only coding runs reconcile the
                // judge's read-only review dispatch, whose verdict cannot resume after a crash.
                if (!providersConfigured && attempt.BindingTarget != "judge") continue;
                attempts[index] = attempt with { Outcome = AttemptOutcome.Unknown };
                run = Append(run, "Provider reconciliation required",
                    $"Attempt {attempt.Id:D} has no confirmed result.", attempt.BindingTarget);
            }

            if (run == state.Run) return;
            Save(state with { Run = run with { Steps = 20, Lifecycle = RunLifecycle.Rejected }, Attempts = attempts });
        }
    }

    public void MarkInvoked(Guid id, DateTimeOffset? invokedAt = null) => UpdateAttempt(id, attempt =>
        attempt.Outcome == AttemptOutcome.Pending
            ? attempt with { Outcome = AttemptOutcome.Invoked, InvokedAt = invokedAt ?? DateTimeOffset.UtcNow }
            : attempt);

    public void RecordStreamUsage(Guid id, ModelUsageEvent usageEvent)
    {
        if (string.IsNullOrWhiteSpace(usageEvent.EventId) || usageEvent.EventId.Length > 256 ||
            !IsValidTokenUsage(usageEvent.Usage))
            throw new ArgumentException("Invalid streaming usage event.", nameof(usageEvent));

        UpdateAttempt(id, attempt =>
        {
            var events = attempt.StreamUsageEvents ?? [];
            var existing = events.FirstOrDefault(item => item.EventId == usageEvent.EventId);
            if (existing != null)
            {
                if (existing.Usage != usageEvent.Usage || existing.IsFinal != usageEvent.IsFinal)
                    throw new InvalidDataException("A replayed streaming usage event changed its payload.");
                return attempt;
            }
            if (attempt.Outcome != AttemptOutcome.Invoked)
                throw new InvalidOperationException("Streaming usage can only be added to an invoked attempt.");
            if (events.Length >= 1000)
                throw new InvalidDataException("Streaming usage event limit exceeded.");
            return attempt with { StreamUsageEvents = [.. events, usageEvent], Tokens = usageEvent.Usage };
        });
    }

    public void FinishAttempt(Guid id, AttemptOutcome outcome, ModelTurn? result = null, DateTimeOffset? observedAt = null)
    {
        if (outcome is AttemptOutcome.Pending or AttemptOutcome.Invoked or AttemptOutcome.NotSent ||
            (outcome == AttemptOutcome.Succeeded) != (result != null))
            throw new ArgumentException("Expected a terminal observation.", nameof(outcome));
        if (!IsValidTokenUsage(result?.Usage))
            throw new ArgumentException("Invalid token observation.", nameof(result));
        if (result?.TimeToFirstToken is { Ticks: < 0 })
            throw new ArgumentException("Invalid first-token latency.", nameof(result));
        if (result?.ProviderReportedCost is { } charge &&
            (charge.Amount.Amount < 0 || !ValidCurrency(charge.Amount.Currency) || string.IsNullOrWhiteSpace(charge.Source)))
            throw new ArgumentException("Invalid provider-reported charge.", nameof(result));
        try { ModelToolProtocol.ValidateCalls(result?.ToolCalls); }
        catch (InvalidDataException error) { throw new ArgumentException("Invalid function-call observation.", nameof(result), error); }

        UpdateAttempt(id, attempt =>
        {
            var incomingTokens = result?.Usage ?? attempt.Tokens;
            var finalStreamUsage = attempt.StreamUsageEvents?.LastOrDefault(item => item.IsFinal);
            if (result?.Usage is { } returnedUsage && finalStreamUsage != null && finalStreamUsage.Usage != returnedUsage)
                throw new InvalidDataException("Provider final usage did not match its streamed usage event.");
            var incomingCharge = result?.ProviderReportedCost;
            var previousCharge = attempt.ProviderCharges?.LastOrDefault();
            var sameCharge = incomingCharge == null || previousCharge is { } observed &&
                observed.Amount == incomingCharge.Amount && observed.Source == incomingCharge.Source;
            var incomingToolCalls = result?.ToolCalls ?? attempt.ToolCalls;
            var sameToolCalls = (attempt.ToolCalls ?? []).SequenceEqual(incomingToolCalls ?? []);
            if (attempt.Outcome == outcome && attempt.RequestId == (result?.RequestId ?? attempt.RequestId) && attempt.Tokens == incomingTokens &&
                attempt.ResolvedModel == (result?.ResolvedModel ?? attempt.ResolvedModel) &&
                attempt.TimeToFirstToken == (result?.TimeToFirstToken ?? attempt.TimeToFirstToken) && sameCharge && sameToolCalls)
                return attempt;
            if (attempt.Outcome is not (AttemptOutcome.Invoked or AttemptOutcome.Unknown))
                throw new InvalidOperationException("Cannot replace a finalized or unsent attempt.");
            var charges = incomingCharge == null || sameCharge ? attempt.ProviderCharges ?? [] :
                [.. attempt.ProviderCharges ?? [], incomingCharge];
            return attempt with
            {
                Outcome = outcome, RequestId = result?.RequestId ?? attempt.RequestId, Tokens = incomingTokens,
                ResolvedModel = result?.ResolvedModel ?? attempt.ResolvedModel,
                ToolCalls = incomingToolCalls,
                TimeToFirstToken = result?.TimeToFirstToken ?? attempt.TimeToFirstToken,
                FinishedAt = observedAt ?? DateTimeOffset.UtcNow,
                EstimatedCost = EstimateCost(attempt.PriceRevision, incomingTokens), ProviderCharges = charges
            };
        });
    }

    private static bool IsValidTokenUsage(TokenUsage? usage)
    {
        if (usage == null) return true;
        if (usage.Input is < 0 || usage.Output is < 0 || usage.ProviderTotal is < 0 ||
            usage.CacheHitsIncludedInInput is < 0 || usage.CacheMissesIncludedInInput is < 0 ||
            usage.ReasoningIncludedInOutput is < 0 || string.IsNullOrWhiteSpace(usage.Source))
            return false;
        if (usage.Input is { } input &&
            ((usage.CacheHitsIncludedInInput is { } hits && hits > input) ||
                (usage.CacheMissesIncludedInInput is { } misses && misses > input) ||
                (usage.CacheHitsIncludedInInput ?? 0) + (usage.CacheMissesIncludedInInput ?? 0) > input))
            return false;
        return usage.Output is not { } output || usage.ReasoningIncludedInOutput is not { } reasoning || reasoning <= output;
    }

    private void UpdateAttempt(Guid id, Func<ModelAttempt, ModelAttempt> update)
    {
        lock (gate)
        {
            var attempts = (state.Attempts ?? []).ToArray();
            var index = Array.FindIndex(attempts, attempt => attempt.Id == id);
            if (index < 0) throw new InvalidOperationException("Unknown attempt.");
            var previous = attempts[index];
            if (previous.BindingTarget is { } target &&
                (previous.RunId != state.Run?.Id ||
                    state.Bindings?.GetValueOrDefault(target)?.Generation != previous.BindingGeneration))
                throw new InvalidOperationException("Stale model turn.");
            var next = update(previous);
            if (next == attempts[index]) return;
            attempts[index] = next;
            Save(state with { Attempts = attempts });
        }
    }

    private static bool TryParseProjectCheck(string command, out ProjectCheck? check)
    {
        check = null;
        var source = command["/execute-plan".Length..].Trim();
        if (source.Length == 0) return false;
        var values = new List<string>();
        var token = new System.Text.StringBuilder();
        var quoted = false;
        var started = false;
        foreach (var character in source)
        {
            if (character == '"')
            {
                quoted = !quoted;
                started = true;
            }
            else if (char.IsWhiteSpace(character) && !quoted)
            {
                if (started)
                {
                    values.Add(token.ToString());
                    token.Clear();
                    started = false;
                }
            }
            else
            {
                token.Append(character);
                started = true;
            }
        }
        if (quoted) return false;
        if (started) values.Add(token.ToString());
        if (values.Count >= 3 && values[0] == "--sandbox" &&
            DockerSandboxBackend.ValidImageReference(values[1]) &&
            !string.IsNullOrWhiteSpace(values[2]) && !values[2].Any(char.IsControl))
        {
            check = new(values[2], values.Skip(3).ToArray(), values[1]);
            return true;
        }
        if (values.Count == 0 || values[0].Contains('"') || !Path.IsPathFullyQualified(values[0]) ||
            !string.Equals(Path.GetExtension(values[0]), ".exe", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(values[0])) return false;
        check = new(values[0], values.Skip(1).ToArray());
        return true;
    }

    public void Advance()
    {
        lock (gate)
        {
            if (state.Run is not { Steps: < 20, Lifecycle: RunLifecycle.Running, ProjectCsv: false, TextEdit: null, ProjectPlanning: false } run) return;
            run = run with { Steps = run.Steps + 1, Lifecycle = run.Steps == 19 ? RunLifecycle.Completed : RunLifecycle.Running };
            Save(state with { Run = Append(run, "Checkpoint", $"{run.Steps}/20") });
        }
    }

    private static FixtureRun Append(FixtureRun run, string kind, string text,
        string? target = null, Guid? messageId = null, string? requestId = null, Guid? actionId = null,
        DateTimeOffset? recordedAt = null) =>
        run with { Events = [.. run.Events, new(run.Events.Length + 1, kind, text, target, messageId, requestId, actionId,
            recordedAt ?? DateTimeOffset.UtcNow)] };

    private void Save(State next)
    {
        var temporary = path + ".next";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, next);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
        state = next;
    }
}

public sealed class RunCancelledException : OperationCanceledException { }
public sealed class ToolApprovalDeniedException : InvalidOperationException { }
public sealed class TokenBudgetExceededException : InvalidOperationException { }
