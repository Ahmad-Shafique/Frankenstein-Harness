using System.Text.Json;
using Harness.Core;

internal static class ModelPlanner
{
    public static async Task<PlannedTask[]> PlanAsync(TrackedModelTurns turns, ModelRoute route, Func<string> currentGoal,
        Action<PlannedTask[]> validate, Action<string> report, Func<RunEvent[]>? pending = null,
        Func<Task>? beforeRepair = null,
        CancellationToken cancellationToken = default, Func<FixtureRun?>? snapshot = null,
        Func<FixtureRun, PlannedTask[], RunEvent[], string, bool>? accept = null,
        Func<object?>? additionalContext = null, ModelRoute? fallbackRoute = null,
        IReadOnlySet<string>? completedPrerequisites = null)
    {
        string? error = null;
        for (var attempt = 1; attempt <= 2;)
        {
            if (attempt > 1 && beforeRepair != null) await beforeRepair();
            var direction = pending?.Invoke() ?? [];
            var run = snapshot?.Invoke();
            var goal = run?.Goal ?? currentGoal();
            var project = additionalContext?.Invoke();
            var planning = new
            {
                deadline = run?.Staffing?.Deadline,
                manualWorkers = run?.Staffing?.Manual ?? false,
                policyRevision = run?.Policy?.Revision ?? 0,
                skill = run?.Policy?.Skill,
                userInstructions = run?.Policy?.Instructions
            };
            var input = JsonSerializer.Serialize(new { goal, validationError = error, direction, planning, project });
            var compact = CompactJson.Serialize(new
            {
                goal,
                validationError = error,
                steering = direction.Select(item => new { item.Number, item.Kind, item.Text, item.Target, item.MessageId, item.ActionId }),
                planning,
                project = CompactProject(project)
            });
            var (actual, reply) = await turns.TurnAsync(route, input, "planner", cancellationToken: cancellationToken,
                compactInput: _ => compact, requiredCapabilities: [ModelCapabilities.StructuredOutput],
                operation: "planner JSON plan", configuredFallback: fallbackRoute);
            report($"model planner {actual.ConnectionId} {actual.ModelId} {reply.RequestId}");
            try
            {
                var plan = JsonSerializer.Deserialize<PlannedTask[]>(reply.Text)
                    ?? throw new ArgumentException("Expected a task array.");
                if (plan.Length == 0 || plan.Any(task => task == null || task.Prerequisites == null))
                    throw new ArgumentException("Each plan needs tasks with explicit prerequisites.");
                if (plan.Any(task => task.EstimatedMinutes is <= 0 or > StaffingForecast.MaximumTaskEstimateMinutes ||
                    task.ReviewEstimatedMinutes is <= 0 or > StaffingForecast.MaximumTaskEstimateMinutes ||
                    task.ReviewEstimatedMinutes is { } reviewMinutes &&
                        (task.EstimatedMinutes == null || reviewMinutes > task.EstimatedMinutes.Value) ||
                    task.ExclusiveResources?.Any(string.IsNullOrWhiteSpace) == true))
                    throw new ArgumentException($"Provide total and review effort estimates from 1 through {StaffingForecast.MaximumTaskEstimateMinutes} minutes, keep review effort within the total, and provide nonempty exclusive resource names.");
                _ = new WorkQueue(completedPrerequisites == null ? plan : plan.Select(task => task with
                {
                    Prerequisites = task.Prerequisites.Where(id => !completedPrerequisites.Contains(id)).ToArray()
                }));
                validate(plan);
                if (run != null && accept != null && !accept(run, plan, direction, reply.RequestId))
                {
                    report("plan superseded by updated run inputs");
                    attempt = 1;
                    error = null;
                    continue;
                }
                return plan;
            }
            catch (Exception failure) when (failure is JsonException or ArgumentException)
            {
                error = failure.Message;
                report($"plan-invalid {attempt}");
                attempt++;
            }
        }
        throw new InvalidDataException($"Planner repair exhausted: {error}");
    }

    private static object? CompactProject(object? project)
    {
        if (project == null) return null;
        var root = JsonSerializer.SerializeToElement(project);
        if (root.ValueKind != JsonValueKind.Object) return root;
        JsonElement? Get(string name) => root.TryGetProperty(name, out var value) ? value : null;
        return new
        {
            repository = Get("repository"),
            baseCommit = Get("baseCommit"),
            hasUncommittedCheckoutChanges = Get("hasUncommittedCheckoutChanges"),
            checkoutChangesIncluded = Get("checkoutChangesIncluded"),
            files = Get("files"),
            inventoryTruncated = Get("inventoryTruncated"),
            instructions = Get("instructions"),
            nestedProject = Get("project"),
            priorPlan = Get("priorPlan")
        };
    }
}
