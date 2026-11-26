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

        // Two workers request a permitted read and a protected write: the read proceeds without waiting,
        // only the affected write waits, and the write's grant binds to its recorded inputs.
        var pairDirectory = Path.Combine(directory, "pair", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pairDirectory);
        var pair = new FixtureJournal(pairDirectory, coding: true);
        pair.StartCoding();
        pair.SetCatalog([model]);
        pair.SetPermissionRules(
            new("run", "read schema", PermissionDecision.Allow),
            new("run", "write schema", PermissionDecision.Ask));
        BeginSucceededAttempt(pair, model, "reader");
        BeginSucceededAttempt(pair, model, "writer");
        var pairRead = pair.BeginAction("task:reader", "request-reader", "read schema", new string('D', 64));
        var pairWrite = pair.BeginAction("task:writer", "request-writer", "write schema", new string('E', 64),
            proposedText: "id,name\n1,alice\n");
        check(pairRead.Approval == ApprovalDecision.NotRequired && pairWrite.Approval == ApprovalDecision.Pending &&
            pair.ActionsFor("task:writer").Count(action => action.Approval == ApprovalDecision.Pending) == 1 &&
            pair.ActionsFor("task:reader").Count(action => action.Approval == ApprovalDecision.Pending) == 0,
            "only the protected write waits while the permitted read proceeds");

        check(pair.Execute(new(Guid.NewGuid(), $"/approve {pairWrite.Id:D}")).Message.Contains("allowed", StringComparison.Ordinal),
            "the user approves the waiting write");
        var staleInputsRefused = false;
        try
        {
            pair.BeginAction("task:writer", "request-writer", "write schema", new string('F', 64),
                proposedText: "id,name\n2,changed\n");
        }
        catch (InvalidOperationException error) when (error.Message.Contains("already recorded", StringComparison.Ordinal))
        { staleInputsRefused = true; }
        check(staleInputsRefused,
            "the approved grant does not extend to changed inputs on the same attempt");

        pair.SettleAction(pairWrite.Id, new string('E', 64));
        BeginSucceededAttempt(pair, model, "writer");
        var reasked = pair.BeginAction("task:writer", "request-writer", "write schema", new string('F', 64),
            proposedText: "id,name\n2,changed\n");
        check(reasked.Approval == ApprovalDecision.Pending && reasked.Id != pairWrite.Id,
            "changed inputs after the grant require a fresh approval on the next attempt");

        // Unknown permissions and failed mandatory enforcement checks stop dispatch: an uncovered
        // operation is refused while coverage is required, and a read that no longer matches the file
        // refuses the write until the model reads the file again.
        var guardDirectory = Path.Combine(directory, "coverage", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(guardDirectory);
        var guard = new FixtureJournal(guardDirectory, coding: true);
        guard.StartCoding();
        guard.SetCatalog([model]);
        guard.SetPermissionRules(
            new("run", "read schema", PermissionDecision.Allow),
            new("run", "write schema", PermissionDecision.Ask));
        guard.RequirePermissionCoverage();
        BeginSucceededAttempt(guard, model, "guard");
        var unknownRefused = false;
        try { guard.BeginAction("task:guard", "request-guard", "send results", new string('G', 64)); }
        catch (InvalidOperationException error) when (error.Message.Contains("Permission unknown", StringComparison.Ordinal))
        { unknownRefused = true; }
        check(unknownRefused && guard.ActionsFor("task:guard").Length == 0,
            "an uncovered operation stops dispatch while permission coverage is required");
        var covered = guard.BeginAction("task:guard", "request-guard", "read schema", new string('D', 64));
        check(covered.Approval == ApprovalDecision.NotRequired,
            "a covered operation still admits while permission coverage is required");

        var schemaPath = Path.Combine(guardDirectory, "schema.csv");
        File.WriteAllText(schemaPath, "id,name\n1,alice\n");
        var readSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(schemaPath)));
        BeginSucceededAttempt(guard, model, "editor");
        _ = guard.BeginAction("task:editor", "request-editor", "write schema", new string('H', 64),
            workspacePath: schemaPath, proposedText: "id,name\n2,bob\n", readSha256: readSha);
        File.WriteAllText(schemaPath, "id,name\n1,changed-externally\n");
        var staleRefused = false;
        try
        {
            guard.BeginAction("task:editor", "request-editor", "write schema", new string('H', 64),
                workspacePath: schemaPath, proposedText: "id,name\n2,bob\n", readSha256: readSha);
        }
        catch (InvalidOperationException error) when (error.Message.Contains("changed after the model read", StringComparison.Ordinal))
        { staleRefused = true; }
        check(staleRefused,
            "a failed mandatory enforcement check stops dispatch until the file is read again");
    }

    private static void BeginSucceededAttempt(FixtureJournal journal, ModelRoute model, string task)
    {
        var attempt = journal.BeginBoundAttempt(model, "worker", task);
        journal.MarkInvoked(attempt.Id);
        journal.FinishAttempt(attempt.Id, AttemptOutcome.Succeeded, new("fixture", $"request-{task}", null));
    }
}
