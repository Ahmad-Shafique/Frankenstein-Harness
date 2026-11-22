using System.Text;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class ProjectPlanningWorkflow
{
    private const int MaximumInventoryFiles = 500;
    private const int MaximumProjectContextBytes = 4 * 1024;
    private const int MaximumInstructionBytes = 2 * 1024;

    public static async Task<PlannedTask[]> RunAsync(FixtureRun run, FixtureJournal journal,
        Func<ProviderConnection, IModelConnection> connect, CancellationToken cancellationToken)
    {
        if (!run.ProjectPlanning || run.Project == null || run.Models?.Planner is not { } route ||
            run.RunProviders is not { Length: > 0 } providers)
            throw new InvalidOperationException("The project planning snapshot is incomplete.");

        var connections = providers.Select(connect).ToArray();
        var catalog = new ModelCatalog();
        var snapshots = await Task.WhenAll(connections.Select(connection =>
            catalog.LoadAsync(connection, providers.Single(provider => provider.Id == connection.Id).ManualModelIds, cancellationToken)));
        journal.SetRunProviderRoutes(snapshots.SelectMany(snapshot => snapshot.Models).Select(model => model.Route));

        var bounds = run.ProviderBounds ?? throw new InvalidOperationException("Project planning needs request bounds.");
        var router = new ModelRouter(catalog, connections, providers);
        var reviewEstimateGuidance = run.Models?.Reviewer == null ? "" :
            "For every estimated task, include ReviewEstimatedMinutes as the reviewer effort portion included in EstimatedMinutes; do not add it again. If you cannot estimate the review portion, leave the total estimate unknown.";
        var turns = new TrackedModelTurns(router, journal, bounds, $"""
            Return only a JSON array of task objects. Each task must have a stable short Id, a concrete Outcome,
            an explicit verifiable Acceptance check, a nonempty Files array of exact tracked project paths owned
            exclusively by that task, and a Prerequisites array (empty when independent). Include
            RequiredCapabilities as lowercase identifiers when the assigned worker needs additional features,
            for example tool_calls or vision_input. Omit it when no additional capability is required.
            EstimatedMinutes from 1 through 1000000 when you can estimate the remaining work. Include expected setup,
            review, provider throttling, acceptance checks, integration, and coordination effort in that estimate.
            {reviewEstimateGuidance}
            Avoid splitting tightly coupled work when its setup, merge, or review overhead exceeds the time saved.
            Treat unknown effort as unknown; do not promise zero overhead without evidence. Use ExclusiveResources for files
            or interfaces that must not be edited concurrently. Plan only from the supplied committed project
            inventory, README, and AGENTS instructions. Apply user directions first, then the selected planning
            skill, then built-in parallel decomposition. Respect the deadline and make the smallest useful
            independently verifiable tasks. Do not claim that any task has been executed or verified.
            When prior plan revision context is supplied, return only replacement tasks for unfinished work. Use IDs
            that do not appear in the prior plan; completed task IDs may be used as prerequisites. Keep completed
            outcomes and evidence intact, and do not repeat work already shown as complete.
            """);
        var context = await ReadProjectContextAsync(run.Project, cancellationToken);

        return await ModelPlanner.PlanAsync(turns, route, () => journal.Snapshot()?.Goal ?? run.Goal,
            tasks => ValidateGraph(tasks, context.Files, requireReviewEstimate: run.Models?.Reviewer != null),
            message => journal.RecordCodingEvent(message), () => journal.Pending("planner"),
            cancellationToken: cancellationToken, snapshot: journal.Snapshot, accept: journal.TryAcceptPlan,
            additionalContext: () => context.Payload, fallbackRoute: run.Models?.Fallbacks?.Planner);
    }

    public static async Task<bool> ReviseAsync(FixtureRun run, FixtureJournal journal,
        Func<ProviderConnection, IModelConnection> connect, CancellationToken cancellationToken)
    {
        if (!run.ProjectPlanning || run.Project == null || run.Models?.Planner is not { } route ||
            run.RunProviders is not { Length: > 0 } providers || !journal.CanAcceptPlanRevisionAtBoundary() ||
            journal.SavedPlan() is not { Length: > 0 } previousPlan)
            return false;

        var revision = journal.CurrentPlanRevision();
        var priorPolicyRevision = journal.CurrentPlanPolicyRevision();
        var completed = journal.TaskPublications().Where(item => item.Published).Select(item => item.Task)
            .Concat(run.Events.Where(item => item.Text.StartsWith("integrated ", StringComparison.Ordinal))
                .Select(item => item.Text.Split(' ', 3)[1]))
            .ToHashSet(StringComparer.Ordinal);
        var preservedTasks = previousPlan.Where(task => completed.Contains(task.Id)).ToArray();
        var unfinished = previousPlan.Where(task => !completed.Contains(task.Id)).ToArray();
        if (unfinished.Length == 0) return false;

        var integrationRef = $"refs/heads/harness/run-{run.Id:N}";
        var currentIntegration = await CodingRun.Git(run.Project.Root, "rev-parse", "--verify", integrationRef);
        var context = await ReadProjectContextAsync(run.Project, cancellationToken, currentIntegration);
        var connections = providers.Select(connect).ToArray();
        var catalog = new ModelCatalog();
        var snapshots = await Task.WhenAll(connections.Select(connection =>
            catalog.LoadAsync(connection, providers.Single(provider => provider.Id == connection.Id).ManualModelIds, cancellationToken)));
        journal.SetRunProviderRoutes(snapshots.SelectMany(snapshot => snapshot.Models).Select(model => model.Route));

        var bounds = run.ProviderBounds ?? throw new InvalidOperationException("Project planning needs request bounds.");
        var router = new ModelRouter(catalog, connections, providers);
        var reviewEstimateGuidance = run.Models?.Reviewer == null ? "" :
            "For every estimated replacement task, include ReviewEstimatedMinutes as the reviewer effort portion included in EstimatedMinutes; do not add it again. If the review portion is unknown, leave the total estimate unknown.";
        var turns = new TrackedModelTurns(router, journal, bounds, $"""
            Return only a JSON array of new task objects for the unfinished portion of this revised plan. Each task
            needs a stable new Id not used in the prior plan, a concrete Outcome, an explicit verifiable Acceptance
            check, a nonempty Files array of exact tracked project paths owned exclusively by that task, and explicit
            Prerequisites. Completed task IDs may be prerequisites. Do not recreate completed work. Use only the
            {reviewEstimateGuidance}
            supplied current integration inventory and apply the effective user directions, selected skill, and
            built-in defaults in precedence order.
            """);

        var actionEvidence = previousPlan.SelectMany(task => journal.ActionsFor($"task:{task.Id}"))
            .Select(action => new { action.Id, action.Target, action.Operation }).ToArray();
        var completedEvidence = run.Events.Where(item => item.Text.StartsWith("integrated ", StringComparison.Ordinal))
            .Select(item => item.Text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length == 3).Select(parts => new { Task = parts[1], Revision = parts[2] }).ToArray();
        var priorContext = new
        {
            currentIntegration,
            previousRevision = revision,
            previousPolicyRevision = priorPolicyRevision,
            completedTasks = preservedTasks.Select(task => new { task.Id, task.Outcome, task.Acceptance }).ToArray(),
            completedEvidence,
            unfinishedTasks = unfinished.Select(task => new
            {
                task.Id, task.Outcome, task.Prerequisites, task.Acceptance, task.EstimatedMinutes,
                task.ReviewEstimatedMinutes, task.Files
            }).ToArray(),
            preservedActions = actionEvidence
        };

        _ = await ModelPlanner.PlanAsync(turns, route, () => journal.Snapshot()?.Goal ?? run.Goal,
            tasks =>
            {
                ValidateGraph(tasks, context.Files, completed, run.Models?.Reviewer != null);
                if (tasks.Any(task => previousPlan.Any(old => old.Id == task.Id)))
                    throw new ArgumentException("A revised plan must use new IDs for unfinished tasks.");
                if (tasks.Any(task => task.Prerequisites.Any(id => previousPlan.Any(old => old.Id == id) && !completed.Contains(id))))
                    throw new ArgumentException("A revised task cannot depend on an unfinished task from the prior plan.");
                _ = new WorkQueue(preservedTasks.Concat(tasks));
            }, message => journal.RecordCodingEvent(message), () => journal.Pending("planner"),
            cancellationToken: cancellationToken, snapshot: journal.Snapshot,
            accept: (basis, tasks, messages, requestId) =>
                journal.TryAcceptPlanRevision(basis, previousPlan, revision, tasks, messages, requestId),
            additionalContext: () => new { project = context.Payload, priorPlan = priorContext },
            fallbackRoute: run.Models?.Fallbacks?.Planner, completedPrerequisites: completed);
        return journal.CurrentPlanRevision() > revision;
    }

    private static void ValidateGraph(PlannedTask[] tasks, IReadOnlySet<string> projectFiles,
        IReadOnlySet<string>? completedPrerequisites = null, bool requireReviewEstimate = false)
    {
        if (tasks.Length > 200)
            throw new ArgumentException("A project plan can contain at most 200 tasks.");
        PlannedTask[] LocalGraph() => completedPrerequisites == null ? tasks : tasks.Select(task => task with
        {
            Prerequisites = task.Prerequisites.Where(id => !completedPrerequisites.Contains(id)).ToArray()
        }).ToArray();
        _ = new WorkQueue(LocalGraph());
        foreach (var task in tasks)
        {
            if (task.Files is not { Count: > 0 } || task.Files.Any(path => !SafeProjectPath(path) || !projectFiles.Contains(path)) ||
                task.Files.Distinct(StringComparer.Ordinal).Count() != task.Files.Count)
                throw new ArgumentException($"Task {task.Id} must declare unique, tracked project files it owns.");
            if (requireReviewEstimate && task.EstimatedMinutes != null && task.ReviewEstimatedMinutes == null)
                throw new ArgumentException($"Task {task.Id} needs ReviewEstimatedMinutes because a reviewer is configured.");
        }
        for (var index = 0; index < tasks.Length; index++)
            tasks[index] = tasks[index] with
            {
                ExclusiveResources = (tasks[index].ExclusiveResources ?? [])
                    .Concat(tasks[index].Files!.Select(path => "file:" + path)).Distinct(StringComparer.Ordinal).ToArray()
            };
        _ = new WorkQueue(LocalGraph());
    }

    private static bool SafeProjectPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var normalized = path.Replace('\\', '/');
        var segments = normalized.Split('/');
        return normalized == path && segments.All(segment => !string.IsNullOrEmpty(segment) && segment is not ("." or "..") &&
            !segment.Equals(".git", StringComparison.OrdinalIgnoreCase) && !segment.EndsWith('.') && !segment.EndsWith(' ') &&
            segment.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    private sealed record ProjectInventory(object Payload, IReadOnlySet<string> Files);

    private static async Task<ProjectInventory> ReadProjectContextAsync(ProjectContext project,
        CancellationToken cancellationToken, string? inventoryRevision = null)
    {
        var sourceRevision = inventoryRevision ?? project.BaseCommit;
        var listing = await CodingRun.Git(project.Root, "ls-tree", "-r", "--name-only", sourceRevision);
        var files = listing.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(path => path.TrimEnd('\r')).ToArray();
        var instructions = new Dictionary<string, string>(StringComparer.Ordinal);
        var contextBytes = 0;
        foreach (var name in new[] { "AGENTS.md", "README.md" })
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!files.Contains(name, StringComparer.Ordinal)) continue;
            try
            {
                var sizeText = await CodingRun.Git(project.Root, "cat-file", "-s", $"{sourceRevision}:{name}");
                if (!long.TryParse(sizeText, out var size) || size > MaximumInstructionBytes ||
                    contextBytes + size > MaximumProjectContextBytes * 3 / 4) continue;
                var content = await CodingRun.Git(project.Root, "show", $"{sourceRevision}:{name}");
                instructions[name] = content;
                contextBytes += Encoding.UTF8.GetByteCount(content);
            }
            catch (IOException)
            {
                // A concurrent repository change cannot affect reads from the selected immutable commit.
                // Missing or unreadable optional guidance is omitted from this planning turn.
            }
        }

        var selectedFiles = new List<string>();
        foreach (var file in files)
        {
            if (selectedFiles.Count == MaximumInventoryFiles) break;
            var bytes = Encoding.UTF8.GetByteCount(file) + 1;
            if (contextBytes + bytes > MaximumProjectContextBytes) break;
            selectedFiles.Add(file);
            contextBytes += bytes;
        }

        var payload = new
        {
            repository = Path.GetFileName(Path.TrimEndingDirectorySeparator(project.Root)),
            baseCommit = sourceRevision,
            hasUncommittedCheckoutChanges = project.HasLocalEdits,
            checkoutChangesIncluded = false,
            files = selectedFiles,
            inventoryTruncated = selectedFiles.Count < files.Length,
            instructions
        };
        return new(payload, files.ToHashSet(StringComparer.Ordinal));
    }
}
