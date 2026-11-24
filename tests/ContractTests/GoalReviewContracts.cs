using Harness.Core;
using Harness.Infrastructure;

internal static class GoalReviewContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        const string exportCriterion = "Export preserves the quoted public CSV format.";
        const string importCriterion = "Import reads the exported file without changes.";
        journal.SavePlan(
        [
            new PlannedTask("export", "Write the export", [], exportCriterion),
            new PlannedTask("import", "Read the export", ["export"], importCriterion)
        ]);
        var commit = new string('a', 40);

        var unknown = false;
        try { journal.RecordGoalVerdict("finish", "done", "publish", commit, []); }
        catch (InvalidOperationException error) when (error.Message.Contains("Unknown verdict", StringComparison.Ordinal))
        { unknown = true; }
        check(unknown, "an unknown verdict is refused with the allowed set");

        var refused = journal.RecordGoalVerdict("complete", "looks done", "publish", commit,
            [new GoalCitation(exportCriterion, "round-trip check passed", commit)]);
        check(!refused.Accepted && refused.Verdict == "continue" &&
            refused.UnmetCriteria.Contains(importCriterion) && refused.ReopenedTasks.Contains("import"),
            "a complete verdict without criterion evidence is refused and reopens its task");

        var unchanged = journal.RecordGoalVerdict("continue", "looks done", "publish", commit,
            [new GoalCitation(exportCriterion, "round-trip check passed", commit)]);
        check(unchanged.Verdict == "continue" && unchanged.Repeat == 2,
            "an unchanged review counts toward the no-progress bound");

        var held = journal.RecordGoalVerdict("continue", "looks done", "publish", commit,
            [new GoalCitation(exportCriterion, "round-trip check passed", commit)]);
        check(held.Verdict == "blocked" && held.Repeat >= GoalReview.NoProgressLimit &&
            held.Reason.Contains("held: no progress", StringComparison.Ordinal),
            "unchanged reviews without new progress hold the run as blocked");

        var accepted = journal.RecordGoalVerdict("complete", "all criteria evidenced", "publish", commit,
            [new GoalCitation(exportCriterion, "round-trip check passed", commit),
             new GoalCitation(importCriterion, "import diff verified on the candidate", commit)]);
        check(accepted.Accepted && accepted.Verdict == "complete" && accepted.UnmetCriteria.Length == 0 &&
            accepted.ReopenedTasks.Length == 0,
            "a complete verdict with evidence for every criterion on the reviewed commit is accepted");

        var walkthrough = journal.Execute(new(Guid.NewGuid(), "/verdicts"));
        check(walkthrough.Message.Contains("blocked", StringComparison.Ordinal) &&
            walkthrough.Message.Contains("complete", StringComparison.Ordinal) &&
            walkthrough.Message.Contains("reopened: import", StringComparison.Ordinal),
            "the verdict walkthrough shows reasons, unmet criteria, and reopened tasks");

        var reopened = new FixtureJournal(directory, coding: true);
        var wait = reopened.RecordGoalVerdict("wait", "publication window closed", "resume after the window", commit, []);
        check(wait.Verdict == "wait" && wait.Repeat == 1,
            "verdict history persists across reopen and fresh reviews continue independently");
    }
}
