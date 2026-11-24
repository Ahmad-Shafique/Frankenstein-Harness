using Harness.Core;
using Harness.Infrastructure;

internal static class CommentContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var model = new ModelRoute("fixture", "model");
        journal.SetCatalog([model]);

        var createId = Guid.NewGuid();
        var created = journal.Execute(new(createId, "/comment task:export Keep the public CSV format compatible."));
        var replay = journal.Execute(new(createId, "/comment task:export Keep the public CSV format compatible."));
        check(ReferenceEquals(created, replay) &&
            created.Message.Contains("delivered as event", StringComparison.Ordinal) &&
            created.Comments is [{ Anchor: "task:export", DeliveredEvent: not null, ResolutionEvidence: null }],
            "a plan comment is durably delivered once and replays its receipt");

        var events = journal.Execute(new(Guid.NewGuid(), "/status")).Run!.Events;
        var delivered = events.Where(item => item.Kind == "Comment delivered").ToArray();
        check(delivered.Length == 1 && delivered[0].Target == "task:export" &&
            delivered[0].Text.Contains("Keep the public CSV format compatible", StringComparison.Ordinal),
            "the delivered comment appears as exactly one direction event for its anchor task");

        var walkthrough = journal.Execute(new(Guid.NewGuid(), "/comments"));
        check(walkthrough.Message.Contains("task:export@0", StringComparison.Ordinal) &&
            walkthrough.Message.Contains("delivered event", StringComparison.Ordinal) &&
            walkthrough.Message.Contains("unresolved", StringComparison.Ordinal),
            "the comments walkthrough shows each anchored comment's delivery event and resolution state");

        var commentId = walkthrough.Comments![0].Id;
        var unresolved = journal.Execute(new(Guid.NewGuid(), $"/comment resolve {commentId:D}"));
        var resolved = journal.Execute(new(Guid.NewGuid(),
            $"/comment resolve {commentId:D} refs/heads/harness/run-comment-format-check"));
        check(unresolved.Message.Contains("Use /comment resolve", StringComparison.Ordinal) &&
            resolved.Message.Contains("resolved with evidence", StringComparison.Ordinal),
            "comment resolution requires and records evidence");

        var after = journal.Execute(new(Guid.NewGuid(), "/comments"));
        check(after.Message.Contains("resolved with refs/heads/harness/run-comment-format-check", StringComparison.Ordinal) &&
            after.Message.Contains("0 unresolved of 1", StringComparison.Ordinal) &&
            after.Comments is [{ ResolutionEvidence: not null }],
            "the walkthrough reflects the recorded resolution evidence");

        var unknown = journal.Execute(new(Guid.NewGuid(), $"/comment resolve {Guid.NewGuid():D} some-evidence"));
        check(unknown.Message.Contains("No matching comment", StringComparison.Ordinal),
            "resolution of an unknown comment is refused");

        var reopened = new FixtureJournal(directory, coding: true);
        var reopenedWalkthrough = reopened.Execute(new(Guid.NewGuid(), "/comments"));
        check(reopenedWalkthrough.Comments is [{ DeliveredEvent: not null, ResolutionEvidence: not null }] &&
            reopenedWalkthrough.Message.Contains("0 unresolved of 1", StringComparison.Ordinal),
            "comments and their resolution evidence survive a journal reopen");
    }
}
