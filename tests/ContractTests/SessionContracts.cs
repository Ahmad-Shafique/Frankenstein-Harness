using System.Security.Cryptography;
using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class SessionContracts
{
    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        directory = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        // 1. Two runs with different projects, goals, and routes reusing sequence numbers 1..N.
        var routeA = new ModelRoute("alpha", "planner-v1");
        var routeB = new ModelRoute("beta", "planner-v2");
        var routeC = new ModelRoute("gamma", "planner-v3");
        var routeReviewer = new ModelRoute("beta", "reviewer-v2");
        var routeTask = new ModelRoute("gamma", "worker-v3");

        var connA = new ScriptedConnection(routeA.ConnectionId, routeA.ModelId, prompt => $"A:{prompt}", contextWindow: 4096, maxOutputTokens: 256);
        var connB = new ScriptedConnection(routeB.ConnectionId, routeB.ModelId, prompt => $"B:{prompt}", contextWindow: 4096, maxOutputTokens: 256);
        var connC = new ScriptedConnection(routeC.ConnectionId, routeC.ModelId, prompt => $"C:{prompt}", contextWindow: 4096, maxOutputTokens: 256);
        var connRev = new ScriptedConnection(routeReviewer.ConnectionId, routeReviewer.ModelId, prompt => $"R:{prompt}", contextWindow: 4096, maxOutputTokens: 256);
        var connTask = new ScriptedConnection(routeTask.ConnectionId, routeTask.ModelId, prompt => $"T:{prompt}", contextWindow: 4096, maxOutputTokens: 256);

        var catalog = new ModelCatalog();
        await catalog.RefreshAsync(connA);
        await catalog.RefreshAsync(connB);
        await catalog.RefreshAsync(connC);
        var router = new ModelRouter(catalog, [connA, connB, connC]);

        var projectA = new ProjectContext(Path.Combine(directory, "repo-alpha"), new string('1', 40), false);
        var projectB = new ProjectContext(Path.Combine(directory, "repo-beta"), new string('2', 40), false);

        var journalDir = Path.Combine(directory, "journal");
        var journal = new FixtureJournal(journalDir, coding: true);
        journal.SetCatalog([routeA, routeB, routeC, routeReviewer, routeTask]);
        journal.SaveWorkflow("alpha-release",
            [new PlannedTask("export", "Export billing CSV", [], "Billing CSV matches schema.")],
            new TokenBudget(20_000, 100),
            planner: routeA, worker: routeA, reviewer: routeA);
        journal.SaveWorkflow("beta-release",
            [new PlannedTask("export", "Build beta export", [], "Beta export passes checks.")],
            new TokenBudget(20_000, 100),
            planner: routeB, worker: routeB, reviewer: routeB);

        journal.Execute(new(Guid.NewGuid(), "", SelectProject: new(projectA.Root, "HEAD")), projectA);
        journal.StartWorkflow("alpha-release");
        var turns = new TrackedModelTurns(router, journal, new ProviderRunBounds(20_000, 256));
        var (actualA, turnA) = await turns.TurnAsync(routeA, "plan alpha", "planner", null);
        check(actualA == routeA && turnA.Text.StartsWith("A:", StringComparison.Ordinal) &&
              turnA.Text.Contains("plan alpha", StringComparison.Ordinal),
            "first run executes on its configured alpha route");
        journal.RecordCodingEvent("completed", terminal: true);

        var run1Before = journal.Snapshot()!;
        var run1Id = run1Before.Id;
        var run1CursorBefore = run1Before.Events.Length;
        var run1OpenBefore = journal.OpenSession(run1Id)!;
        check(run1OpenBefore.RunId == run1Id &&
              run1OpenBefore.Project == projectA &&
              run1OpenBefore.Goal == "alpha-release v1" &&
              run1OpenBefore.RouteDisplay == "alpha/planner-v1" &&
              run1OpenBefore.Cursor == run1CursorBefore,
            "first run records its project, goal, route, and cursor before archiving");

        // Start Run 2 on Project B (creates fresh run with sequence numbers starting at 1, archiving Run 1).
        journal.Execute(new(Guid.NewGuid(), "", SelectProject: new(projectB.Root, "HEAD")), projectB);
        var run2 = journal.StartWorkflow("beta-release");
        var run2Id = run2.Id;
        var (actualB, turnB) = await turns.TurnAsync(routeB, "plan beta", "planner", null);
        check(run2Id != run1Id && actualB == routeB &&
              turnB.Text.StartsWith("B:", StringComparison.Ordinal) &&
              turnB.Text.Contains("plan beta", StringComparison.Ordinal) &&
              journal.Snapshot()!.Events[0].Number == 1 && run1Before.Events[0].Number == 1,
            "second run starts on a different route and reuses sequence numbers starting at 1");

        // 2. Listing and filtering active and archived sessions.
        var listed = journal.Execute(new(Guid.NewGuid(), "/sessions"));
        check(listed.Sessions is { Sessions.Length: 2 } &&
              listed.Sessions.Sessions[0].RunId == run2Id && !listed.Sessions.Sessions[0].Archived &&
              listed.Sessions.Sessions[0].RouteDisplay == "beta/planner-v2" &&
              listed.Sessions.Sessions[1].RunId == run1Id && listed.Sessions.Sessions[1].Archived &&
              listed.Sessions.Sessions[1].RouteDisplay == "alpha/planner-v1",
            "listing sessions shows both active and archived runs with their routes");

        var filterByGoal = journal.Execute(new(Guid.NewGuid(), "/sessions alpha-release"));
        var filterByProject = journal.Execute(new(Guid.NewGuid(), "/sessions repo-beta"));
        var filterByProjectA = journal.Execute(new(Guid.NewGuid(), "/sessions repo-alpha"));
        check(filterByGoal.Sessions?.Sessions.Length == 1 && filterByGoal.Sessions.Sessions[0].RunId == run1Id &&
              filterByProject.Sessions?.Sessions.Length == 1 && filterByProject.Sessions.Sessions[0].RunId == run2Id &&
              filterByProjectA.Sessions?.Sessions.Length == 1 && filterByProjectA.Sessions.Sessions[0].RunId == run1Id,
            "sessions filter by goal and project path");

        // 3. Close/reopen journal and inspect Run 1 read-only with zero file mutation or new calls/actions.
        var journalFile = Path.Combine(journalDir, "fixture.json");
        var hashBeforeInspect = FileSha256(journalFile);
        var reopened = new FixtureJournal(journalDir, coding: true);
        reopened.SetCatalog([routeA, routeB, routeC, routeReviewer, routeTask]);

        var reopenedRun1Reply = reopened.Execute(new(Guid.NewGuid(), $"/session {run1Id:D}"));
        var reopenedRun1 = reopenedRun1Reply.Session!;
        var hashAfterInspect = FileSha256(journalFile);
        check(reopenedRun1.RunId == run1Id &&
              reopenedRun1.Goal == run1OpenBefore.Goal &&
              reopenedRun1.Project == run1OpenBefore.Project &&
              reopenedRun1.RouteDisplay == "alpha/planner-v1" &&
              reopenedRun1.RecordedRoute == routeA &&
              reopenedRun1.Cursor == run1CursorBefore &&
              reopenedRun1.Archived && reopenedRun1.ReadOnly &&
              reopenedRun1.AvailableRoutes.Length == 0 &&
              hashBeforeInspect == hashAfterInspect,
            "reopening an archived run preserves project, goal, run ID, route, and cursor read-only without writes");

        // 4. Per-run sequence replay across two runs reusing sequence numbers 1..N + reconnect without duplicates.
        var tracker = new SessionReplayTracker();
        var replay1First = reopened.ReplaySessionEvents(run1Id, tracker.CursorFor(run1Id));
        var applied1First = tracker.Apply(replay1First);
        var replay2First = reopened.ReplaySessionEvents(run2Id, tracker.CursorFor(run2Id));
        var applied2First = tracker.Apply(replay2First);
        check(applied1First.Length == run1CursorBefore &&
              applied2First.Length == reopened.Snapshot()!.Events.Length &&
              tracker.CursorFor(run1Id) == run1CursorBefore &&
              tracker.CursorFor(run2Id) == reopened.Snapshot()!.Events.Length,
            "per-run replay applies events independently even when both runs reuse sequence numbers");

        // Reconnect to Run 1 from saved cursor AND re-feed full Run 1 page -> zero duplicates!
        var replay1Reconnect = reopened.ReplaySessionEvents(run1Id, tracker.CursorFor(run1Id));
        var applied1Reconnect = tracker.Apply(replay1Reconnect);
        var applied1DuplicateFeed = tracker.Apply(replay1First);
        check(applied1Reconnect.Length == 0 && applied1DuplicateFeed.Length == 0 &&
              tracker.CursorFor(run1Id) == run1CursorBefore,
            "reconnecting to an archived run replays zero duplicate events without new calls or actions");

        // Advance Run 2 by one event and verify only Run 2 advances.
        reopened.RecordCodingEvent("beta progress checkpoint", target: "task:export");
        var replay2Next = reopened.ReplaySessionEvents(run2Id, tracker.CursorFor(run2Id));
        var applied2Next = tracker.Apply(replay2Next);
        check(applied2Next.Length == 1 && applied2Next[0].Text == "beta progress checkpoint" &&
              tracker.CursorFor(run1Id) == run1CursorBefore &&
              tracker.CursorFor(run2Id) == reopened.Snapshot()!.Events.Length,
            "advancing the active run replays only the missed event for that run ID");

        // Client token per-run replay works for both active and archived runs.
        var client = reopened.RegisterClient("desktop-s12");
        var clientRun1 = reopened.ClientEvents(client.Token, run1Id, 0);
        var clientRun2 = reopened.ClientEvents(client.Token, run2Id, reopened.Snapshot()!.Events.Length - 1);
        check(clientRun1.RunId == run1Id && clientRun1.Archived && clientRun1.Events.Length == run1CursorBefore &&
              clientRun2.RunId == run2Id && !clientRun2.Archived && clientRun2.Events.Length == 1,
            "registered client replays events per run ID for both archived and active runs");

        // 5. Archived session rejects writes (read-only fence).
        var writeToArchived = reopened.Execute(new(Guid.NewGuid(), "steer archived", ExpectedRunId: run1Id));
        var switchArchived = reopened.Execute(new(Guid.NewGuid(), "/model planner alpha/planner-v1", ExpectedRunId: run1Id));
        check(writeToArchived.Message.Contains("Archived sessions are read-only", StringComparison.Ordinal) &&
              switchArchived.Message.Contains("Archived sessions are read-only", StringComparison.Ordinal) &&
              reopened.OpenSession(run1Id)!.Cursor == run1CursorBefore,
            "archived history is read-only and refuses directions and model switches");

        // 6. Run-scoped model switching: queue, idempotent retry, next turn applies once, history preserved.
        var priorEventCount = reopened.Snapshot()!.Events.Length;
        var switchCommandId = Guid.NewGuid();
        var switchCommand = new Command(switchCommandId, "/model planner gamma/planner-v3", ExpectedRunId: run2Id);
        var switchedOnce = reopened.Execute(switchCommand);
        var switchedRetry = reopened.Execute(switchCommand);
        check(ReferenceEquals(switchedOnce, switchedRetry) &&
              reopened.Snapshot()!.Events.Count(item => item.Kind == "Model switch queued") == 1 &&
              reopened.Snapshot()!.Events.Length == priorEventCount + 1,
            "switching a role model is idempotent on retry of the same command ID");

        var reopenedTurns = new TrackedModelTurns(router, reopened, new ProviderRunBounds(20_000, 256));
        var (actualRouteAfterSwitch, turnAfterSwitch) = await reopenedTurns.TurnAsync(routeB, "next planner turn", "planner", null);
        check(actualRouteAfterSwitch == routeC &&
              turnAfterSwitch.Text.StartsWith("C:", StringComparison.Ordinal) &&
              turnAfterSwitch.Text.Contains("next planner turn", StringComparison.Ordinal) &&
              reopened.Snapshot()!.Id == run2Id &&
              reopened.Snapshot()!.Events.Count(item => item.Kind == "Model switch applied") == 1 &&
              reopened.Snapshot()!.Events.Length > priorEventCount &&
              reopened.OpenSession(run2Id)!.RouteDisplay == "gamma/planner-v3",
            "the next eligible turn uses the replacement route once while preserving the run and prior history");

        // Reviewer and task switch on the active coding run.
        var reviewerSwitch = reopened.Execute(new(Guid.NewGuid(), "/model reviewer beta/reviewer-v2", ExpectedRunId: run2Id));
        var taskSwitch = reopened.Execute(new(Guid.NewGuid(), "/model task:export gamma/worker-v3", ExpectedRunId: run2Id));
        var reviewerCatalog = new ModelCatalog();
        await reviewerCatalog.RefreshAsync(connRev);
        await reviewerCatalog.RefreshAsync(connTask);
        var roleRouter = new ModelRouter(reviewerCatalog, [connRev, connTask]);
        var roleTurns = new TrackedModelTurns(roleRouter, reopened, new ProviderRunBounds(20_000, 256));
        var (revRoute, revTurn) = await roleTurns.TurnAsync(routeB, "review diff", "reviewer", null);
        var (taskRoute, taskTurn) = await roleTurns.TurnAsync(routeB, "run export", "worker", "export");
        check(reviewerSwitch.Message.Contains("queued", StringComparison.Ordinal) &&
              taskSwitch.Message.Contains("queued", StringComparison.Ordinal) &&
              revRoute == routeReviewer && revTurn.Text.StartsWith("R:", StringComparison.Ordinal) &&
              taskRoute == routeTask && taskTurn.Text.StartsWith("T:", StringComparison.Ordinal),
            "reviewer and task targets accept configured replacement routes for their next turns");

        // 7. Reject stale switch after the active run changes.
        reopened.RecordCodingEvent("completed", terminal: true);
        var run3 = reopened.StartWorkflow("beta-release");
        var run3EventsBeforeStale = reopened.Snapshot()!.Events.Length;
        var staleSwitch = reopened.Execute(new(Guid.NewGuid(), "/model planner alpha/planner-v1", ExpectedRunId: run2Id));
        check(staleSwitch.Message.Contains("selected run changed", StringComparison.Ordinal) &&
              reopened.Snapshot()!.Id == run3.Id &&
              reopened.Snapshot()!.Events.Length == run3EventsBeforeStale &&
              reopened.OpenSession(run3.Id)!.Bindings.GetValueOrDefault("planner")?.Pending == null,
            "a stale model switch cannot alter the new active run after the run changes");

        // 8. Legacy unbound fixture (no bindings, no profile models, no attempts, no ArchivedSessions) displays "unknown".
        var legacyDir = Path.Combine(directory, "legacy");
        Directory.CreateDirectory(legacyDir);
        var legacyRunId = Guid.NewGuid();
        var legacyJson = JsonSerializer.Serialize(new
        {
            Run = new
            {
                Id = legacyRunId,
                Goal = "Legacy unbound goal",
                Steps = 4,
                Events = new[] { new { Number = 1, Kind = "Goal", Text = "Legacy unbound goal" } },
                Lifecycle = 0
            },
            Receipts = new Dictionary<string, object>()
        });
        File.WriteAllText(Path.Combine(legacyDir, "fixture.json"), legacyJson);
        var legacyJournal = new FixtureJournal(legacyDir, coding: false);
        var legacyList = legacyJournal.ListSessions();
        var legacyOpen = legacyJournal.OpenSession(legacyRunId);
        var legacyReply = legacyJournal.Execute(new(Guid.NewGuid(), $"/session {legacyRunId:D}"));
        check(legacyList.Sessions.Length == 1 &&
              legacyList.Sessions[0].RouteDisplay == "unknown" &&
              legacyList.Sessions[0].RecordedRoute == null &&
              legacyOpen != null &&
              legacyOpen.RouteDisplay == "unknown" &&
              legacyOpen.RecordedRoute == null &&
              legacyReply.Message.Contains("route unknown", StringComparison.Ordinal),
            "a legacy unbound fixture displays missing route information explicitly as unknown");
    }

    private static string FileSha256(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
}
