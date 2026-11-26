using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class ProposalContracts
{
    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        directory = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        journal.ConfigureBudget(new(10_000, 100));
        journal.SavePlan([new PlannedTask("export", "Write the export", [], "Export preserves the quoted public CSV format.")]);
        var route = new ModelRoute("search-model", "search-v1");
        journal.SetCatalog([route]);
        var connection = new ScriptedConnection(route.ConnectionId, route.ModelId, _ => "The exporter already runs before the importer.",
            usage: new TokenUsage(12, 9, "scripted"), contextWindow: 2_000, maxOutputTokens: 100);
        var catalog = new ModelCatalog();
        await catalog.RefreshAsync(connection);

        // A side question runs one read-only tracked turn: its attempt lands in the ledger while the
        // plan, its revision, and the workers' directions are untouched.
        var revisionBefore = journal.Execute(new(Guid.NewGuid(), "/status")).Run!.Events
            .Count(item => item.Kind is "Plan accepted" or "Plan revised");
        var directionsBefore = journal.Pending("task:export").Length;
        var (_, turn) = await new TrackedModelTurns(new ModelRouter(catalog, [connection]), journal,
            new ProviderRunBounds(10_000, 100))
            .TurnAsync(route, "Which task runs first?", "ask", null, operation: "side question");
        var entry = journal.RecordSideQuestion("Which task runs first?", turn.Text, turn.RequestId);
        var revisionAfter = journal.Execute(new(Guid.NewGuid(), "/status")).Run!.Events
            .Count(item => item.Kind is "Plan accepted" or "Plan revised");
        check(journal.Pending("task:export").Length == directionsBefore && revisionAfter == revisionBefore &&
            journal.Execute(new(Guid.NewGuid(), "/usage")).Usage is { Attempts: 1 },
            "a side question runs one tracked attempt without altering the active plan");

        var found = journal.Execute(new(Guid.NewGuid(), "/search Which task runs first"));
        check(found.Message.Contains("side question", StringComparison.Ordinal) &&
            found.Message.Contains("The exporter already runs before the importer.", StringComparison.Ordinal),
            "the side question and its answer are searchable with provenance");

        // A proposal inferred from a document is durable and searchable, but pending review: it is not a
        // user instruction until it is approved.
        var proposal = journal.ProposeInstruction("Also export the summary sheet.", "docs/requirements.md section 3");
        var beforeInstruction = journal.Snapshot()!.Events.Count(item => item.Kind == "Instruction accepted");
        var pendingSearch = journal.Execute(new(Guid.NewGuid(), "/search summary sheet"));
        check(pendingSearch.Message.Contains("pending review", StringComparison.Ordinal) && beforeInstruction == 0,
            "a document-inferred proposal stays pending review before it becomes an instruction");

        var removed = journal.ProposeInstruction("Email the report externally.", "docs/notes.md");
        _ = journal.Execute(new(Guid.NewGuid(), $"/proposal remove {removed.Id:D}"));
        var afterRemoval = journal.Execute(new(Guid.NewGuid(), "/search Email the report"));
        check(afterRemoval.Message.Contains("No matches", StringComparison.Ordinal),
            "a removed proposal no longer appears in the index");
        var removedApproval = journal.Execute(new(Guid.NewGuid(), $"/proposal approve {removed.Id:D}"));
        check(removedApproval.Message.Contains("Only a pending proposal", StringComparison.Ordinal),
            "a removed proposal cannot become an instruction");

        var corrected = journal.ProposeInstruction("Export the summary sheet as CSV.", "docs/requirements.md section 4");
        _ = journal.Execute(new(Guid.NewGuid(), $"/proposal edit {corrected.Id:D} Export the summary sheet as XLSX."));
        var afterEdit = journal.Execute(new(Guid.NewGuid(), "/search summary sheet"));
        check(afterEdit.Message.Contains("Export the summary sheet as XLSX.", StringComparison.Ordinal) &&
            !afterEdit.Message.Contains("as CSV", StringComparison.Ordinal),
            "correcting a proposal updates the index to the corrected text");

        var approved = journal.Execute(new(Guid.NewGuid(), $"/proposal approve {corrected.Id:D}"));
        check(approved.Message.Contains("approved as a durable user instruction", StringComparison.Ordinal),
            "an approved proposal becomes a durable user instruction");
        var afterApproval = journal.Execute(new(Guid.NewGuid(), "/search summary sheet"));
        check(afterApproval.Message.Contains("Instruction accepted", StringComparison.Ordinal) ||
            afterApproval.Message.Contains("approved as instruction", StringComparison.Ordinal),
            "the approved instruction is searchable");
        var secondApproval = journal.Execute(new(Guid.NewGuid(), $"/proposal approve {corrected.Id:D}"));
        check(secondApproval.Message.Contains("Only a pending proposal", StringComparison.Ordinal),
            "an approved proposal cannot be reviewed twice");

        var reopened = new FixtureJournal(directory, coding: true);
        var reopenedQuestions = reopened.Execute(new(Guid.NewGuid(), "/questions"));
        var reopenedProposals = reopened.Execute(new(Guid.NewGuid(), "/proposals"));
        check(reopenedQuestions.SideQuestions!.Length == 1 &&
            reopenedProposals.Proposals!.Count(item => item.Status is "approved" or "removed" or "pending") == 3 &&
            reopened.Snapshot()!.Events.Any(item => item.Kind == "Instruction accepted"),
            "side questions, proposals, and the durable instruction survive a journal reopen");
    }
}
