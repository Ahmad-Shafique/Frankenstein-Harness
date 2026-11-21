using System.Text.Json;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed class FixtureJournal
{
    public sealed record State(FixtureRun? Run, Dictionary<Guid, Reply> Receipts, ModelAttempt[]? Attempts = null,
        Dictionary<string, ModelBinding>? Bindings = null, ToolAction[]? Actions = null, PlannedTask[]? Plan = null, VerifiedIntegration? FinalIntegration = null, bool FinalPublished = false, TokenBudget? TokenBudget = null, int WorkerLimit = 2, ProjectContext? Project = null,
        Dictionary<string, ProjectModelProfile>? Profiles = null, ProviderConnection[]? Providers = null,
        ProviderCatalogStatus[]? ProviderCatalogs = null, VerifiedIntegration? FormatIntegration = null, bool FormatPublished = false, TaskPublication[]? TaskPublications = null, WorkerCandidate[]? WorkerCandidates = null,
        ProjectModelProfile? ApplicationProfile = null);

    public sealed record WorkerCandidate(string Task, string Base, string Commit, string Worktree);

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
            if (candidates.Any(entry => entry.Task == candidate.Task))
                throw new InvalidOperationException("Worker candidate already recorded.");
            Save(state with
            {
                WorkerCandidates = [.. candidates, candidate],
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
    private ModelRoute[] fixtureRoutes = [];
    private ModelRoute[] runProviderRoutes = [];
    private ModelRoute[] Routes() => [.. fixtureRoutes,
        .. (state.ProviderCatalogs ?? []).SelectMany(entry => entry.Snapshot?.Models ?? []).Select(model => model.Route),
        .. (state.Providers ?? []).SelectMany(provider => (provider.ManualModelIds ?? []).Select(id => new ModelRoute(provider.Id, id)))];
    public FixtureJournal(string directory, bool coding = false)
    {
        this.coding = coding;
        Directory.CreateDirectory(directory);
        path = Path.Combine(directory, "fixture.json");
        state = File.Exists(path)
            ? JsonSerializer.Deserialize<State>(File.ReadAllBytes(path))
                ?? throw new InvalidDataException("Empty fixture journal.")
            : new(null, []);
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
                return new("The selected run changed. Reopen planning for the current run.", run);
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
                if (profile.Workers is { Length: > 20 } ||
                    profile.Workers?.Any(route => route == null || !routes.Contains(route)) == true ||
                    profile.Planner != null && !routes.Contains(profile.Planner) ||
                    profile.Reviewer != null && !routes.Contains(profile.Reviewer))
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
                    if (route == null || !Routes().Contains(route) ||
                        (state.Providers ?? []).FirstOrDefault(connection => connection.Id == route.ConnectionId) is not { } provider)
                        return new("Select a discovered provider as the first project worker.", run);
                    providers = [provider];
                    bounds = new(8192, 1024);
                }
                run = new FixtureRun(Guid.NewGuid(), $"Edit {edit.Path}", 0, [],
                    Project: state.Project, Models: profile, RunProviders: providers, ProviderBounds: bounds, TextEdit: edit,
                    Staffing: new(DateTimeOffset.UtcNow));
                run = Append(run, "Goal", run.Goal);
                var launch = new Reply("Project edit queued.", run, Project: state.Project);
                Save(state with
                {
                    Run = run, WorkerLimit = 2, Plan = null, FinalIntegration = null, FinalPublished = false, FormatIntegration = null, FormatPublished = false, TaskPublications = null, WorkerCandidates = null,
                    Bindings = null, TokenBudget = bounds == null ? null : new(bounds.TokenLimit, 0), Receipts = new(state.Receipts) { [command.Id] = launch }
                });
                return launch;
            }
            if (text is "/run-csv" or "/run-csv-live" || text.StartsWith("/run-csv-live ", StringComparison.Ordinal))
            {
                if (coding || activeProjectCancellation != null || run is { Steps: < 20 }) return new("Finish the active run before launching CSV.", run);
                if (state.Project == null) return new("Select a Git project and base revision first.", run);
                var profile = EffectiveProfile();
                var configured = new[] { profile?.Planner, profile?.Reviewer }.OfType<ModelRoute>()
                    .Concat(profile?.Workers ?? []);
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
                        configured.Any(route => fixtureRoutes.Contains(route) || !Routes().Contains(route)))
                        return new("Select discovered provider routes for planner, workers, and reviewer first.", run);
                    var connectionIds = configured.Select(route => route.ConnectionId).ToHashSet();
                    providers = (state.Providers ?? []).Where(provider => connectionIds.Contains(provider.Id)).ToArray();
                    if (providers.Length != connectionIds.Count)
                        return new("Provider configuration is incomplete.", run);
                }
                else if (configured.Any(route => !fixtureRoutes.Contains(route)))
                    return new("Offline CSV requires fixture model routes in the project profile.", run);
                run = new FixtureRun(Guid.NewGuid(), "Verify a CSV round trip", 0, [],
                    Project: state.Project, ProjectCsv: true, Models: profile, RunProviders: providers, ProviderBounds: bounds,
                    Staffing: new(DateTimeOffset.UtcNow));
                run = Append(run, "Goal", run.Goal);
                runProviderRoutes = [];
                var launch = new Reply(providers == null ? "Offline CSV run queued." : "Provider-backed CSV run queued.", run, Project: state.Project);
                Save(state with
                {
                    Run = run, WorkerLimit = 2, Plan = null, FinalIntegration = null, FinalPublished = false, FormatIntegration = null, FormatPublished = false, TaskPublications = null, WorkerCandidates = null,
                    Bindings = null, TokenBudget = bounds == null ? null : new(bounds.TokenLimit, 0), Receipts = new(state.Receipts) { [command.Id] = launch }
                });
                return launch;
            }
            if (text == "/profile" || text.StartsWith("/profile ", StringComparison.Ordinal))
                return ModelProfile(command.Id, text, run, application: false);
            if (text == "/app-profile" || text.StartsWith("/app-profile ", StringComparison.Ordinal))
                return ModelProfile(command.Id, text, run, application: true);
            if (text == "/help")
                return new("/goal <text>, /run-csv, /run-csv-live, /status, /workers, /deadline, /planning, /usage, /report, /budget, /models, /model, /profile, /app-profile, /providers, /provider, /pause, /resume, /cancel, /approvals, /approve <id>, /deny <id>, /help, /steer planner|task:<id> <message>. Plain text adds direction.", run);
            if (text == "/workers" || text.StartsWith("/workers ", StringComparison.Ordinal))
                return Workers(command.Id, text, run);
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
                var revision = state.FinalPublished ? state.FinalIntegration?.Candidate : null;
                var report = new RunReport(run.Id, run.Lifecycle, revision, usage);
                return new($"{run.Lifecycle}. Accepted commit {revision ?? "unavailable"}. {UsageText.Detailed(usage)}",
                    run, usage, Report: report);
            }
            if (text == "/approvals")
            {
                var pending = (state.Actions ?? []).Where(action => action.RunId == run?.Id &&
                    action.Approval == ApprovalDecision.Pending && run.Steps < 20).ToArray();
                return new(pending.Length == 0 ? "No pending approvals." : string.Join(Environment.NewLine,
                    pending.Select(action => $"{action.Id:D} {action.Target} {action.Operation} {action.WorkspacePath} SHA-256 {action.ExpectedSha256}" + (action.ProposedText == null ? "" : $"\nProposed replacement:\n{action.ProposedText}"))),
                    run, Approvals: pending);
            }
            if (text.StartsWith("/approve ", StringComparison.Ordinal) || text.StartsWith("/deny ", StringComparison.Ordinal))
                return DecideApproval(command.Id, text, run);
            if (text is "/pause" or "/resume" or "/cancel" || text.StartsWith("/cancel ", StringComparison.Ordinal))
                return ChangeLifecycle(command.Id, text, run);
            if (text == "/providers")
            {
                var summaries = (state.Providers ?? []).Select(provider =>
                {
                    if (provider.ManualModelIds is { } manual)
                        return $"{provider.Id} · DeepSeek · manual · {manual.Length} models";
                    var catalog = (state.ProviderCatalogs ?? []).FirstOrDefault(item => item.Id == provider.Id);
                    var freshness = catalog?.Failure ?? (catalog?.Snapshot == null ? "not refreshed" : "available");
                    var lastSuccess = catalog?.Snapshot is { } snapshot ? $" · last refreshed {snapshot.RefreshedAt.UtcDateTime:u}" : "";
                    return $"{provider.Id} · DeepSeek · {freshness} · {catalog?.Snapshot?.Models.Count ?? 0} models{lastSuccess}";
                }).ToArray();
                return new(summaries.Length == 0 ? "No provider connections configured." : string.Join("\n", summaries), run);
            }
            if (text == "/models" || (text.StartsWith("/models ", StringComparison.Ordinal) &&
                IsBindingTarget(text[8..])))
            {
                var models = Routes();
                return new(string.Join("\n", models.Select(route => $"{route.ConnectionId}/{route.ModelId}")), run,
                    Project: state.Project, Models: models, Profile: SelectedProfile());
            }
            if (text.StartsWith("/model ", StringComparison.Ordinal))
                return SwitchModel(command.Id, text, run);
            if (text == "/status")
                return new(run == null ? "No fixture run." : run.Lifecycle != RunLifecycle.Running ?
                    run.Lifecycle.ToString() : (coding || run.ProjectCsv || run.TextEdit != null) ? run.Events[^1].Text : $"Checkpoint {run.Steps}/20", run,
                    Usage: UsageSummary.From(UsageFor(run)), Workers: CurrentWorkers(run), Project: state.Project,
                    PlannerBinding: state.Bindings?.GetValueOrDefault("planner"), Plan: state.Plan);
            if (text.StartsWith("/steer ", StringComparison.Ordinal))
            {
                var parts = text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 3 || (parts[1] != "planner" && parts[1] is not
                    ("task:format" or "task:export" or "task:import")))
                    return new("Use /steer planner|task:<id> <message>.", run);
                return RecordDirection(command.Id, run, parts[1], parts[2]);
            }
            if (text == "/goal")
                return new(run?.Goal ?? "No active goal.", run);
            if ((coding || run is { ProjectCsv: true, Steps: < 20 }) &&
                text.StartsWith("/goal ", StringComparison.Ordinal))
            {
                if (run == null || run.Steps == 20 || state.Plan != null)
                    return new("Goal can be revised before the CSV plan is accepted.", run);
                var revised = Append(run with { Goal = text[6..].Trim() }, "Goal", text[6..].Trim());
                var revision = new Reply("Goal revised.", revised);
                Save(state with { Run = revised, Receipts = new(state.Receipts) { [command.Id] = revision } });
                return revision;
            }
            if (text.Length == 0 || (text.StartsWith('/') && !text.StartsWith("/goal ", StringComparison.Ordinal)))
                return new("Use /help for available commands.", run);

            if ((coding || activeProjectCancellation != null || run is { ProjectCsv: true, Steps: < 20 } or { TextEdit: not null, Steps: < 20 }) &&
                text.StartsWith("/goal ", StringComparison.Ordinal))
                return new("Wait for the current CSV run to settle.", run);
            if ((coding || run is { ProjectCsv: true, Steps: < 20 }) && !text.StartsWith('/'))
                return RecordDirection(command.Id, run, "planner", text);

            string kind;
            string detail;
            if (text.StartsWith("/goal ", StringComparison.Ordinal))
            {
                detail = text[6..].Trim();
                if (run is null || run.Steps == 20)
                    run = new(Guid.NewGuid(), detail, 0, [], Project: state.Project, Staffing: new(DateTimeOffset.UtcNow));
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
                ? state with { Run = run, WorkerLimit = 2, Plan = null, Receipts = receipts }
                : state with { Run = run, Receipts = receipts });
            return reply;
        }
    }

    private ModelAttempt[] UsageFor(FixtureRun? run) =>
        (state.Attempts ?? []).Where(attempt => attempt.RunId == run?.Id &&
            attempt.Outcome is not (AttemptOutcome.Pending or AttemptOutcome.NotSent)).ToArray();

    private Reply QueryUsage(string text, FixtureRun? run)
    {
        var fields = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var filters = new Dictionary<string, string>(StringComparer.Ordinal);
        const string help = "Use /usage [--by model|role|connection|task] [--role planner|worker|reviewer] [--model connection/model] [--task id].";
        for (var offset = 1; offset < fields.Length; offset += 2)
        {
            if (offset + 1 >= fields.Length || fields[offset] is not ("--by" or "--role" or "--model" or "--task") ||
                fields[offset + 1].StartsWith("--", StringComparison.Ordinal) ||
                !filters.TryAdd(fields[offset], fields[offset + 1]))
                return new(help, run);
        }
        var by = filters.GetValueOrDefault("--by");
        var role = filters.GetValueOrDefault("--role");
        var model = filters.GetValueOrDefault("--model");
        var task = filters.GetValueOrDefault("--task");
        if (by is not (null or "model" or "role" or "connection" or "task") || role is not (null or "planner" or "worker" or "reviewer"))
            return new(help, run);

        var all = UsageFor(run);
        var firstByOperation = new HashSet<Guid>();
        var retryIds = all.Where(attempt => !firstByOperation.Add(attempt.OperationId)).Select(attempt => attempt.Id).ToHashSet();
        var selected = all.Where(attempt => (role == null || attempt.Role == role) &&
            (model == null || ModelKey(attempt) == model) && (task == null || attempt.TaskId == task)).ToArray();
        var usage = UsageSummary.From(selected, retryIds);
        var groups = by == null ? [] : selected.GroupBy(attempt => by switch
            {
                "role" => attempt.Role,
                "connection" => attempt.Route.ConnectionId,
                "task" => attempt.TaskId ?? "(no task)",
                _ => ModelKey(attempt)
            })
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new UsageGroup(group.Key, UsageSummary.From(group, retryIds))).ToArray();
        var message = string.Join(Environment.NewLine, new[] { UsageText.Detailed(usage) }.Concat(
            groups.Select(group => $"{group.Key} · {UsageText.Detailed(group.Usage)}")));
        return new(message, run, usage, Breakdown: new(by, groups, role, model, task));

        static string ModelKey(ModelAttempt attempt) =>
            $"{attempt.Route.ConnectionId}/{attempt.ResolvedModel ?? attempt.Route.ModelId}";
    }

    private ProjectModelProfile? SelectedProfile() =>
        state.Project == null ? null : state.Profiles?.GetValueOrDefault(state.Project.Root.ToUpperInvariant());

    private ProjectModelProfile? EffectiveProfile()
    {
        var project = SelectedProfile();
        var application = state.ApplicationProfile;
        if (project == null) return application;
        if (application == null) return project;
        return new(project.Planner ?? application.Planner,
            project.Workers is { Length: > 0 } ? project.Workers : application.Workers,
            project.Reviewer ?? application.Reviewer);
    }

    private Reply ModelProfile(Guid id, string text, FixtureRun? run, bool application)
    {
        var project = application ? null : state.Project;
        if (!application && project == null) return new("Select a project first.", run);
        var profile = (application ? state.ApplicationProfile : SelectedProfile()) ?? new ProjectModelProfile();
        var command = application ? "/app-profile" : "/profile";
        if (text == command)
            return new(JsonSerializer.Serialize(profile), run, Project: project, Models: Routes(), Profile: profile);
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || parts[1] is not ("planner" or "workers" or "reviewer") ||
            (parts[1] != "workers" && parts.Length != 3) || parts.Length > 22)
            return new($"Use {command} planner|workers|reviewer <connection>/<model> [...].", run);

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
            _ => profile with { Reviewer = selected[0] }
        };
        return SaveModelProfile(id, project, profile, run);
    }

    private Reply SaveModelProfile(Guid id, ProjectContext? project, ProjectModelProfile profile, FixtureRun? run)
    {
        if (project == null)
        {
            var applicationReply = new Reply("Application model profile saved.", run, Profile: profile);
            Save(state with { ApplicationProfile = profile, Receipts = new(state.Receipts) { [id] = applicationReply } });
            return applicationReply;
        }
        var profiles = new Dictionary<string, ProjectModelProfile>(state.Profiles ?? [])
        {
            [project.Root.ToUpperInvariant()] = profile
        };
        var reply = new Reply("Project model profile saved.", run, Project: project, Profile: profile);
        Save(state with { Profiles = profiles, Receipts = new(state.Receipts) { [id] = reply } });
        return reply;
    }

    private Reply Workers(Guid id, string text, FixtureRun? run)
    {
        if (text == "/workers")
            return WorkerReply(run, CurrentWorkers(run));
        if (run == null || run.Steps == 20) return new("No active run.", run);
        var staffing = ExistingStaffing(run);
        if (text == "/workers auto")
            return ChangeStaffing(id, run, staffing with { Manual = false }, "Worker ownership", "Auto");
        if (!int.TryParse(text.AsSpan(9), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var limit) || limit is < 1 or > 20)
            return new("Use /workers with an integer from 1 through 20 or auto.", run);

        return ChangeStaffing(id, run, staffing with { Manual = true }, "Worker limit",
            limit.ToString(System.Globalization.CultureInfo.InvariantCulture), limit);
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
        run = Append(run with { Policy = policy }, "Planning policy", DescribePolicy(policy));
        var reply = new Reply(DescribePolicy(policy), run);
        Save(state with { Run = run, Receipts = new(state.Receipts) { [id] = reply } });
        return reply;
    }

    private static string DescribePolicy(PlanningPolicy policy) =>
        $"Planning policy {policy.Revision} · " +
        (policy.Skill is { } skill ? $"{skill.Name} · SHA-256 {skill.Sha256}" : "Built-in decomposition") +
        (policy.Instructions == null ? "" : $"\nUser instructions: {policy.Instructions}");

    private RunStaffing ExistingStaffing(FixtureRun run) => run.Staffing ??
        new(DateTimeOffset.UtcNow, Manual: state.WorkerLimit != 2 || run.Events.Any(item => item.Kind == "Worker limit"));

    private WorkerStatus CurrentWorkers(FixtureRun? run) =>
        new(workQueue?.Occupancy.Active ?? 0, state.WorkerLimit, run == null ? null : ExistingStaffing(run));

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
        Save(state with { Run = run, WorkerLimit = limit, Receipts = new(state.Receipts) { [id] = reply } });
        ApplyWorkerLimit(limit);
        return reply;
    }

    private static RunStaffing ForecastStaffing(RunStaffing staffing, State next)
    {
        if (next.Plan == null) return staffing with { Recommendation = null };
        var completed = (next.TaskPublications ?? []).Where(item => item.Published).Select(item => item.Task)
            .ToHashSet(StringComparer.Ordinal);
        if (next.FormatPublished) completed.Add("format");
        var remaining = next.FinalPublished ? [] : next.Plan.Where(task => !completed.Contains(task.Id))
            .Select(task => task with { Prerequisites = task.Prerequisites.Where(id => !completed.Contains(id)).ToArray() })
            .ToArray();
        return staffing with { Recommendation = StaffingForecast.Recommend(remaining, staffing.Deadline - DateTimeOffset.UtcNow) };
    }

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
        Save(next with { Run = run, WorkerLimit = limit });
        if (changedLimit) ApplyWorkerLimit(limit);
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
            action.Generation != state.Bindings?.GetValueOrDefault(action.Target)?.Generation)
            return new("Approval is no longer pending for that generation.", run);

        var decision = parts[0] == "/approve" ? ApprovalDecision.Allowed : ApprovalDecision.Denied;
        actions[index] = action with { Approval = decision };
        run = Append(run, "Approval " + decision, action.Operation, action.Target, actionId: id);
        var reply = new Reply($"Approval {decision.ToString().ToLowerInvariant()} for {id:D}.", run);
        Save(state with { Run = run, Actions = actions, Receipts = new(state.Receipts) { [commandId] = reply } });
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
            if (state.Run is not { Steps: < 20 } run || run.Id != runId || (!run.ProjectCsv && run.TextEdit == null))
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
        return reply;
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

    public void MarkIntegrationPublished(string revision)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (state.FinalIntegration?.Candidate != revision)
                throw new InvalidOperationException("Publication does not match integration intent.");
            if (state.FinalPublished) return;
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
            SaveWithStaffing(state with
            {
                Plan = plan,
                Run = Append(run, "Plan accepted", $"{plan.Length} tasks · policy revision {run.Policy?.Revision ?? 0}",
                    requestId: requestId)
            });
            return true;
        }
    }

    public void StartCoding()
    {
        lock (gate)
        {
            if (state.Run != null) throw new InvalidOperationException("CSV fixture requires a new journal.");
            var run = new FixtureRun(Guid.NewGuid(), "Verify a CSV round trip", 0, [], Staffing: new(DateTimeOffset.UtcNow));
            Save(state with { Run = Append(run, "Goal", run.Goal) });
        }
    }

    public void RecordCodingEvent(string text, bool terminal = false)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (terminal && run.Lifecycle == RunLifecycle.Cancelled) return;
            if (terminal) run = run with { Steps = 20, Lifecycle = text == "completed" ? RunLifecycle.Completed : RunLifecycle.Rejected };
            Save(state with { Run = Append(run, "Coding", text) });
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
            if (previous != null && (previous.CredentialTarget != connection.CredentialTarget ||
                (previous.ManualModelIds == null) != (connection.ManualModelIds == null)))
                catalog = catalog.Where(item => item.Id != connection.Id).ToArray();
            if (previous?.ManualModelIds != null && connection.ManualModelIds != null)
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

    private ModelRoute[] RunRoutes() => state.Run?.RunProviders == null ? fixtureRoutes : runProviderRoutes;

    public void SetCatalog(IEnumerable<ModelRoute> entries)
    {
        lock (gate) fixtureRoutes = entries.Distinct().ToArray();
    }

    private static bool IsBindingTarget(string target) =>
        target is "planner" or "reviewer" or "task:format" or "task:export" or "task:import";

    private Reply SwitchModel(Guid id, string text, FixtureRun? run)
    {
        if (run is null || (!coding && !run.ProjectCsv) || run.Steps == 20) return new("No active coding run.", run);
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
        var reply = new Reply("Model switch queued for the next turn.", run);
        Save(state with { Run = run, Bindings = bindings, Receipts = new(state.Receipts) { [id] = reply } });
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

    public ModelAttempt BeginBoundAttempt(ModelRoute defaultRoute, string role, string? taskId, long? required = null)
    {
        lock (gate)
        {
            var target = taskId == null ? role : $"task:{taskId}";
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var bindings = new Dictionary<string, ModelBinding>(state.Bindings ?? [], StringComparer.Ordinal);
            var binding = bindings.GetValueOrDefault(target) ?? new(null, null, 0);
            if ((state.Attempts ?? []).Any(attempt => attempt.RunId == run.Id && attempt.BindingTarget == target &&
                attempt.Outcome is AttemptOutcome.Pending or AttemptOutcome.Invoked or AttemptOutcome.Unknown))
                throw new InvalidOperationException("The previous model turn is unresolved.");

            if ((state.Actions ?? []).Any(action => action.RunId == run.Id && action.Target == target &&
                action.VerifiedSha256 == null))
                throw new InvalidOperationException("The previous tool action is unresolved.");

            var selected = binding.Pending ?? binding.Effective ?? defaultRoute;
            if (!RunRoutes().Contains(selected)) throw new InvalidOperationException("Selected model route is unavailable.");
            var generation = checked(binding.Generation + 1);
            bindings[target] = new(selected, null, generation);
            if (binding.Pending != null)
                run = Append(run, "Model switch applied", $"{selected.ConnectionId}/{selected.ModelId}", target);
            var attempt = new ModelAttempt(Guid.NewGuid(), Guid.NewGuid(), run.Id, role, taskId, selected,
                DateTimeOffset.UtcNow, BindingTarget: target, BindingGeneration: generation, ReservedTokens: ReserveTokens(required));
            Save(state with { Run = run, Bindings = bindings, Attempts = [.. state.Attempts ?? [], attempt] });
            return attempt;
        }
    }

    public ToolAction BeginAction(string target, string requestId, string operation, string expectedSha256,
        string? workspacePath = null, bool requireApproval = false, string? proposedText = null, string? originalSha256 = null)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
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
                WorkspacePath: workspacePath, ProposedText: proposedText, OriginalSha256: originalSha256);
            Save(state with
            {
                Run = Append(run, "Tool intent", operation, target, requestId: requestId, actionId: entry.Id),
                Actions = [.. actions, entry]
            });
            return entry;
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
            if (action.Generation != state.Bindings?.GetValueOrDefault(action.Target)?.Generation)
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

    public Guid BeginAttempt(Guid operationId, ModelRoute route, string role, string? taskId)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No active coding run.");
            var attempt = new ModelAttempt(Guid.NewGuid(), operationId, run.Id, role, taskId, route,
                DateTimeOffset.UtcNow, ReservedTokens: ReserveTokens());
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
            if (state.Run is not { Steps: < 20, RunProviders: { Length: > 0 } } run) return;
            var attempts = (state.Attempts ?? []).ToArray();
            for (var index = 0; index < attempts.Length; index++)
            {
                var attempt = attempts[index];
                if (attempt.RunId != run.Id || attempt.Outcome is not (AttemptOutcome.Invoked or AttemptOutcome.Unknown))
                    continue;
                attempts[index] = attempt with { Outcome = AttemptOutcome.Unknown };
                run = Append(run, "Provider reconciliation required",
                    $"Attempt {attempt.Id:D} has no confirmed result.", attempt.BindingTarget);
            }

            if (run == state.Run) return;
            Save(state with { Run = run with { Steps = 20, Lifecycle = RunLifecycle.Rejected }, Attempts = attempts });
        }
    }

    public void MarkInvoked(Guid id) => UpdateAttempt(id, attempt =>
        attempt.Outcome == AttemptOutcome.Pending ? attempt with { Outcome = AttemptOutcome.Invoked } : attempt);

    public void FinishAttempt(Guid id, AttemptOutcome outcome, ModelTurn? result = null)
    {
        if (outcome is AttemptOutcome.Pending or AttemptOutcome.Invoked or AttemptOutcome.NotSent ||
            (outcome == AttemptOutcome.Succeeded) != (result != null))
            throw new ArgumentException("Expected a terminal observation.", nameof(outcome));
        if (result?.Usage is { } usage &&
            (usage.Input < 0 || usage.Output < 0 || usage.ProviderTotal < 0 || string.IsNullOrWhiteSpace(usage.Source)))
            throw new ArgumentException("Invalid token observation.", nameof(result));

        UpdateAttempt(id, attempt =>
        {
            if (attempt.Outcome == outcome && attempt.RequestId == result?.RequestId && attempt.Tokens == result?.Usage &&
                attempt.ResolvedModel == result?.ResolvedModel)
                return attempt;
            if (attempt.Outcome is not (AttemptOutcome.Invoked or AttemptOutcome.Unknown))
                throw new InvalidOperationException("Cannot replace a finalized or unsent attempt.");
            return attempt with
            {
                Outcome = outcome, RequestId = result?.RequestId, Tokens = result?.Usage, ResolvedModel = result?.ResolvedModel, FinishedAt = DateTimeOffset.UtcNow
            };
        });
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

    public void Advance()
    {
        lock (gate)
        {
            if (state.Run is not { Steps: < 20, Lifecycle: RunLifecycle.Running, ProjectCsv: false, TextEdit: null } run) return;
            run = run with { Steps = run.Steps + 1, Lifecycle = run.Steps == 19 ? RunLifecycle.Completed : RunLifecycle.Running };
            Save(state with { Run = Append(run, "Checkpoint", $"{run.Steps}/20") });
        }
    }

    private static FixtureRun Append(FixtureRun run, string kind, string text,
        string? target = null, Guid? messageId = null, string? requestId = null, Guid? actionId = null) =>
        run with { Events = [.. run.Events, new(run.Events.Length + 1, kind, text, target, messageId, requestId, actionId)] };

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
