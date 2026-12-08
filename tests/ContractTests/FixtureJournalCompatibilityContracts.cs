using System.Text.Json.Nodes;
using Harness.Core;
using Harness.Infrastructure;

internal static class FixtureJournalCompatibilityContracts
{
    private static readonly string[] StateProperties =
    [
        "Run", "Receipts", "Attempts", "Bindings", "Actions", "Plan", "FinalIntegration", "FinalPublished",
        "TokenBudget", "WorkerLimit", "Project", "Profiles", "Providers", "ProviderCatalogs", "FormatIntegration",
        "FormatPublished", "TaskPublications", "WorkerCandidates", "ApplicationProfile", "ProfileHistory",
        "WorkerLimitManual", "PriceRevisions", "PlanRevision", "PlanPolicyRevision", "PlanHistory", "Extensions",
        "ExtensionPins", "ExtensionHookReceipts", "Comments", "Permissions", "Artifacts", "Verdicts", "Workflows",
        "IsolationRequirements", "SandboxBackends", "GoalReviewRequired", "AssistanceSessions", "Clients", "ToolCatalog",
        "BackgroundJobs", "TelemetryOptIn", "ToolScripts", "PermissionCoverageRequired", "ProviderHolds",
        "CacheWarmingOptIn", "Schedules", "SideQuestions", "Proposals", "ArchivedSessions", "Decisions",
        "DesktopActivities", "Comparisons"
    ];

    public static void Run(Action<bool, string> check)
    {
        using var root = new ContractTempDirectory("fixture-journal-json-");
        var journal = new FixtureJournal(root.Path, coding: true);
        journal.StartCoding();
        var archivedId = journal.Snapshot()!.Id;
        var priorCommand = new Command(Guid.NewGuid(), "/pause", ExpectedRunId: archivedId);
        var originalReply = journal.Execute(priorCommand);
        journal.RecordCodingEvent("completed", terminal: true);
        journal.SaveWorkflow("json-compatibility", [new PlannedTask("inspect", "Inspect persisted state", [], "JSON shape is stable.")],
            new TokenBudget(1_000, 100));
        journal.StartWorkflow("json-compatibility");

        var fixturePath = Path.Combine(root.Path, "fixture.json");
        var json = JsonNode.Parse(File.ReadAllBytes(fixturePath))!.AsObject();
        var expectedProperties = StateProperties.ToHashSet(StringComparer.Ordinal);
        var actualProperties = json.Select(property => property.Key).ToHashSet(StringComparer.Ordinal);
        var archived = json["ArchivedSessions"]!.AsArray().Single()!.AsObject();
        var receipts = json["Receipts"]!.AsObject();
        var serializedReceipt = receipts[priorCommand.Id.ToString()]!.AsObject();
        check(expectedProperties.SetEquals(actualProperties) &&
              archived.ContainsKey("Run") && archived.ContainsKey("Bindings") && archived.ContainsKey("Plan") &&
              archived.ContainsKey("RecordedRoute") && archived.ContainsKey("ArchivedAt") &&
              serializedReceipt.ContainsKey("Message") && serializedReceipt.ContainsKey("Run") &&
              !json.ContainsKey("stateRevision") && !json.ContainsKey("activeIoCommands"),
            "FixtureJournal keeps the established JSON property set for an archived run and stored Reply receipt");

        var beforeReplay = File.ReadAllBytes(fixturePath);
        var reopened = new FixtureJournal(root.Path, coding: true);
        var replay = reopened.Execute(priorCommand);
        var afterReplay = File.ReadAllBytes(fixturePath);
        var reopenedAgain = new FixtureJournal(root.Path, coding: true);
        check(replay.Message == originalReply.Message && replay.Run?.Id == originalReply.Run?.Id &&
              reopened.FindReceipt(priorCommand.Id) == replay && beforeReplay.AsSpan().SequenceEqual(afterReplay) &&
              reopenedAgain.OpenSession(archivedId)?.Archived == true &&
              reopenedAgain.FindReceipt(priorCommand.Id)?.Message == originalReply.Message,
            "a preexisting command receipt replays without a write and survives mutation plus journal reopen");
    }
}
