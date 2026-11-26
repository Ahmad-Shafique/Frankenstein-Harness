using Harness.Core;
using Harness.Infrastructure;

internal static class AssistanceContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var run = journal.Snapshot()!;

        var session = journal.StartAssistanceSession("browser", "https://example.internal/*");
        check(session.Generation == 1 && session.Owner == run.Id.ToString() &&
            session.Scope == "https://example.internal/*" && session.ClosedAt == null,
            "an opt-in assistance session is scoped to its run with the run owning control");

        journal.ActOnReference(session.Id, "node-1", "click");
        var acted = journal.Snapshot()!.Events.Where(item => item.Kind == "Assistance action").ToArray();
        check(acted.Length == 1 && acted[0].Text.Contains("generation 1", StringComparison.Ordinal),
            "an action on a current reference is recorded with its generation");

        var navigated = journal.NavigateAssistanceSession(session.Id, "page-2", ["node-3"]);
        var stalePreflight = false;
        try { journal.ValidateAssistanceInput(session.Id, "node-1"); }
        catch (InvalidOperationException error) when (error.Message.Contains("Stale or unknown reference", StringComparison.Ordinal))
        { stalePreflight = true; }
        check(stalePreflight,
            "a stale selection is refused during preflight before adapter input");
        var stale = false;
        try { journal.ActOnReference(session.Id, "node-1", "click"); }
        catch (InvalidOperationException error) when (error.Message.Contains("Stale or unknown reference", StringComparison.Ordinal))
        { stale = true; }
        check(navigated.Generation == 2 && navigated.KnownReferences.SequenceEqual(["node-3"]) && stale,
            "a reference selected before navigation is rejected as stale");

        journal.ActOnReference(session.Id, "node-3", "read");
        var taken = journal.SetAssistanceOwner(session.Id, "user");
        var preflightStopped = false;
        try { journal.ValidateAssistanceInput(session.Id, "node-3"); }
        catch (InvalidOperationException error) when (error.Message.Contains("user has control", StringComparison.Ordinal))
        { preflightStopped = true; }
        check(preflightStopped,
            "user takeover refuses the next adapter input before it is dispatched");
        var userControl = false;
        try { journal.ActOnReference(session.Id, "node-3", "click"); }
        catch (InvalidOperationException error) when (error.Message.Contains("user has control", StringComparison.Ordinal))
        { userControl = true; }
        check(taken.Owner == "user" && userControl,
            "user takeover stops tool input before the next action");

        var screenLock = journal.SetAssistanceOwner(session.Id, "screen-lock");
        var screenLockStopped = false;
        try { journal.ValidateAssistanceInput(session.Id, "node-3"); }
        catch (InvalidOperationException error) when (error.Message.Contains("screen is locked", StringComparison.Ordinal))
        { screenLockStopped = true; }
        check(screenLock.Owner == "screen-lock" && screenLock.Paused && screenLockStopped,
            "screen lock pauses the session and refuses input before dispatch");

        journal.SetAssistanceOwner(session.Id, run.Id.ToString());
        journal.ActOnReference(session.Id, "node-3", "read");
        check(journal.Snapshot()!.Events.Count(item => item.Kind == "Assistance action") == 3 &&
            journal.Snapshot()!.Events.Last(item => item.Kind == "Assistance action")
                .Text.Contains("read on node-3", StringComparison.Ordinal),
            "releasing control returns actions to the run");

        var secondRefused = false;
        try { journal.StartAssistanceSession("desktop", "calc.exe"); }
        catch (InvalidOperationException error) when (error.Message.Contains("already active", StringComparison.Ordinal))
        { secondRefused = true; }
        check(secondRefused, "a second session for the run is refused while one is active");

        journal.CloseAssistanceSession(session.Id);
        var reopened = journal.Snapshot()!.Events.Any(item => item.Kind == "Assistance closed");
        var replacement = journal.StartAssistanceSession("desktop", "calc.exe");
        check(reopened && replacement.Tool == "desktop",
            "closing a session frees its slot and the close is recorded");

        var reopenedJournal = new FixtureJournal(directory, coding: true);
        var history = reopenedJournal.Execute(new(Guid.NewGuid(), "/status"));
        check(history.Run != null &&
            history.Run!.Events.Count(item => item.Kind == "Assistance action") == 3,
            "assistance history survives a journal reopen");
    }
}
