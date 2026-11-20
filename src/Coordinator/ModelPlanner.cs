using System.Text.Json;
using Harness.Core;

internal static class ModelPlanner
{
    public static async Task<PlannedTask[]> PlanAsync(TrackedModelTurns turns, ModelRoute route, Func<string> currentGoal,
        Action<PlannedTask[]> validate, Action<string> report, Func<RunEvent[]>? pending = null,
        Action<RunEvent[], string>? delivered = null, Func<Task>? beforeRepair = null,
        CancellationToken cancellationToken = default)
    {
        string? error = null;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            if (attempt > 1 && beforeRepair != null) await beforeRepair();
            var direction = pending?.Invoke() ?? [];
            var input = JsonSerializer.Serialize(new { goal = currentGoal(), validationError = error, direction });
            var (actual, reply) = await turns.TurnAsync(route, input, "planner", cancellationToken: cancellationToken);
            delivered?.Invoke(direction, reply.RequestId);
            report($"model planner {actual.ConnectionId} {actual.ModelId} {reply.RequestId}");
            try
            {
                var plan = JsonSerializer.Deserialize<PlannedTask[]>(reply.Text)
                    ?? throw new ArgumentException("Expected a task array.");
                if (plan.Length == 0 || plan.Any(task => task == null || task.Prerequisites == null))
                    throw new ArgumentException("Each plan needs tasks with explicit prerequisites.");
                _ = new WorkQueue(plan);
                validate(plan);
                return plan;
            }
            catch (Exception failure) when (failure is JsonException or ArgumentException)
            {
                error = failure.Message;
                report($"plan-invalid {attempt}");
            }
        }
        throw new InvalidDataException($"Planner repair exhausted: {error}");
    }
}
