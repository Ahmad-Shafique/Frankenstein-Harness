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

        // First user journey at the journal boundary: one instruction fans out to the affected exporter
        // and importer tasks once each, the unrelated task receives nothing, and after a restart the
        // redelivered command replays its receipt as one effective instruction per worker.
        var journeyDirectory = Path.Combine(directory, "journey", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(journeyDirectory);
        var journey = new FixtureJournal(journeyDirectory, coding: true);
        journey.StartCoding();
        journey.SetCatalog([model]);
        journey.SavePlan(
        [
            new PlannedTask("format", "Keep the shared header", [], "The shared header stays id,name."),
            new PlannedTask("export", "Write the export", ["format"], "Export preserves the quoted public CSV format."),
            new PlannedTask("import", "Read the export", ["export"], "Import reads the exported file without changes.")
        ]);
        var journeyId = Guid.NewGuid();
        var fanout = journey.Execute(new(journeyId, "/comment task:export,task:import Keep the public CSV format compatible."));
        check(fanout.Comments is [{ Anchor: "task:export", DeliveredEvent: not null }, { Anchor: "task:import", DeliveredEvent: not null }] &&
            fanout.Comments.All(item => item.ResolutionEvidence == null),
            "an instruction fans out to every recipient task once");
        var journeyEvents = journey.Execute(new(Guid.NewGuid(), "/status")).Run!.Events;
        var journeyDelivered = journeyEvents.Where(item => item.Kind == "Comment delivered").ToArray();
        check(journeyDelivered.Length == 2 &&
            journeyDelivered.Count(item => item.Target == "task:export") == 1 &&
            journeyDelivered.Count(item => item.Target == "task:import") == 1 &&
            journeyDelivered.All(item => item.Target != "task:format"),
            "each affected worker receives exactly one instruction and the unrelated task none");

        var restarted = new FixtureJournal(journeyDirectory, coding: true);
        var redelivered = restarted.Execute(new(journeyId, "/comment task:export,task:import Keep the public CSV format compatible."));
        var restartedEvents = restarted.Execute(new(Guid.NewGuid(), "/status")).Run!.Events;
        check(redelivered.Message == fanout.Message &&
            restartedEvents.Count(item => item.Kind == "Comment delivered") == 2,
            "redelivery after restart replays one effective instruction per worker");

        // An ambiguous or removed anchor stays visible for resolution instead of silently relinking.
        journey.SavePlan(
        [
            new PlannedTask("format", "Keep the shared header", [], "The shared header stays id,name."),
            new PlannedTask("import", "Read the export", ["format"], "Import reads the exported file without changes.")
        ]);
        var afterRevision = new FixtureJournal(journeyDirectory, coding: true);
        var revisedWalkthrough = afterRevision.Execute(new(Guid.NewGuid(), "/comments"));
        var walkthroughLines = revisedWalkthrough.Message.Split(["\r\n", "\n"], StringSplitOptions.None);
        var exportLine = walkthroughLines.Single(line => line.Contains("task:export@0", StringComparison.Ordinal));
        var importLine = walkthroughLines.Single(line => line.Contains("task:import@0", StringComparison.Ordinal));
        check(exportLine.Contains("anchor removed at revision 0; resolve or re-anchor", StringComparison.Ordinal) &&
            revisedWalkthrough.Comments!.Any(item => item.Anchor == "task:export" && item.ResolutionEvidence == null) &&
            !importLine.Contains("anchor removed", StringComparison.Ordinal),
            "a removed anchor stays visible while an unambiguous anchor carries forward");
        var removedId = revisedWalkthrough.Comments!.Single(item => item.Anchor == "task:export").Id;
        var removedResolve = afterRevision.Execute(new(Guid.NewGuid(),
            $"/comment resolve {removedId:D} refs/heads/harness/journey-format-check"));
        check(removedResolve.Message.Contains("resolved with evidence", StringComparison.Ordinal),
            "a removed anchor can still be resolved with evidence");
    }
}
