using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    private Reply HelpReply(FixtureRun? run) => new(
        "/goal <text>, /run-csv, /run-csv-live, /plan-project <goal>, /isolation task:<id> required|optional|none, /sandbox discover <image>, /execute-plan \"<absolute executable path>\" [args] or /execute-plan --sandbox <image> <command> [args], /status, /sessions [filter], /session <run-id> [cursor], /tasks, /task <id>, /workers, /estimate task:<id> <remaining-minutes>, /estimate-review task:<id> <remaining-minutes>, /deadline, /planning, /usage, /price [list|history|set], /charge <attempt> <amount> <currency>, /report, /budget, /models, /model, /profile [history|planner|workers|reviewer|planner-fallback|worker-fallback|reviewer-fallback], /app-profile [history|planner|workers|reviewer|planner-fallback|worker-fallback|reviewer-fallback], /providers, /provider add-deepseek|add-deepseek-manual|add-zai <id> <credential-target>, /provider add|add-manual <factory> <id> <credential-target>, /provider set-models <id> [models], /provider capacity <id> <1..20|none>, /provider refresh <id>, /extension list|skills|skill load <contribution-id>|enable|disable|trust|untrust|deny|import|changes, /assist start|observe|navigate|click|upload|download|send|capture|takeover|release|reconnect|status|stop, /pause, /resume, /cancel, /approvals, /approve <id>, /deny <id>, /undo <id>, /undo apply <id>, /comment <task:id|role> <text>, /comment resolve <id> <evidence>, /comments, /questions, /proposals, /proposal approve <id>, /proposal remove <id>, /proposal edit <id> <text>, /handoff export <directory>|inspect <directory>|preview, /changes, /doctor, /explain [turn|staffing|fallback|skill], /artifacts, /verdicts, /workflows, /search <text>, /help, /steer planner|task:<id> <message>. Use none to clear a fallback; project fallbacks otherwise inherit application settings. Plain text adds direction." + Announced(),
        run);

    private Reply StatusReply()
    {
        RefreshProgressForecast();
        var run = state.Run;
        return new(run == null ? "No fixture run." : run.Lifecycle != RunLifecycle.Running ?
            run.Lifecycle.ToString() : (coding || run.ProjectCsv || run.TextEdit != null || run.ProjectPlanning) ? run.Events[^1].Text : $"Checkpoint {run.Steps}/20", run,
            Usage: UsageSummary.From(UsageFor(run)), Workers: CurrentWorkers(run), Project: state.Project,
            PlannerBinding: state.Bindings?.GetValueOrDefault("planner"),
            Plan: PlanWithRemainingEffort(state, DateTimeOffset.UtcNow),
            Bindings: CopyBindings(state.Bindings));
    }

    private Reply BudgetReply(FixtureRun? run)
    {
        var budget = SummarizeBudget();
        return new(budget == null ? "No token limit configured." :
            $"Token limit {budget.Limit}. Settled {budget.Settled}, reserved {budget.Reserved}, remaining {budget.Remaining}.",
            run, Budget: budget);
    }

    private Reply ReportReply(FixtureRun? run)
    {
        if (run == null || run.Steps < 20) return new("The run has no final report yet.", run);
        var usage = UsageSummary.From(UsageFor(run));
        var revision = state.FinalPublished ? state.FinalIntegration?.Candidate :
            state.TaskPublications?.LastOrDefault(item => item.Published)?.Intent.Candidate;
        var report = new RunReport(run.Id, run.Lifecycle, revision, usage);
        return new($"{run.Lifecycle}. Accepted commit {revision ?? "unavailable"}. {UsageText.Detailed(usage)}",
            run, usage, Report: report);
    }

    private Reply ApprovalsReply(FixtureRun? run)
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

    private Reply SteerCommand(Guid commandId, string text, FixtureRun? run)
    {
        var parts = text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || (parts[1] != "planner" && !IsBindingTarget(parts[1])))
            return new("Use /steer planner|task:<id> <message>.", run);
        return RecordDirection(commandId, run, parts[1], parts[2]);
    }

    private Reply RunCsvCommand(Guid commandId, string text, FixtureRun? run)
    {
        if (coding || activeProjectCancellation != null || run is { Steps: < 20 })
            return new("Finish the active run before launching CSV.", run);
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
            Bindings = null, TokenBudget = bounds == null ? null : new(bounds.TokenLimit, 0), Receipts = new(state.Receipts) { [commandId] = launch }
        });
        return launch;
    }

    private Reply PlanProjectCommand(Guid commandId, string text, FixtureRun? run)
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
            Receipts = new(state.Receipts) { [commandId] = launch }
        });
        return launch;
    }

    private Reply ExecutePlanCommand(Guid commandId, string text, FixtureRun? run)
    {
        if (run is not { ProjectPlanning: true, Steps: < 20 } || state.Plan is not { Length: > 0 })
            return new("Accept a project plan before dispatching it.", run);
        if (run.ProjectExecution) return new("Project plan execution is already queued.", run);
        if (run.Models?.Workers is not { Length: > 0 } ||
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
        Save(state with { Run = run, Receipts = new(state.Receipts) { [commandId] = launch } });
        return launch;
    }

    private Reply IsolationCommand(Guid commandId, string text, FixtureRun? run)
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
        Save(state with { Run = run, Receipts = new(state.Receipts) { [commandId] = configured } });
        return configured;
    }

    private Reply GoalCommand(Guid commandId, string text, FixtureRun? run)
    {
        if (coding || run is { ProjectCsv: true, Steps: < 20 } or { ProjectPlanning: true, Steps: < 20 })
        {
            if (run == null || run.Steps == 20 || state.Plan != null)
                return new("Goal can be revised before the plan is accepted.", run);
            var revised = Append(run with { Goal = text[6..].Trim() }, "Goal", text[6..].Trim());
            var revision = new Reply("Goal revised.", revised);
            Save(state with { Run = revised, Receipts = new(state.Receipts) { [commandId] = revision } });
            return revision;
        }
        if (activeProjectCancellation != null || run is { TextEdit: not null, Steps: < 20 })
            return new("Wait for the current CSV run to settle.", run);

        var detail = text[6..].Trim();
        if (run is null || run.Steps == 20)
            run = new(Guid.NewGuid(), detail, 0, [], Project: state.Project, Staffing: NewRunStaffing());
        else
            run = run with { Goal = detail };
        run = Append(run, "Goal", detail);
        var reply = new Reply("Goal", run);
        var receipts = new FixtureReceiptMap(state.Receipts) { [commandId] = reply };
        Save(state.Run?.Id != run.Id
            ? state with { Run = run, ArchivedSessions = ArchiveCurrent(state), Bindings = null, WorkerLimit = state.WorkerLimitManual ? state.WorkerLimit : 2, Plan = null, Receipts = receipts }
            : state with { Run = run, Receipts = receipts });
        return reply;
    }

    private Reply PlainTextDirectionCommand(Guid commandId, string text, FixtureRun? run)
    {
        if (text.Length == 0 || text.StartsWith('/'))
            return new("Use /help for available commands.", run);
        if (coding || run is { ProjectCsv: true, Steps: < 20 } or { ProjectPlanning: true, Steps: < 20 })
            return RecordDirection(commandId, run, "planner", text);
        if (run is null || run.Steps == 20)
            return new("Start an active run with /goal.", run);

        run = Append(run, "Direction recorded", text);
        var reply = new Reply("Direction recorded", run);
        var receipts = new FixtureReceiptMap(state.Receipts) { [commandId] = reply };
        Save(state.Run?.Id != run.Id
            ? state with { Run = run, ArchivedSessions = ArchiveCurrent(state), Bindings = null, WorkerLimit = state.WorkerLimitManual ? state.WorkerLimit : 2, Plan = null, Receipts = receipts }
            : state with { Run = run, Receipts = receipts });
        return reply;
    }
}
