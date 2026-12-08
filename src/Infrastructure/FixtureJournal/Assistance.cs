using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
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
}
