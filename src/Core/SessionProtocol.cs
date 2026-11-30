namespace Harness.Core;

/// <summary>
/// Durable archived run record retained when a newer run starts in the same journal (S12).
/// Preserves the run's events, bindings, plan, and resolved route so history remains
/// inspectable read-only across reopen without altering the active run.
/// </summary>
public sealed record ArchivedSession(
    FixtureRun Run,
    Dictionary<string, ModelBinding>? Bindings = null,
    PlannedTask[]? Plan = null,
    ModelRoute? RecordedRoute = null,
    DateTimeOffset? ArchivedAt = null);

/// <summary>Compact listing row for an active or archived project session.</summary>
public sealed record SessionSummary(
    Guid RunId,
    string Goal,
    RunLifecycle Lifecycle,
    bool Archived,
    string? ProjectRoot,
    string? BaseCommit,
    string RouteDisplay,
    ModelRoute? RecordedRoute,
    int Cursor,
    DateTimeOffset? UpdatedAt);

/// <summary>List of active and archived sessions matching an optional project/goal filter.</summary>
public sealed record SessionListReport(SessionSummary[] Sessions, string? Filter = null);

/// <summary>
/// Opened session projection returned by the local session reader. Archived sessions are
/// always read-only; missing legacy route information displays explicitly as "unknown".
/// </summary>
public sealed record SessionSnapshot(
    Guid RunId,
    string Goal,
    RunLifecycle Lifecycle,
    bool Archived,
    bool ReadOnly,
    ProjectContext? Project,
    string RouteDisplay,
    ModelRoute? RecordedRoute,
    Dictionary<string, ModelBinding> Bindings,
    int Cursor,
    RunEvent[] Events,
    PlannedTask[] Plan,
    ModelRoute[] AvailableRoutes);

/// <summary>Per-run event replay slice paired with its run ID and resulting cursor.</summary>
public sealed record SessionEventReplay(Guid RunId, RunEvent[] Events, int Cursor, bool Archived);

/// <summary>Pure-policy route display and per-run replay cursor helpers for S12.</summary>
public static class SessionRouteDisplay
{
    public const string Unknown = "unknown";

    public static (ModelRoute? Route, string Display) Resolve(
        FixtureRun run,
        Dictionary<string, ModelBinding>? bindings,
        ModelAttempt[]? attempts,
        ModelRoute? fallbackRecorded = null)
    {
        ModelRoute? route = null;
        if (bindings is { Count: > 0 })
        {
            foreach (var preferred in new[] { "planner", "reviewer", "worker" })
            {
                if (bindings.TryGetValue(preferred, out var found) && found.Effective is { } effective)
                {
                    route = effective;
                    break;
                }
            }
            route ??= bindings
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => pair.Value.Effective)
                .FirstOrDefault(item => item != null);
        }

        if (route == null && attempts is { Length: > 0 })
        {
            for (var index = attempts.Length - 1; index >= 0; index--)
            {
                if (attempts[index].RunId == run.Id)
                {
                    route = attempts[index].Route;
                    break;
                }
            }
        }

        route ??= fallbackRecorded
            ?? run.Models?.Planner
            ?? run.Models?.Workers?.FirstOrDefault()
            ?? run.Models?.Reviewer;

        return route == null
            ? (null, Unknown)
            : (route, $"{route.ConnectionId}/{route.ModelId}");
    }
}

/// <summary>
/// Tracks applied event cursors and sequence numbers independently per run ID so that two
/// runs reusing sequence numbers 1..N never collide, drop, or duplicate events on reconnect.
/// </summary>
public sealed class SessionReplayTracker
{
    private readonly Dictionary<Guid, int> cursors = [];
    private readonly Dictionary<Guid, HashSet<int>> appliedNumbers = [];

    public int CursorFor(Guid runId) => cursors.TryGetValue(runId, out var cursor) ? cursor : 0;

    public void Restore(Guid runId, int cursor)
    {
        if (cursor < 0) throw new ArgumentOutOfRangeException(nameof(cursor));
        cursors[runId] = cursor;
        if (!appliedNumbers.TryGetValue(runId, out var seen))
        {
            seen = [];
            appliedNumbers[runId] = seen;
        }
        for (var number = 1; number <= cursor; number++)
            seen.Add(number);
    }

    public RunEvent[] Apply(SessionEventReplay page)
    {
        if (!appliedNumbers.TryGetValue(page.RunId, out var seen))
        {
            seen = [];
            appliedNumbers[page.RunId] = seen;
        }

        var fresh = new List<RunEvent>(page.Events.Length);
        foreach (var item in page.Events)
        {
            if (seen.Add(item.Number))
                fresh.Add(item);
        }

        var previous = CursorFor(page.RunId);
        cursors[page.RunId] = Math.Max(previous, page.Cursor);
        return fresh.ToArray();
    }
}
