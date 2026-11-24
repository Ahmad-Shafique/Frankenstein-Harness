using Harness.Core;
using Harness.Infrastructure;

internal static class SessionSearchContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        const string exportCriterion = "Export preserves the quoted public CSV format.";
        journal.SavePlan([new PlannedTask("export", "Write the export", [], exportCriterion)]);
        journal.RecordCodingEvent("review rejected: import header mismatch on row 412", target: "task:import");
        var comment = journal.Execute(new(Guid.NewGuid(),
            "/comment task:export Keep the public CSV format compatible."));
        var commentId = comment.Comments![0].Id;
        journal.RecordGoalVerdict("complete", "format evidence verified", "publish", new string('a', 40),
            [new GoalCitation(exportCriterion, "round-trip check passed", new string('a', 40))]);

        var shortQuery = journal.Execute(new(Guid.NewGuid(), "/search ab"));
        check(shortQuery.Message.Contains("Use /search", StringComparison.Ordinal),
            "a search query below three characters is refused");

        var rejection = journal.Execute(new(Guid.NewGuid(), "/search rejected"));
        check(rejection.Message.Contains("event ", StringComparison.Ordinal) &&
            rejection.Message.Contains("review rejected: import header mismatch", StringComparison.Ordinal) &&
            rejection.Message.Contains("task:import", StringComparison.Ordinal) &&
            rejection.Message.Contains("provenance-tagged", StringComparison.Ordinal),
            "search finds earlier review findings with their provenance");

        var format = journal.Execute(new(Guid.NewGuid(), "/search format"));
        check(format.Message.Contains($"comment {commentId:D}", StringComparison.Ordinal) &&
            format.Message.Contains("Keep the public CSV format compatible", StringComparison.Ordinal),
            "search finds comments with their identity and resolution state");

        var evidence = journal.Execute(new(Guid.NewGuid(), "/search round-trip"));
        check(evidence.Message.Contains("verdict ", StringComparison.Ordinal) &&
            evidence.Message.Contains("format evidence verified", StringComparison.Ordinal) &&
            evidence.Message.Contains("round-trip check passed", StringComparison.Ordinal),
            "search finds goal-review verdicts and their cited evidence");

        var none = journal.Execute(new(Guid.NewGuid(), "/search zebra-unicorns"));
        check(none.Message.Contains("No matches for", StringComparison.Ordinal) &&
            !none.Message.Contains("provenance-tagged matches", StringComparison.Ordinal),
            "a query without matches reports so without fabricating results");

        var reopened = new FixtureJournal(directory, coding: true);
        var reopenedSearch = reopened.Execute(new(Guid.NewGuid(), "/search rejected"));
        check(reopenedSearch.Message.Contains("review rejected: import header mismatch", StringComparison.Ordinal),
            "search works across a journal reopen");
    }
}
