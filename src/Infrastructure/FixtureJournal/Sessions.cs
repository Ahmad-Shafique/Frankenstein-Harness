using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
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
}
