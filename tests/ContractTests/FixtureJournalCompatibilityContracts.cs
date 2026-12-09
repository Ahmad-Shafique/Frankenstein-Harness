using System.Text.Json;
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
        VerifyReceiptWireReplay(check);
        VerifyBuiltInCommandRegistry((ok, message) =>
        {
            if (!ok) throw new InvalidOperationException($"Built-in command registry check failed: {message}");
        });
    }

    public static void VerifyReceiptWireReplay(Action<bool, string> check)
    {
        using var root = new ContractTempDirectory("fixture-journal-receipt-wire-");
        var directory = Path.Combine(root.Path, "run");
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var runId = journal.Snapshot()!.Id;
        var earlyCommand = new Command(StableCommandId(1), "/goal original goal", ExpectedRunId: runId);
        var earlyReply = journal.Execute(earlyCommand);
        var plan = Enumerable.Range(1, 6).Select(index => new PlannedTask($"job-{index}", "Complete fixture work", [],
            "The project check verifies the result", EstimatedMinutes: 30 * 60)).ToArray();
        journal.SavePlan(plan);
        _ = journal.Execute(new(StableCommandId(9), "/deadline 3d", ExpectedRunId: runId));
        var afterStaffing = journal.Snapshot()!;
        var automaticSaveEvent = earlyReply.Run!.Events.Length < afterStaffing.Events.Length &&
            afterStaffing.Events.Any(item => item.Kind == "Automatic worker limit");

        var commentCommand = new Command(StableCommandId(2), "/comment task:job-1 Preserve the old comment reply.", ExpectedRunId: runId);
        var commentReply = journal.Execute(commentCommand);
        var commentWire = JsonSerializer.Serialize(commentReply);
        _ = journal.Execute(new(StableCommandId(3), "/comment task:job-2 Add a later comment."));
        var commentId = commentReply.Comments!.Single().Id;
        _ = journal.Execute(new(StableCommandId(4), $"/comment resolve {commentId:D} refs/heads/receipt-wire-check"));

        var estimateCommand = new Command(StableCommandId(5), "/estimate task:job-1 1200", ExpectedRunId: runId);
        var estimateReply = journal.Execute(estimateCommand);
        var estimateWire = JsonSerializer.Serialize(estimateReply);
        _ = journal.Execute(new(StableCommandId(6), "/estimate task:job-1 1000"));
        _ = journal.Execute(new(StableCommandId(7), "/pause"));
        _ = journal.Execute(new(StableCommandId(8), "/resume"));
        journal.RecordCodingEvent("completed", terminal: true);
        journal.SaveWorkflow("receipt-wire", [new PlannedTask("inspect", "Inspect replay", [], "The replay is exact.")],
            new TokenBudget(1_000, 100));
        _ = journal.StartWorkflow("receipt-wire");

        var fixturePath = Path.Combine(directory, "fixture.json");
        var bytesBeforeReplay = File.ReadAllBytes(fixturePath);
        var reopened = new FixtureJournal(directory, coding: true);
        var replayedEarly = reopened.Execute(earlyCommand with { Text = "/goal changed text", ExpectedRunId = runId });
        var replayedComment = reopened.Execute(commentCommand with { Text = "/comment task:job-1 changed comment", ExpectedRunId = runId });
        var replayedEstimate = reopened.Execute(estimateCommand with { Text = "/estimate task:job-1 1", ExpectedRunId = runId });
        var bytesAfterReplay = File.ReadAllBytes(fixturePath);
        var runWire = JsonSerializer.Serialize(earlyReply);
        var exactRun = runWire == JsonSerializer.Serialize(replayedEarly);
        var exactComments = commentWire == JsonSerializer.Serialize(replayedComment);
        var exactPlan = estimateWire == JsonSerializer.Serialize(replayedEstimate);
        var replayDidNotWrite = bytesBeforeReplay.AsSpan().SequenceEqual(bytesAfterReplay);
        var archivedEventsLonger = replayedEarly.Run?.Events.Length < reopened.OpenSession(runId)!.Events.Length;
        check(automaticSaveEvent && archivedEventsLonger && exactRun && exactComments && exactPlan && replayDidNotWrite,
            $"replay after workflow replacement preserves exact run/comments/plan replies without writes (automatic={automaticSaveEvent}; archived-longer={archivedEventsLonger}; exact-run={exactRun}; exact-comments={exactComments}; exact-plan={exactPlan}; no-write={replayDidNotWrite})");

        var client = reopened.RegisterClient("receipt replay client");
        var archivedPage = reopened.ClientEvents(client.Token, runId, 0);
        var activeRun = reopened.Snapshot()!;
        var activePage = reopened.ClientEvents(client.Token, activeRun.Id, 0);
        var unauthorized = false;
        try { _ = reopened.ClientEvents("invalid-client-token", runId, 0); }
        catch (InvalidOperationException) { unauthorized = true; }
        check(reopened.OpenSession(runId) is { Archived: true, ReadOnly: true } &&
              archivedPage.RunId == runId && archivedPage.Archived &&
              activePage.RunId == activeRun.Id && !activePage.Archived && unauthorized,
            "archived and active client event projections keep their cursors and authorization fence after receipt replay");

        var profileDirectory = Path.Combine(root.Path, "profile");
        var profiles = new FixtureJournal(profileDirectory);
        var route = new ModelRoute("receipt-profile", "model-v1");
        profiles.SetCatalog([route]);
        var profileCommand = new Command(StableCommandId(20), "", SaveProfile:
            new(null, new ProjectModelProfile(route, [route], route)));
        var profileReply = profiles.Execute(profileCommand);
        var profileWire = JsonSerializer.Serialize(profileReply);
        _ = profiles.Execute(new(StableCommandId(21), "", SaveProfile:
            new(null, new ProjectModelProfile(Workers: [route]))));

        var profilePath = Path.Combine(profileDirectory, "fixture.json");
        var legacyRoot = JsonNode.Parse(File.ReadAllBytes(profilePath))!.AsObject();
        legacyRoot["Receipts"] = new JsonObject
        {
            [profileCommand.Id.ToString("D")] = JsonSerializer.SerializeToNode(profileReply)
        };
        File.WriteAllBytes(profilePath, JsonSerializer.SerializeToUtf8Bytes(legacyRoot));
        var legacyBytes = File.ReadAllBytes(profilePath);
        var legacy = new FixtureJournal(profileDirectory);
        var legacyReplay = legacy.Execute(profileCommand with { SaveProfile = new(null, new ProjectModelProfile(Workers: [route])) });
        var legacyReplayDidNotWrite = legacyBytes.AsSpan().SequenceEqual(File.ReadAllBytes(profilePath));
        _ = legacy.Execute(new(StableCommandId(22), "/workers 4"));
        var upgradedJson = JsonNode.Parse(File.ReadAllBytes(profilePath))!["Receipts"]!.AsObject();
        var upgraded = new FixtureJournal(profileDirectory);
        var replayAfterUpgrade = upgraded.FindReceipt(profileCommand.Id);
        check(profileReply.Run == null && profileReply.ProfileHistory?.Length == 1 &&
              profileWire == JsonSerializer.Serialize(legacyReplay) && profileWire == JsonSerializer.Serialize(replayAfterUpgrade) &&
              legacyReplayDidNotWrite && upgradedJson["$version"]?.GetValue<int>() == 1 &&
              JsonSerializer.Serialize(profileReply) == JsonSerializer.Serialize(replayAfterUpgrade),
            "legacy full replies normalize from their own contents, replay without a write, and survive the next versioned mutation");
    }

    public static void VerifyBuiltInCommandRegistry(Action<bool, string> check)
    {
        using var root = new ContractTempDirectory("fixture-journal-registry-");
        var journal = new FixtureJournal(root.Path);
        var route = new ModelRoute("registry-provider", "model-v1");
        journal.SetCatalog([route]);

        var typedShadow = journal.Execute(new(StableCommandId(101), "/status",
            SaveProfile: new(null, new ProjectModelProfile(route, [route], route))));
        check(typedShadow.Message != "No fixture run." && typedShadow.ProfileHistory?.Length == 1,
            "typed commands take precedence over built-in text commands with matching text");

        var initialGoal = journal.Execute(new(StableCommandId(102), "/goal registry baseline"));
        var activeRunId = initialGoal.Run!.Id;
        var staleExpected = journal.Execute(new(StableCommandId(103), "/status", ExpectedRunId: Guid.NewGuid()));
        var replayGoal = journal.Execute(new(StableCommandId(102), "/status", ExpectedRunId: Guid.NewGuid()));
        check(staleExpected.Message.Contains("selected run changed", StringComparison.OrdinalIgnoreCase) &&
              replayGoal.Message == initialGoal.Message && replayGoal.Run?.Id == activeRunId,
            "receipt replay precedes stale ExpectedRunId checks while fresh stale commands are fenced");

        journal.Register(new RegisteredTextCommand("shadow-status", text => text == "/status",
            (_, run) => new("runtime-shadow-status", run)));
        journal.Register(new RegisteredTextCommand("shadow-doctor", text => text == "/doctor",
            (_, run) => new("runtime-shadow-doctor", run)));
        var shadowedStatus = journal.Execute(new(StableCommandId(104), "/status"));
        var shadowedDoctor = journal.Execute(new(StableCommandId(105), "/doctor"));
        check(shadowedStatus.Message == "runtime-shadow-status" && shadowedDoctor.Message == "runtime-shadow-doctor",
            "runtime registered commands shadow both fast and slow built-in commands");

        var parityJournal = new FixtureJournal(Path.Combine(root.Path, "parity"));
        var runCsvNoProject = parityJournal.Execute(new(StableCommandId(113), "/run-csv"));
        var runCsvLiveNoProject = parityJournal.Execute(new(StableCommandId(114), "/run-csv-live 1000 100"));
        var goalEmpty = parityJournal.Execute(new(StableCommandId(106), "/goal"));
        var goalStart = parityJournal.Execute(new(StableCommandId(107), "/goal parity run"));
        var plainDirection = parityJournal.Execute(new(StableCommandId(108), "focus on parity"));
        var unknownSlash = parityJournal.Execute(new(StableCommandId(109), "/definitely-unknown"));
        var modelsAll = parityJournal.Execute(new(StableCommandId(110), "/models"));
        var modelsInvalidTarget = parityJournal.Execute(new(StableCommandId(111), "/models not-a-target"));
        var modelSwitchMissing = parityJournal.Execute(new(StableCommandId(112), "/model planner missing/route"));
        var doctorArgs = parityJournal.Execute(new(StableCommandId(115), "/doctor extra"));
        var changesNoProject = parityJournal.Execute(new(StableCommandId(116), "/changes"));
        var changesTaskScope = parityJournal.Execute(new(StableCommandId(117), "/changes task:one"));
        check(goalEmpty.Message == "No active goal." &&
              goalStart.Message == "Goal" &&
              plainDirection.Message == "Direction recorded" &&
              unknownSlash.Message == "Use /help for available commands." &&
              !modelsAll.Message.StartsWith("Use /help", StringComparison.Ordinal) &&
              modelsInvalidTarget.Message == "Use /help for available commands." &&
              modelSwitchMissing.Message != "Use /help for available commands." &&
              runCsvNoProject.Message.Contains("Select a Git project", StringComparison.Ordinal) &&
              runCsvLiveNoProject.Message.Contains("Select a Git project", StringComparison.Ordinal) &&
              doctorArgs.Message == "Use /doctor without arguments." &&
              changesNoProject.Message == "Select a Git project to inspect changes." &&
              changesTaskScope.Message.Contains("task scopes are unsupported", StringComparison.Ordinal),
            "built-in command registry preserves exact matching and argument parity across fast, slow, and fallback commands");

        parityJournal.RegisterBuiltIn("ping-builtin", "diagnostics", text => text == "/ping-builtin",
            (id, _, run) => new($"pong:{id:N}", run));
        var pingCommand = new Command(StableCommandId(118), "/ping-builtin");
        var pingReply = parityJournal.Execute(pingCommand);
        var pingReplay = parityJournal.Execute(pingCommand);
        check(pingReply.Message == $"pong:{pingCommand.Id:N}" && pingReplay == pingReply,
            "a new built-in command executes and replays through registration alone");
    }

    private static Guid StableCommandId(int value) => Guid.ParseExact(value.ToString("x32"), "N");
}
