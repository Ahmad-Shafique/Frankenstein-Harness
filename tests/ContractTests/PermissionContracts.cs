using Harness.Core;
using Harness.Infrastructure;

internal static class PermissionContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var model = new ModelRoute("fixture", "model");
        journal.SetCatalog([model]);

        journal.SetPermissionRules(
            new("run", "read schema", PermissionDecision.Allow),
            new("run", "write schema", PermissionDecision.Ask),
            new("run", "send results", PermissionDecision.Block));
        BeginSucceededAttempt(journal, model, "reader");
        var autoAllowed = journal.BeginAction("task:reader", "request-reader", "read schema", new string('A', 64));
        check(autoAllowed.Approval == ApprovalDecision.NotRequired,
            "a run-level allow admits the action without an approval wait");

        BeginSucceededAttempt(journal, model, "writer");
        var asked = journal.BeginAction("task:writer", "request-writer", "write schema", new string('B', 64),
            requireApproval: false);
        check(asked.Approval == ApprovalDecision.Pending,
            "a run-level ask forces explicit approval even when the caller requested none");

        BeginSucceededAttempt(journal, model, "sender");
        var blocked = false;
        try { journal.BeginAction("task:sender", "request-sender", "send results", new string('C', 64)); }
        catch (InvalidOperationException error) when (error.Message.Contains("Permission blocked", StringComparison.Ordinal))
        { blocked = true; }
        check(blocked && journal.ActionsFor("task:sender").Length == 0,
            "a run-level block stops dispatch atomically with an actionable message");

        journal.SetTaskPermission("task:sender", "write schema", PermissionDecision.Block);
        BeginSucceededAttempt(journal, model, "sender");
        var taskBlocked = false;
        try { journal.BeginAction("task:sender", "request-sender-2", "write schema", new string('B', 64)); }
        catch (InvalidOperationException error) when (error.Message.Contains("Permission blocked", StringComparison.Ordinal))
        { taskBlocked = true; }
        check(taskBlocked,
            "a task rule may tighten the run ceiling to a block");

        var ceilingRefused = false;
        try { journal.SetTaskPermission("task:sender", "send results", PermissionDecision.Allow); }
        catch (InvalidOperationException error) when (error.Message.Contains("authority ceiling", StringComparison.Ordinal))
        { ceilingRefused = true; }
        check(ceilingRefused,
            "a task rule cannot exceed the run authority ceiling");

        var reopened = new FixtureJournal(directory, coding: true);
        reopened.SetCatalog([model]);
        reopened.SetTaskPermission("task:reviewer", "read schema", PermissionDecision.Ask);
        BeginSucceededAttempt(reopened, model, "reviewer");
        var reopenedAsk = reopened.BeginAction("task:reviewer", "request-reviewer", "read schema", new string('A', 64),
            requireApproval: false);
        check(reopenedAsk.Approval == ApprovalDecision.Pending,
            "task rules persist across reopen and ask for approval");
    }

    private static void BeginSucceededAttempt(FixtureJournal journal, ModelRoute model, string task)
    {
        var attempt = journal.BeginBoundAttempt(model, "worker", task);
        journal.MarkInvoked(attempt.Id);
        journal.FinishAttempt(attempt.Id, AttemptOutcome.Succeeded, new("fixture", $"request-{task}", null));
    }
}
