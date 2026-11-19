using System.Text.Json;
using Harness.Core;

internal static class ModelPlanner
{
    public static async Task<PlannedTask[]> PlanAsync(ModelRouter router, ModelRoute route, string goal,
        Action<PlannedTask[]> validate, Action<string> report)
    {
        string? error = null;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var input = JsonSerializer.Serialize(new { goal, validationError = error });
            var reply = await router.TurnAsync(route, input);
            report($"model planner {route.ConnectionId} {route.ModelId} {reply.RequestId}");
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
