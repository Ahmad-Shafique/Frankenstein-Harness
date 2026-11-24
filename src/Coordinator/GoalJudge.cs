using Harness.Core;
using Harness.Infrastructure;

internal sealed class GoalJudge(ModelRouter router, FixtureJournal journal, ModelRoute route,
    ProviderRunBounds? bounds = null)
{
    private const string Instruction = """
        You are an independent read-only judge. Compare the user's goal and each acceptance criterion with the
        recorded evidence only. Return exactly one JSON object:
        {"verdict":"complete|continue|blocked|paused|wait","reason":"...","nextAction":"...",
         "citations":[{"criterion":"...","evidence":"..."}]}
        Cite a criterion only when the recorded events support it on the accepted commit.
        """;

    /// <summary>Runs one read-only judge turn and records its verdict against the accepted integration commit.</summary>
    public async Task<GoalVerdict> ReviewAsync(string acceptedCommit, CancellationToken cancellationToken = default)
    {
        var run = journal.Snapshot() ?? throw new InvalidOperationException("No coding run.");
        var criteria = (journal.SavedPlan() ?? []).Select(task => task.Acceptance)
            .Where(acceptance => !string.IsNullOrWhiteSpace(acceptance)).ToArray();
        var input = System.Text.Json.JsonSerializer.Serialize(new
        {
            goal = run.Goal,
            criteria,
            acceptedCommit,
            evidence = run.Events.Select(item => new { kind = item.Kind, text = item.Text, target = item.Target })
        });
        var (_, turn) = await new TrackedModelTurns(router, journal, bounds, Instruction)
            .TurnAsync(route, input, "judge", null, cancellationToken, _ =>
                System.Text.Json.JsonSerializer.Serialize(new { goal = run.Goal, criteria }));
        using var document = System.Text.Json.JsonDocument.Parse(turn.Text);
        var root = document.RootElement;
        var citations = root.TryGetProperty("citations", out var listed)
            ? listed.EnumerateArray().Select(item => new GoalCitation(
                item.GetProperty("criterion").GetString() ?? "",
                item.GetProperty("evidence").GetString() ?? "",
                acceptedCommit)).ToArray()
            : [];
        return journal.RecordGoalVerdict(
            root.GetProperty("verdict").GetString() ?? "continue",
            root.GetProperty("reason").GetString() ?? "",
            root.TryGetProperty("nextAction", out var nextAction) ? nextAction.GetString() ?? "publish" : "publish",
            acceptedCommit, citations);
    }
}
