using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;
using System.Text.Json;

internal static class StaffingContracts
{
    public static void Run(Action<bool, string> check)
    {
        LinuxParityContracts.RecordCrossPlatformAssertions(check);
        var plan = Enumerable.Range(1, 4).SelectMany(chain => Chain($"chain-{chain}", 7)).ToArray();
        foreach (var (days, count, forecast) in new[] { (30, 1, 28), (15, 2, 14), (7, 4, 7) })
        {
            var recommendation = StaffingForecast.Recommend(plan, TimeSpan.FromDays(days));
            check(recommendation.Workers == count && recommendation.Duration == TimeSpan.FromDays(forecast) &&
                recommendation.MeetsDeadline == true &&
                (count == 1 || recommendation.NextLowerDuration > TimeSpan.FromDays(days)),
                $"four independent chains meet {days} days with the lowest forecast of {count} workers in {forecast} days");
        }

        check(StaffingForecast.Recommend(Chain("serial", 28), TimeSpan.FromDays(7)) is
            { Workers: 1, MeetsDeadline: false, Reason: "The deadline is shorter than the longest dependency chain." } serial &&
            serial.Duration == TimeSpan.FromDays(28), "a serial chain remains serial under an infeasible deadline");
        check(StaffingForecast.Recommend(plan, null) is { Workers: 2, MeetsDeadline: null } &&
            StaffingForecast.Recommend(plan, TimeSpan.FromDays(7), maximumWorkers: 2) is
                { Workers: 2, MeetsDeadline: false }, "no deadline uses useful parallelism and capacity bounds the forecast");
        check(StaffingForecast.Recommend(plan, TimeSpan.FromDays(7), maximumWorkers: 2,
                capacityReason: "Provider capacity limits this forecast to at most 2 workers.") is
                { Workers: 2, Duration: { } constrained, MeetsDeadline: false,
                    Reason: var capacityReason } && constrained == TimeSpan.FromDays(14) &&
                capacityReason.Contains("Provider capacity", StringComparison.Ordinal),
            "provider capacity constrains the earliest feasible staffing forecast and explains the limit");

        var shared = plan.Select(task => task with { ExclusiveResources = ["schema"] }).ToArray();
        check(StaffingForecast.Recommend(shared, TimeSpan.FromDays(7)) is { Workers: 1, MeetsDeadline: false } locked &&
            locked.Duration == TimeSpan.FromDays(28), "exclusive write resources prevent overlapping work");
        PlannedTask[] sameFile =
        [
            new("write", "Write source", [], "Verify write", 5, Files: ["src/one.cs"]),
            new("revise", "Revise source", [], "Verify revision", 5, Files: ["SRC/ONE.cs"])
        ];
        check(StaffingForecast.Recommend(sameFile, TimeSpan.FromMinutes(5)) is { Workers: 1, MeetsDeadline: false } fileLocked &&
            fileLocked.Duration == TimeSpan.FromMinutes(10), "forecast serializes declared files across case differences");
        var independent = Enumerable.Range(1, 21).Select(index => Chain($"single-{index}", 1)[0]).ToArray();
        check(StaffingForecast.Recommend(independent, TimeSpan.FromDays(1)) is { Workers: 11, MeetsDeadline: false } bounded &&
            bounded.Duration == TimeSpan.FromDays(2), "the earliest bounded forecast breaks ties toward fewer workers");
        check(StaffingForecast.Recommend([independent[0] with { EstimatedMinutes = null }], TimeSpan.FromDays(1)) is
            { Duration: null, MeetsDeadline: null }, "unknown effort does not turn into a delivery promise");
        check(StaffingForecast.Recommend([independent[0] with
            { EstimatedMinutes = StaffingForecast.MaximumTaskEstimateMinutes + 1 }], TimeSpan.FromDays(1)) is
            { Duration: null, MeetsDeadline: null }, "oversized effort does not overflow a delivery forecast");

        var reviewPlan = Enumerable.Range(1, 4)
            .Select(index => new PlannedTask($"review-{index}", "Finish and review the task", [],
                "The task check passes", EstimatedMinutes: 20, ReviewEstimatedMinutes: 10)).ToArray();
        var sharedProviderReview = StaffingForecast.Recommend(reviewPlan, TimeSpan.FromMinutes(40),
            maximumWorkers: 4, reviewsEnabled: true, maximumWorkerTurns: 2, maximumReviewerTurns: 2,
            maximumProviderTurns: 2);
        var separateProviderReview = StaffingForecast.Recommend(reviewPlan, TimeSpan.FromMinutes(30),
            maximumWorkers: 4, reviewsEnabled: true, maximumWorkerTurns: 2, maximumReviewerTurns: 2,
            maximumProviderTurns: 4);
        check(sharedProviderReview is { Workers: 2, Duration: { } sharedDuration, MeetsDeadline: true } &&
            sharedDuration == TimeSpan.FromMinutes(40) &&
            separateProviderReview is { Workers: 4, Duration: { } separateDuration, MeetsDeadline: true } &&
            separateDuration == TimeSpan.FromMinutes(30),
            "review phases share the provider cap when routes share a connection and overlap when providers differ");
        var serialReviewer = StaffingForecast.Recommend(reviewPlan, TimeSpan.FromMinutes(50),
            maximumWorkers: 4, reviewsEnabled: true, maximumWorkerTurns: 2, maximumReviewerTurns: 1,
            maximumProviderTurns: 3);
        check(serialReviewer is { Workers: 2, Duration: { } serialReviewDuration, MeetsDeadline: true } &&
            serialReviewDuration == TimeSpan.FromMinutes(50),
            "reviewer provider capacity serializes reviewer phases while workers continue in parallel");
        check(StaffingForecast.Recommend([reviewPlan[0] with { ReviewEstimatedMinutes = null }],
                TimeSpan.FromHours(1), reviewsEnabled: true) is
            { Duration: null, MeetsDeadline: null, Reason: var reviewUnknownReason } &&
            reviewUnknownReason.Contains("reviewer-effort estimates", StringComparison.Ordinal),
            "a configured reviewer with no review-effort split cannot produce a deadline promise");
        try
        {
            _ = new WorkQueue([reviewPlan[0] with { ReviewEstimatedMinutes = 21 }]);
            check(false, "review effort cannot exceed total task effort");
        }
        catch (ArgumentException)
        {
            check(true, "review effort cannot exceed total task effort");
        }
        try
        {
            _ = new WorkQueue([new("unstable id", "Implement a task", [], "Run its check")]);
            check(false, "task graph rejects unstable IDs");
        }
        catch (ArgumentException)
        {
            check(true, "task graph rejects unstable IDs");
        }
    }

    public static async Task VerifyProviderConcurrencyAsync(Action<bool, string> check)
    {
        var connection = new CapacityConnection("capacity-provider");
        var catalog = new ModelCatalog();
        await catalog.LoadAsync(connection, ["worker-a", "worker-b"], default);
        var router = new ModelRouter(catalog, [connection],
            [new ProviderConnection(connection.Id, "fixture", ["worker-a", "worker-b"], MaxConcurrentTurns: 2)]);
        var routes = new[] { new ModelRoute(connection.Id, "worker-a"), new ModelRoute(connection.Id, "worker-b") };
        var turns = Enumerable.Range(0, 8).Select(index => router.Bind(routes[index % routes.Length])($"request-{index}", default));
        await Task.WhenAll(turns);
        check(connection.Peak == 2 && connection.Peak <= 2,
            "provider capacity is shared across model routes and limits simultaneous turns");
    }

    private sealed class CapacityConnection(string id) : IModelConnection
    {
        private int active;
        private int peak;
        public string Id => id;
        public int Peak => Volatile.Read(ref peak);

        public Task<ModelPage> ListAsync(string? cursor, CancellationToken cancellationToken) =>
            Task.FromResult(new ModelPage([new(new(id, "worker-a"), "worker-a"), new(new(id, "worker-b"), "worker-b")], null));

        public async Task<ModelTurn> TurnAsync(string modelId, string input, CancellationToken cancellationToken)
        {
            var current = Interlocked.Increment(ref active);
            int observed;
            while (current > (observed = Volatile.Read(ref peak)) &&
                Interlocked.CompareExchange(ref peak, current, observed) != observed) { }
            try
            {
                await Task.Delay(25, cancellationToken);
                return new(input, Guid.NewGuid().ToString("N"));
            }
            finally { Interlocked.Decrement(ref active); }
        }
    }

    public static void VerifyPreRunWorkerControls(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory);
        Reply Send(string text, Guid? id = null) => journal.Execute(new(id ?? Guid.NewGuid(), text));
        check(Send("/workers").Workers is { Limit: 2, Staffing.Manual: false },
            "worker settings are queryable before the first run");
        check(Send("/workers 0").Message.Contains("integer from 1 through 20", StringComparison.Ordinal) &&
            Send("/workers 21").Message.Contains("integer from 1 through 20", StringComparison.Ordinal) &&
            Send("/workers 1.5").Message.Contains("integer from 1 through 20", StringComparison.Ordinal),
            "pre-run worker settings reject limits outside the integer range");

        var saveId = Guid.NewGuid();
        var saved = Send("/workers 3", saveId);
        var replay = Send("/workers 1", saveId);
        check(saved.Message == "Worker limit saved for the next run." &&
            saved.Workers is { Limit: 3, Staffing.Manual: true } && replay == saved,
            "manual worker limit saves an idempotent next-run preference");
        journal = new FixtureJournal(directory);
        check(journal.Execute(new(Guid.NewGuid(), "/workers")).Workers is { Limit: 3, Staffing.Manual: true },
            "next-run worker preference survives journal reopen");

        var launch = journal.Execute(new(Guid.NewGuid(), "/goal Start with the saved worker limit"));
        check(launch.Run?.Staffing is { Manual: true } &&
            journal.Execute(new(Guid.NewGuid(), "/workers")).Workers is { Limit: 3, Staffing.Manual: true },
            "a new run starts with the saved manual worker limit");
        check(journal.Execute(new(Guid.NewGuid(), "/workers auto")).Workers is { Limit: 2, Staffing.Manual: false },
            "Auto restores the default before a plan produces a forecast");
    }

    public static void VerifyRemainingEffortUpdates(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var plan = Enumerable.Range(1, 6)
            .Select(index => new PlannedTask($"job-{index}", "Complete the remaining work", [],
                "The project check verifies the result", EstimatedMinutes: 30 * 60)).ToArray();
        journal.SavePlan(plan);
        var queue = new WorkQueue(plan);
        journal.AttachQueue(queue);
        Reply Send(string text, Guid? id = null) => journal.Execute(new(id ?? Guid.NewGuid(), text));

        var deadline = Send("/deadline 3d");
        check(deadline.Workers is { Limit: 3, Staffing: { Manual: false, Recommendation.Workers: 3 } } &&
            queue.Occupancy.Limit == 3,
            "deadline forecast sizes admission for the current task effort");

        var workStarted = DateTimeOffset.UtcNow.AddHours(-10);
        foreach (var task in plan.Take(3))
            journal.RecordCodingEvent($"started {task.Id} base worktree", recordedAt: workStarted);
        var progress = Send("/status");
        check(progress.Plan?.Where(task => task.Id is "job-1" or "job-2" or "job-3")
                    .All(task => task.EstimatedMinutes == 1200) == true &&
            progress.Plan?.Where(task => task.Id is "job-4" or "job-5" or "job-6")
                    .All(task => task.EstimatedMinutes == 1800) == true &&
            progress.Workers?.Staffing?.Recommendation?.Duration == TimeSpan.FromHours(50),
            "active tasks draw elapsed effort down in the visible plan and deadline forecast");
        var versionBeforeEstimate = progress.Workers!.Staffing!.Version;

        var firstUpdateId = Guid.NewGuid();
        var firstUpdate = Send("/estimate task:job-1 1200", firstUpdateId);
        var replay = Send("/estimate task:job-1 999", firstUpdateId);
        check(firstUpdate == replay && journal.SavedPlan()?.Single(task => task.Id == "job-1").EstimatedMinutes == 1200 &&
            firstUpdate.Workers?.Staffing?.Version == versionBeforeEstimate + 1,
            "remaining-effort updates persist atomically and replay without applying a second value");

        foreach (var task in plan.Skip(1)) _ = Send($"/estimate task:{task.Id} 1200");
        var revised = Send("/status");
        check(revised.Plan?.All(task => task.EstimatedMinutes == 1200) == true &&
            revised.Workers is { Limit: 2, Staffing: { Manual: false, Recommendation: { Workers: 2, Duration: { } duration, MeetsDeadline: true } } } &&
            duration == TimeSpan.FromHours(60) && queue.Occupancy.Limit == 2 &&
            revised.Run?.Events.Count(item => item.Kind == "Task effort estimate") == plan.Length,
            "revised task effort updates the forecast and attached Auto queue limit");

        journal.RecordTaskPublication("job-1", new("fixture-ref", "base", "completed", directory));
        journal.MarkTaskPublished("job-1", "completed");
        var completed = Send("/estimate task:job-1 600");
        var invalid = Send("/estimate task:job-2 0");
        var excessive = Send("/estimate task:job-2 1000001");
        var unknown = Send("/estimate task:missing 600");
        check(completed.Message.Contains("already integrated", StringComparison.Ordinal) &&
            invalid.Message.Contains("1 and 1000000", StringComparison.Ordinal) &&
            excessive.Message.Contains("1 and 1000000", StringComparison.Ordinal) &&
            unknown.Message.Contains("not in the active plan", StringComparison.Ordinal) &&
            journal.SavedPlan()?.Single(task => task.Id == "job-1").EstimatedMinutes == 1200 &&
            Send("/status").Run?.Events.Count(item => item.Kind == "Task effort estimate") == plan.Length,
            "effort updates reject invalid, unknown, and already integrated tasks");

        _ = Send("/workers 4");
        foreach (var task in plan.Skip(1)) _ = Send($"/estimate task:{task.Id} 600");
        var pinned = Send("/status");
        check(pinned.Plan?.Where(task => task.Id != "job-1").All(task => task.EstimatedMinutes == 600) == true &&
            pinned.Workers is { Limit: 4, Staffing: { Manual: true, Recommendation.Workers: 1 } } &&
            queue.Occupancy.Limit == 4,
            "manual worker ownership stays pinned while revised remaining effort lowers the recommendation");
        var auto = Send("/workers auto");
        check(auto.Workers is { Limit: 1, Staffing.Manual: false } && queue.Occupancy.Limit == 1,
            "returning to Auto applies the latest remaining-effort recommendation");

        journal = new FixtureJournal(directory, coding: true);
        var restored = journal.Execute(new(Guid.NewGuid(), "/status"));
        var restoredEventCount = restored.Run!.Events.Length;
        var replayedUpdate = journal.Execute(new(firstUpdateId, "/estimate task:job-1 1"));
        var afterReplay = journal.Execute(new(Guid.NewGuid(), "/status"));
        check(restored.Plan?.Single(task => task.Id == "job-1").EstimatedMinutes == 1200 &&
            restored.Plan?.Where(task => task.Id != "job-1").All(task => task.EstimatedMinutes == 600) == true &&
            restored.Workers is { Limit: 1, Staffing: { Manual: false, Recommendation.Workers: 1 } } &&
            replayedUpdate.Message == firstUpdate.Message && afterReplay.Plan?.Single(task => task.Id == "job-1").EstimatedMinutes == 1200 &&
            afterReplay.Run?.Events.Length == restoredEventCount,
            "remaining effort, forecast, Auto ownership, and idempotent command receipts survive restart");

        var now = DateTimeOffset.UtcNow;
        var taskId = "clock-task";
        var approvalId = Guid.NewGuid();
        var actionId = Guid.NewGuid();
        RunEvent[] ClockEvents(params RunEvent[] events) =>
            [new(1, "Goal", "Track active effort", RecordedAt: now.AddHours(-10)), .. events];
        var nonApprovalAction = new ToolAction(actionId, Guid.NewGuid(), $"task:{taskId}", 0, Guid.NewGuid(),
            "write proposal", new string('A', 64));
        var nonApprovalRunId = nonApprovalAction.RunId;
        var noApprovalEvents = ClockEvents(
            new(2, "Coding", $"started {taskId} base worktree", RecordedAt: now.AddHours(-10)),
            new(3, "Tool intent", "write proposal", $"task:{taskId}", ActionId: actionId,
                RecordedAt: now.AddHours(-8)));
        check(RemainingEffortAt(Path.Combine(directory, "clock-no-approval"), taskId, nonApprovalRunId,
                    noApprovalEvents, [nonApprovalAction], now) == 1200,
            "a tool action without approval keeps accruing active effort");

        var approvedAction = new ToolAction(approvalId, Guid.NewGuid(), $"task:{taskId}", 0, Guid.NewGuid(),
            "write proposal", new string('B', 64), Approval: ApprovalDecision.Allowed);
        var approvalEvents = ClockEvents(
            new(2, "Coding", $"started {taskId} base worktree", RecordedAt: now.AddHours(-10)),
            new(3, "Tool intent", "write proposal", $"task:{taskId}", ActionId: approvalId,
                RecordedAt: now.AddHours(-8)),
            new(4, "Approval Allowed", "write proposal", $"task:{taskId}", ActionId: approvalId,
                RecordedAt: now.AddHours(-3)));
        check(RemainingEffortAt(Path.Combine(directory, "clock-approval"), taskId, approvedAction.RunId,
                    approvalEvents, [approvedAction], now) == 1500,
            "an approval wait suspends effort until the decision is recorded");

        var lifecycleRunId = Guid.NewGuid();
        var lifecycleEvents = ClockEvents(
            new(2, "Coding", $"started {taskId} base worktree", RecordedAt: now.AddHours(-10)),
            new(3, "Lifecycle", RunLifecycle.Paused.ToString(), RecordedAt: now.AddHours(-8)),
            new(4, "Lifecycle", RunLifecycle.Running.ToString(), RecordedAt: now.AddHours(-2)));
        check(RemainingEffortAt(Path.Combine(directory, "clock-lifecycle"), taskId, lifecycleRunId,
                    lifecycleEvents, [], now) == 1560,
            "run pause time is excluded and effort resumes with the run");

        var terminalRunId = Guid.NewGuid();
        var terminalEvents = ClockEvents(
            new(2, "Coding", $"started {taskId} base worktree", RecordedAt: now.AddHours(-14)),
            new(3, "Coding", "completed", RecordedAt: now.AddHours(-4)));
        check(RemainingEffortAt(Path.Combine(directory, "clock-terminal"), taskId, terminalRunId,
                    terminalEvents, [], now, steps: 20, lifecycle: RunLifecycle.Completed) == 1200,
            "terminal runs stop consuming estimated effort");

        var reviewedEvents = ClockEvents(
            new(2, "Coding", $"started {taskId} base worktree", RecordedAt: now.AddMinutes(-10)),
            new(3, "Worker candidate ready", "candidate", taskId, RecordedAt: now.AddMinutes(-5)),
            new(4, "Coding", $"review started {taskId} revision", taskId, RecordedAt: now.AddMinutes(-3)));
        var waitingForReviewEvents = reviewedEvents[..^1];
        var rejectedReviewEvents = ClockEvents(
            new(2, "Coding", $"started {taskId} base worktree", RecordedAt: now.AddMinutes(-10)),
            new(3, "Worker candidate ready", "candidate", taskId, RecordedAt: now.AddMinutes(-5)),
            new(4, "Coding", $"review started {taskId} revision", taskId, RecordedAt: now.AddMinutes(-3)),
            new(5, "Coding", $"review ended {taskId} revision rejected", taskId, RecordedAt: now.AddMinutes(-1)));
        var approvedReviewEvents = ClockEvents(
            new(2, "Coding", $"started {taskId} base worktree", RecordedAt: now.AddMinutes(-10)),
            new(3, "Worker candidate ready", "candidate", taskId, RecordedAt: now.AddMinutes(-5)),
            new(4, "Coding", $"review started {taskId} revision", taskId, RecordedAt: now.AddMinutes(-3)),
            new(5, "Coding", $"review ended {taskId} revision approved", taskId, RecordedAt: now.AddMinutes(-1)));
        var activeReview = ReviewedRemainingEffortAt(Path.Combine(directory, "review-clock-active"), taskId,
            reviewedEvents, now);
        var reviewWaiting = ReviewedRemainingEffortAt(Path.Combine(directory, "review-clock-waiting"), taskId,
            waitingForReviewEvents, now);
        var rejectedReview = ReviewedRemainingEffortAt(Path.Combine(directory, "review-clock-rejected"), taskId,
            rejectedReviewEvents, now);
        var approvedReview = ReviewedRemainingEffortAt(Path.Combine(directory, "review-clock-approved"), taskId,
            approvedReviewEvents, now);
        check(activeReview.EstimatedMinutes == 17 && activeReview.ReviewEstimatedMinutes == 17 &&
            reviewWaiting.EstimatedMinutes == 20 && reviewWaiting.ReviewEstimatedMinutes == 20 &&
            rejectedReview.EstimatedMinutes == 53 && rejectedReview.ReviewEstimatedMinutes == 18 &&
            approvedReview.EstimatedMinutes == 1 && approvedReview.ReviewEstimatedMinutes == 0,
            "review effort counts only after review starts, and a rejected candidate restores its worker effort");
        VerifyJournalReviewCapacity(Path.Combine(directory, "review-capacity-shared"),
            sharedProvider: true, check);
        VerifyJournalReviewCapacity(Path.Combine(directory, "review-capacity-distinct"),
            sharedProvider: false, check);
        VerifyReviewEstimateUpdates(Path.Combine(directory, "review-estimate-updates"), check);

        VerifyTaskInspection(Path.Combine(directory, "task-inspection"), check);
    }

    private static void VerifyTaskInspection(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var plan = new[]
        {
            new PlannedTask("candidate", "Prepare a reviewed change", [], "The candidate check passes", 45),
            new PlannedTask("blocked", "Use the reviewed change", ["candidate"], "The dependent check passes", 30),
            new PlannedTask("approval", "Write an approved proposal", [], "The proposal is accepted", 20),
            new PlannedTask("waiting", "Start after dispatch", [], "The task check passes", 15),
            new PlannedTask("done", "Publish the completed task", [], "The published revision exists", 10)
        };
        journal.SavePlan(plan);
        var route = new ModelRoute("inspection-provider", "worker-v1");
        journal.SetCatalog([route]);
        const string worktree = "C:/worktrees/candidate branch";
        journal.RecordCodingEvent("started candidate base worktree", recordedAt: DateTimeOffset.UtcNow.AddMinutes(-5));
        journal.RecordWorkerCandidate(new("candidate", "base", "candidate-commit", worktree));

        var attempt = journal.BeginBoundAttempt(route, "worker", "approval");
        journal.MarkInvoked(attempt.Id);
        journal.FinishAttempt(attempt.Id, AttemptOutcome.Succeeded, new ModelTurn("proposal", "approval-request"));
        journal.BeginAction("task:approval", "approval-request", "write proposal", new string('A', 64),
            workspacePath: "C:/worktrees/approval", requireApproval: true);
        journal.RecordTaskPublication("done", new("fixture-ref", "base", "done-commit", directory));
        journal.MarkTaskPublished("done", "done-commit");

        var eventsBeforeReads = journal.Execute(new(Guid.NewGuid(), "/status")).Run!.Events.Length;
        var list = journal.Execute(new(Guid.NewGuid(), "/tasks"));
        var candidate = journal.Execute(new(Guid.NewGuid(), "/task candidate"));
        var approval = journal.Execute(new(Guid.NewGuid(), "/task approval"));
        var missing = journal.Execute(new(Guid.NewGuid(), "/task missing"));
        var syntax = journal.Execute(new(Guid.NewGuid(), "/task"));
        var eventsAfterReads = journal.Execute(new(Guid.NewGuid(), "/status")).Run!.Events.Length;

        check(list.Message.Contains("candidate · Candidate ready", StringComparison.Ordinal) &&
            list.Message.Contains("blocked · Blocked by candidate · depends on candidate", StringComparison.Ordinal) &&
            list.Message.Contains("approval · Approval pending", StringComparison.Ordinal) &&
            list.Message.Contains("waiting · Waiting", StringComparison.Ordinal) &&
            list.Message.Contains("done · Integrated", StringComparison.Ordinal) &&
            list.Plan?.Length == plan.Length,
            "/tasks shows task states, dependencies, estimates, and integration status");
        check(candidate.Message.Contains("candidate-commit", StringComparison.Ordinal) &&
            candidate.Message.Contains(worktree, StringComparison.Ordinal) &&
            candidate.Message.Contains("candidate awaits integration publication", StringComparison.Ordinal) &&
            candidate.Message.Contains("Remaining estimate: ", StringComparison.Ordinal),
            "/task reports candidate evidence, remaining effort, and integration blocker");
        check(approval.Message.Contains("inspection-provider/worker-v1", StringComparison.Ordinal) &&
            approval.Message.Contains("Worktree: C:/worktrees/approval", StringComparison.Ordinal) &&
            approval.Message.Contains("approval pending for write proposal", StringComparison.Ordinal) &&
            approval.Message.Contains("Approval pending", StringComparison.Ordinal),
            "/task reports the worker route, worktree, and pending approval blocker");
        check(missing.Message.Contains("not in the active plan", StringComparison.Ordinal) &&
            syntax.Message == "Use /task <id>." && eventsBeforeReads == eventsAfterReads,
            "task inspection handles missing IDs and syntax without changing the journal");

        var empty = new FixtureJournal(Path.Combine(directory, "empty"), coding: true)
            .Execute(new(Guid.NewGuid(), "/tasks"));
        check(empty.Message == "No saved task plan.", "/tasks explains when no plan has been saved");
    }

    private static int RemainingEffortAt(string directory, string taskId, Guid runId, RunEvent[] events,
        ToolAction[] actions, DateTimeOffset now, int steps = 0, RunLifecycle lifecycle = RunLifecycle.Running)
    {
        var startedAt = events.First(item => item.Kind == "Coding" && item.Text.StartsWith($"started {taskId} ",
            StringComparison.Ordinal)).RecordedAt!.Value;
        var task = new PlannedTask(taskId, "Finish the task", [], "The task check passes", EstimatedMinutes: 1800);
        var run = new FixtureRun(runId, "Track task effort", steps, events, lifecycle,
            Staffing: new(startedAt));
        var state = new FixtureJournal.State(run, [], Actions: actions, Plan: [task]);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "fixture.json"), JsonSerializer.Serialize(state));
        var reply = new FixtureJournal(directory, coding: true).Execute(new(Guid.NewGuid(), "/status"));
        return reply.Plan!.Single(item => item.Id == taskId).EstimatedMinutes!.Value;
    }

    private static PlannedTask ReviewedRemainingEffortAt(string directory, string taskId, RunEvent[] events,
        DateTimeOffset now)
    {
        var startedAt = events.First(item => item.Kind == "Coding" && item.Text.StartsWith($"started {taskId} ",
            StringComparison.Ordinal)).RecordedAt!.Value;
        var worker = new ModelRoute("worker-provider", "worker-v1");
        var reviewer = new ModelRoute("review-provider", "reviewer-v1");
        var run = new FixtureRun(Guid.NewGuid(), "Track reviewed task effort", 0, events,
            Models: new ProjectModelProfile(Workers: [worker], Reviewer: reviewer), Staffing: new(startedAt));
        var task = new PlannedTask(taskId, "Finish and review the task", [], "The task check passes",
            EstimatedMinutes: 60, ReviewEstimatedMinutes: 20);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "fixture.json"),
            JsonSerializer.Serialize(new FixtureJournal.State(run, [], Plan: [task])));
        var reply = new FixtureJournal(directory, coding: true).Execute(new(Guid.NewGuid(), "/status"));
        return reply.Plan!.Single(item => item.Id == taskId);
    }

    private static void VerifyJournalReviewCapacity(string directory, bool sharedProvider,
        Action<bool, string> check)
    {
        string[] workerModels = sharedProvider ? ["worker-v1", "review-v1"] : ["worker-v1"];
        var workerProvider = new ProviderConnection("worker-provider", "fixture", workerModels,
            MaxConcurrentTurns: 2);
        var reviewerProvider = sharedProvider ? workerProvider :
            new ProviderConnection("review-provider", "fixture", ["reviewer-v1"], MaxConcurrentTurns: 2);
        var workerRoute = new ModelRoute(workerProvider.Id, "worker-v1");
        var reviewerRoute = new ModelRoute(reviewerProvider.Id,
            sharedProvider ? "review-v1" : "reviewer-v1");
        ProviderConnection[] providers = sharedProvider ? [workerProvider] : [workerProvider, reviewerProvider];
        var now = DateTimeOffset.UtcNow;
        var run = new FixtureRun(Guid.NewGuid(), "Forecast reviewed work", 0,
            [new(1, "Goal", "Forecast reviewed work", RecordedAt: now)],
            Models: new ProjectModelProfile(Workers: [workerRoute], Reviewer: reviewerRoute),
            RunProviders: providers, Staffing: new(now, Deadline: now.AddMinutes(sharedProvider ? 45 : 35)));
        var plan = Enumerable.Range(1, 4).Select(index => new PlannedTask($"review-{index}",
            "Finish and review the task", [], "The task check passes", EstimatedMinutes: 20,
            ReviewEstimatedMinutes: 10)).ToArray();
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "fixture.json"),
            JsonSerializer.Serialize(new FixtureJournal.State(run, [], Plan: plan)));
        var status = new FixtureJournal(directory, coding: true).Execute(new(Guid.NewGuid(), "/status"));
        var forecast = status.Workers?.Staffing?.Recommendation;
        if (sharedProvider)
            check(forecast is { Workers: 2, Duration: { } duration, MeetsDeadline: true } &&
                duration == TimeSpan.FromMinutes(40) && forecast.Reason.Contains("at most 2 concurrent turns", StringComparison.Ordinal),
                "journal forecasts count a provider shared by workers and reviewer once");
        else
            check(forecast is { Workers: 4, Duration: { } duration, MeetsDeadline: true } &&
                duration == TimeSpan.FromMinutes(30) && forecast.Reason.Contains("worker turns", StringComparison.Ordinal) &&
                forecast.Reason.Contains("review turns", StringComparison.Ordinal),
                "journal forecasts use separate worker and reviewer provider capacities");
    }

    private static void VerifyReviewEstimateUpdates(string directory, Action<bool, string> check)
    {
        var worker = new ModelRoute("review-command-worker", "worker-v1");
        var reviewer = new ModelRoute("review-command-reviewer", "reviewer-v1");
        var now = DateTimeOffset.UtcNow;
        var run = new FixtureRun(Guid.NewGuid(), "Revise reviewer effort", 0,
            [new(1, "Goal", "Revise reviewer effort", RecordedAt: now)],
            Models: new ProjectModelProfile(Workers: [worker], Reviewer: reviewer), Staffing: new(now));
        var task = new PlannedTask("estimate-review", "Implement and review the task", [],
            "The task check passes", EstimatedMinutes: 40, ReviewEstimatedMinutes: 10);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "fixture.json"),
            JsonSerializer.Serialize(new FixtureJournal.State(run, [], Plan: [task])));
        var journal = new FixtureJournal(directory, coding: true);
        var commandId = Guid.NewGuid();
        var updated = journal.Execute(new(commandId, "/estimate-review task:estimate-review 15"));
        var replay = journal.Execute(new(commandId, "/estimate-review task:estimate-review 18"));
        var belowReview = journal.Execute(new(Guid.NewGuid(), "/estimate task:estimate-review 14"));
        var aboveTotal = journal.Execute(new(Guid.NewGuid(), "/estimate-review task:estimate-review 41"));
        var invalid = journal.Execute(new(Guid.NewGuid(), "/estimate-review task:estimate-review 0"));
        var missing = journal.Execute(new(Guid.NewGuid(), "/estimate-review task:missing 10"));
        var resetId = Guid.NewGuid();
        var reset = journal.Execute(new(resetId, "/estimate-review task:estimate-review 10"));
        var restored = new FixtureJournal(directory, coding: true);
        var noReviewerRun = run with { Id = Guid.NewGuid(), Models = new ProjectModelProfile(Workers: [worker]) };
        var noReviewerDirectory = Path.Combine(directory, "no-reviewer");
        Directory.CreateDirectory(noReviewerDirectory);
        File.WriteAllText(Path.Combine(noReviewerDirectory, "fixture.json"),
            JsonSerializer.Serialize(new FixtureJournal.State(noReviewerRun, [], Plan: [task])));
        var noReviewer = new FixtureJournal(noReviewerDirectory, coding: true)
            .Execute(new(Guid.NewGuid(), "/estimate-review task:estimate-review 5"));

        check(updated.Plan?.Single().EstimatedMinutes == 40 && updated.Plan.Single().ReviewEstimatedMinutes == 15 &&
            replay == updated && journal.SavedPlan()?.Single().ReviewEstimatedMinutes == 10 &&
            restored.SavedPlan()?.Single().ReviewEstimatedMinutes == 10 &&
            restored.Snapshot()?.Events.Count(item => item.Kind == "Task review effort estimate") == 2 &&
            reset.Message.Contains("Updated estimate-review remaining review effort", StringComparison.Ordinal),
            "/estimate-review updates the reviewer subset, saves a new baseline, and replays durably");
        check(belowReview.Message.Contains("cannot be lower than its 15-minute review estimate", StringComparison.Ordinal) &&
            aboveTotal.Message.Contains("cannot exceed its 40-minute total estimate", StringComparison.Ordinal) &&
            invalid.Message.Contains("between 1 and 1000000", StringComparison.Ordinal) &&
            missing.Message.Contains("not in the active plan", StringComparison.Ordinal) &&
            noReviewer.Message.Contains("A reviewer is not configured", StringComparison.Ordinal),
            "/estimate-review validates totals, task identity, syntax, and reviewer configuration");
    }

    public static void VerifyOwnership(string directory, Action<bool, string> check)
    {
        var start = new DateTimeOffset(2028, 1, 31, 10, 0, 0, TimeSpan.Zero);
        check(DeliveryDeadline.TryResolve("1mo", start, TimeZoneInfo.Utc, out var month) &&
            month == new DateTimeOffset(2028, 2, 29, 10, 0, 0, TimeSpan.Zero),
            "relative deadline uses a local calendar month");

        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var plan = Enumerable.Range(1, 4).SelectMany(chain => Chain($"chain-{chain}", 7))
            .Select(task => task with { EstimatedMinutes = 23 * 60 }).ToArray();
        journal.SavePlan(plan);
        var queue = new WorkQueue(plan);
        journal.AttachQueue(queue);
        Reply Send(string text, Guid? id = null) => journal.Execute(new(id ?? Guid.NewGuid(), text));
        check(Send("/deadline 15d").Workers is { Limit: 2, Staffing: { Manual: false, Recommendation.Workers: 2 } } &&
            Send("/deadline 7d").Workers is { Limit: 4, Staffing: { Manual: false, Recommendation.Workers: 4 } } &&
            Enumerable.Range(0, 4).All(_ => queue.ClaimTask() != null), "deadline changes the Auto limit and actual queue admission");

        var pinId = Guid.NewGuid();
        var pinned = Send("/workers 2", pinId);
        check(pinned.Workers is { Limit: 2, Active: 4, Draining: true, Staffing.Manual: true } &&
            queue.ClaimTask() == null && Send("/workers auto", pinId) == pinned &&
            Send("/deadline 6d").Workers is { Limit: 2, Staffing: { Manual: true, Recommendation.Workers: 4 } },
            "manual ownership drains workers and wins over revised forecasts and replay");

        journal = new FixtureJournal(directory, coding: true);
        var reopened = Send("/status").Workers!;
        check(reopened is { Limit: 2, Staffing: { Manual: true, Recommendation.Workers: 4 } } &&
            DeliveryDeadline.TryResolve("6d", reopened.Staffing!.StartedAt, TimeZoneInfo.Local, out var persistedTarget) &&
            reopened.Staffing.Deadline == persistedTarget,
            "deadline and manual ownership survive restart");
        queue = new WorkQueue(plan);
        journal.AttachQueue(queue);
        check(Send("/workers auto").Workers is { Limit: 4, Staffing.Manual: false } &&
            Enumerable.Range(0, 4).All(_ => queue.ClaimTask() != null), "returning to Auto restores admission using the saved plan");

        var runId = journal.Snapshot()!.Id;
        var stale = journal.Execute(new(Guid.NewGuid(), "/deadline none", ExpectedRunId: Guid.NewGuid()));
        check(stale.Message.Contains("selected run changed", StringComparison.Ordinal) &&
            journal.Snapshot()?.Staffing?.Deadline == reopened.Staffing?.Deadline,
            "a stale planning window cannot edit another run");
        var command = new Command(Guid.NewGuid(), "", LoadPlanningSkill: new(runId, "Method.md", "Estimate in minutes."));
        var skill = journal.Execute(command).Run!.Policy!.Skill!;
        Send("/planning instructions Prefer smaller tasks.");
        journal = new FixtureJournal(directory, coding: true);
        var policy = Send("/planning").Run!.Policy!;
        check(policy is { Revision: 2, Instructions: "Prefer smaller tasks." } &&
            policy.Skill == skill && skill.Sha256.Length == 64 && journal.Execute(command).Run?.Policy?.Revision == 1 &&
            Send("/planning unload").Run?.Policy is { Revision: 3, Skill: null, Instructions: "Prefer smaller tasks." } &&
            Send("/planning reset").Run?.Policy is { Revision: 4, Skill: null, Instructions: null },
            "planning skill and directions persist and reset independently with replay");
    }

    public static void VerifyProgress(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        PlannedTask[] plan =
        [
            new("format", "Shared schema", [], "Verify header", 5),
            new("export", "Write CSV", ["format"], "Verify export", 10),
            new("import", "Read CSV", ["format"], "Verify import", 10)
        ];
        WorkerStatus Status() => journal.Execute(new(Guid.NewGuid(), "/status")).Workers!;
        journal.SavePlan(plan);
        var queue = new WorkQueue(plan);
        journal.AttachQueue(queue);
        var format = new VerifiedIntegration("fixture-ref", "base", "format", directory);
        journal.RecordFormatIntent(format);
        check(Status().Staffing?.Recommendation?.Duration == TimeSpan.FromMinutes(15),
            "an integration intent leaves the original forecast intact");
        journal.MarkFormatPublished("format");
        var afterFormat = Status();
        journal.MarkFormatPublished("format");
        check(afterFormat is { Limit: 2, Staffing.Recommendation.Workers: 2 } &&
            afterFormat.Staffing!.Recommendation!.Duration == TimeSpan.FromMinutes(10) &&
            Status().Staffing?.Version == afterFormat.Staffing.Version,
            "published prerequisites shorten the forecast and replay adds no decision");

        journal.RecordTaskPublication("export", format with { Candidate = "export" });
        journal.MarkTaskPublished("export", "export");
        check(Status() is { Limit: 1, Staffing.Recommendation.Workers: 1 } && queue.Occupancy.Limit == 1,
            "publication shrinks the effective Auto limit through the attached queue");
        journal.Execute(new(Guid.NewGuid(), "/workers 3"));
        journal.RecordTaskPublication("import", format with { Candidate = "import" });
        journal.MarkTaskPublished("import", "import");
        journal = new FixtureJournal(directory, coding: true);
        check(Status() is { Limit: 3, Staffing: { Manual: true, Recommendation.Workers: 1 } } done &&
            done.Staffing!.Recommendation!.Duration == TimeSpan.Zero,
            "publication preserves a manual pin and persists zero remaining work");
    }

    public static async Task VerifyPlannerFenceAsync(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory);
        journal.StartCoding();
        journal.Execute(new(Guid.NewGuid(), "/steer planner Preserve the shared interface."));
        var requests = 0;
        var connection = new ScriptedConnection("fixture", "planner", input =>
        {
            using var document = JsonDocument.Parse(input);
            var planning = document.RootElement.GetProperty("planning");
            requests++;
            if (requests == 1)
            {
                if (planning.GetProperty("policyRevision").GetInt64() != 0)
                    throw new InvalidOperationException("Expected the original planning policy.");
                journal.Execute(new(Guid.NewGuid(), "/planning instructions Use the revised estimate."));
            }
            else if (planning.GetProperty("userInstructions").GetString() != "Use the revised estimate.")
                throw new InvalidOperationException("Replacement plan did not receive the updated policy.");
            if (requests == 2)
                journal.Execute(new(Guid.NewGuid(), "/steer planner Keep checks local."));
            var expectedDirections = requests < 3 ? 1 : 2;
            if (document.RootElement.GetProperty("direction").GetArrayLength() != expectedDirections)
                throw new InvalidOperationException("Replacement plan lost an undelivered direction.");
            return JsonSerializer.Serialize(new PlannedTask[]
            {
                new("edit", "Edit the fixture", [], "Verify the fixture", requests == 1 ? 50 : 10)
            });
        });
        var catalog = new ModelCatalog();
        await catalog.RefreshAsync(connection);
        var route = new ModelRoute(connection.Id, "planner");
        journal.SetCatalog([route]);
        var turns = new TrackedModelTurns(new ModelRouter(catalog, [connection]), journal);
        var plan = await ModelPlanner.PlanAsync(turns, route, () => journal.Snapshot()!.Goal, _ => { },
            text => journal.RecordCodingEvent(text), pending: () => journal.Pending("planner"),
            snapshot: journal.Snapshot, accept: journal.TryAcceptPlan);
        var persisted = new FixtureJournal(directory);
        check(requests == 3 && plan.Single().EstimatedMinutes == 10 &&
            persisted.SavedPlan()?.Single().EstimatedMinutes == 10 &&
            persisted.Snapshot()?.Events.Count(item => item.Kind == "Plan accepted") == 1 &&
            persisted.Snapshot()?.Events.Count(item => item.Text == "plan superseded by updated run inputs") == 2,
            "in-flight policy and steering changes supersede outdated plans before acceptance");
        var events = persisted.Snapshot()!.Events;
        var accepted = events.Single(item => item.Kind == "Plan accepted");
        var delivered = events.Where(item => item.Kind == "Direction delivered").ToArray();
        check(persisted.Pending("planner").Length == 0 && delivered.Length == 2 && accepted.RequestId != null &&
            delivered.All(item => item.RequestId == accepted.RequestId && item.Number < accepted.Number),
            "only the accepted planner request acknowledges both steering messages after reopen");
    }

    public static async Task VerifyProjectPlanningAsync(string directory, string repository, Action<bool, string> check)
    {
        Console.WriteLine("project plan fixture: resolve committed base");
        var basis = await CodingRun.Git(repository, "rev-parse", "HEAD");
        var project = new ProjectContext(repository, basis, HasLocalEdits: true);
        var route = new ModelRoute("project-planner", "planning-v1");
        var provider = new ProviderConnection(route.ConnectionId, "fixture-credential", [route.ModelId], MaxConcurrentTurns: 1);
        var attempts = 0;
        var connection = new ScriptedConnection(route.ConnectionId, route.ModelId, input =>
        {
            var normalizedInput = string.Join(' ', input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (!normalizedInput.Contains("Include expected setup, review, provider throttling, acceptance checks, integration, and coordination effort in that estimate.",
                    StringComparison.Ordinal) ||
                !normalizedInput.Contains("ReviewEstimatedMinutes as the reviewer effort portion included in EstimatedMinutes; do not add it again.",
                    StringComparison.Ordinal) ||
                !normalizedInput.Contains("Avoid splitting tightly coupled work when its setup, merge, or review overhead exceeds the time saved.",
                    StringComparison.Ordinal))
                throw new InvalidOperationException("Project planner did not receive the complete effort and coordination estimate guidance.");
            var jsonStart = input.IndexOf('{');
            using var document = JsonDocument.Parse(input[jsonStart..]);
            var context = document.RootElement;
            attempts++;
            if (context.GetProperty("goal").GetString() != "Plan repository tooling" ||
                context.GetProperty("project").GetProperty("baseCommit").GetString() != basis ||
                !context.GetProperty("project").GetProperty("hasUncommittedCheckoutChanges").GetBoolean() ||
                context.GetProperty("project").GetProperty("checkoutChangesIncluded").GetBoolean() ||
                !context.GetProperty("project").GetProperty("files").EnumerateArray()
                    .Any(file => file.GetString() == "people.csv"))
                throw new InvalidOperationException("Project planning lost its committed project context.");
            if (attempts == 1)
            {
                if (context.GetProperty("validationError").GetString() != null)
                    throw new InvalidOperationException("The initial planner turn unexpectedly received repair feedback.");
                return JsonSerializer.Serialize(new[]
                {
                    new PlannedTask("broken", "Create an API", ["missing"], "Build the API", 10)
                });
            }

            var planning = context.GetProperty("planning");
            var skill = planning.GetProperty("skill");
            if (!context.GetProperty("validationError").GetString()!.Contains("Unknown prerequisite missing", StringComparison.Ordinal) ||
                context.GetProperty("direction").GetArrayLength() != 1 ||
                skill.GetProperty("Markdown").GetString() != "Estimate in hours." ||
                planning.GetProperty("userInstructions").GetString() != "Keep the first milestone offline.")
                throw new InvalidOperationException("Plan repair omitted validation, policy, or queued direction.");

            return JsonSerializer.Serialize(new[]
            {
                new PlannedTask("contract", "Define the API contract", [], "Validate the schema fixture", 30,
                    Files: ["people.csv"], ReviewEstimatedMinutes: 5),
                new PlannedTask("api", "Implement the API", ["contract"], "Run API contract checks", 90,
                    Files: ["people.csv"], ReviewEstimatedMinutes: 15),
                new PlannedTask("web", "Build the web client", ["contract"], "Run the UI checks", 120,
                    Files: ["people.csv"], ReviewEstimatedMinutes: 20),
                new PlannedTask("coverage", "Verify the integrated flow", ["api", "web"], "Run the end-to-end suite", 30,
                    Files: ["people.csv"], ReviewEstimatedMinutes: 5)
            });
        });

        var journal = new FixtureJournal(directory);
        Console.WriteLine("project plan fixture: save project and planner profile");
        var fixtureRoutes = CsvCodingFixture.AvailableRoutes(projectLaunch: true);
        journal.SetCatalog(fixtureRoutes);
        journal.SaveProvider(Guid.NewGuid(), provider);
        journal.Execute(new(Guid.NewGuid(), "", new(repository, basis)), project);
        journal.Execute(new(Guid.NewGuid(), "", SaveProfile: new(project,
            new ProjectModelProfile(route, [route], route))));
        Console.WriteLine("project plan fixture: launch and queue policy and steering");
        var launchId = Guid.NewGuid();
        var launch = journal.Execute(new(launchId, "/plan-project Plan repository tooling"));
        var replay = journal.Execute(new(launchId, "/plan-project Plan repository tooling"));
        var run = launch.Run ?? throw new InvalidOperationException(launch.Message);
        journal.Execute(new(Guid.NewGuid(), "", LoadPlanningSkill: new(run.Id, "Planning.md", "Estimate in hours.")));
        journal.Execute(new(Guid.NewGuid(), "/planning instructions Keep the first milestone offline.", ExpectedRunId: run.Id));
        journal.Execute(new(Guid.NewGuid(), "/steer planner Keep the API contract stable.", ExpectedRunId: run.Id));

        Console.WriteLine("project plan fixture: inventory base and request plan");
        var accepted = await ProjectPlanningWorkflow.RunAsync(run, journal, _ => connection, default);
        Console.WriteLine("project plan fixture: reopen accepted plan");
        var persisted = new FixtureJournal(directory);
        var events = persisted.Snapshot()!.Events;
        var acceptance = events.Single(item => item.Kind == "Plan accepted");
        var delivered = events.Single(item => item.Kind == "Direction delivered");
        var plan = persisted.SavedPlan()!;
        check(run.ProjectPlanning && replay.Run?.Id == run.Id && attempts == 2 && accepted.Length == 4 &&
            plan.Select(task => task.Id).SequenceEqual(["contract", "api", "web", "coverage"]) &&
            plan.All(task => task.ReviewEstimatedMinutes is { } review && task.EstimatedMinutes is { } total &&
                review > 0 && review <= total) &&
            plan.Single(task => task.Id == "coverage").Prerequisites.ToHashSet().SetEquals(["api", "web"]),
            "a configured project planner repairs and accepts a variable dependency graph");
        check(acceptance.RequestId == delivered.RequestId && delivered.Number < acceptance.Number &&
            persisted.Pending("planner").Length == 0 && persisted.Snapshot() is { Lifecycle: RunLifecycle.Running, ProjectPlanning: true, ProjectExecution: false } &&
            persisted.Snapshot()!.Policy is { Revision: 2, Skill.Sha256.Length: 64,
                Instructions: "Keep the first milestone offline." },
            "project plan, policy snapshot, steering receipt, and resumable state survive journal reopen");
        var status = persisted.Execute(new(Guid.NewGuid(), "/status"));
        check(status.Plan?.Length == 4 && status.Run?.Project?.BaseCommit == basis &&
            status.Run.Events.Any(item => item.Kind == "Plan accepted"),
            "project plan is available to the dashboard status view");
        check(status.Run?.RunProviders?.Single().MaxConcurrentTurns == 1 &&
            status.Workers?.Staffing?.Recommendation is { Workers: 1, Reason: var providerReason } &&
            providerReason.Contains("Provider capacity limits", StringComparison.Ordinal),
            "the run snapshot limits Auto staffing to the saved worker provider capacity");

        var priorRevision = persisted.CurrentPlanRevision();
        var completedContract = plan.Single(task => task.Id == "contract");
        persisted.RecordTaskPublication("contract", new("fixture-project-ref", "base", "contract-commit", directory));
        persisted.MarkTaskPublished("contract", "contract-commit");
        persisted.Execute(new(Guid.NewGuid(), "/planning instructions Apply the new offline-first method to remaining tasks.",
            ExpectedRunId: run.Id));
        persisted.Execute(new(Guid.NewGuid(), "/steer planner Keep the accepted API contract unchanged.", ExpectedRunId: run.Id));
        var revisedTasks = new[]
        {
            new PlannedTask("api-v2", "Implement the API against the accepted contract", ["contract"],
                "Run the API contract checks", 75, Files: ["people.csv"], ReviewEstimatedMinutes: 15),
            new PlannedTask("web-v2", "Implement the client against the accepted contract", ["contract"],
                "Run the client checks", 100, Files: ["people.csv"], ReviewEstimatedMinutes: 20),
            new PlannedTask("coverage-v2", "Verify the revised integrated flow", ["api-v2", "web-v2"],
                "Run the end-to-end suite", 30, Files: ["people.csv"], ReviewEstimatedMinutes: 5)
        };
        var revisionAccepted = persisted.TryAcceptPlanRevision(persisted.Snapshot()!, plan, priorRevision,
            revisedTasks, persisted.Pending("planner"), "revision-request");
        var revisedJournal = new FixtureJournal(directory);
        var revisedPlan = revisedJournal.SavedPlan()!;
        var preservedContract = revisedPlan.Single(task => task.Id == "contract");
        var rejectedStaleRevision = revisedJournal.TryAcceptPlanRevision(revisedJournal.Snapshot()!, plan, priorRevision,
            revisedTasks, [], "stale-revision-request");
        check(revisionAccepted && !rejectedStaleRevision && revisedJournal.CurrentPlanRevision() == priorRevision + 1 &&
            revisedJournal.CurrentPlanPolicyRevision() == 3 && revisedPlan.Length == 4 &&
            preservedContract.Outcome == completedContract.Outcome && preservedContract.Acceptance == completedContract.Acceptance &&
            preservedContract.Prerequisites.SequenceEqual(completedContract.Prerequisites) &&
            revisedPlan.Select(task => task.Id).ToHashSet(StringComparer.Ordinal)
                .SetEquals(["contract", "api-v2", "web-v2", "coverage-v2"]) &&
            revisedJournal.PlanHistory().Length == 2 && revisedJournal.PlanHistory()[0].Plan.Length == 4 &&
            revisedJournal.PlanHistory()[1].CompletedTasks.SequenceEqual(["contract"]) &&
            revisedJournal.Pending("planner").Length == 0 &&
            revisedJournal.Snapshot()!.Events.Any(item => item.Kind == "Plan revised"),
            "a safe plan revision preserves completed tasks, records history, delivers steering, and rejects stale writes");
        await VerifyProjectPlanningCoordinatorAsync(directory, repository, check);
    }

    private static async Task VerifyProjectPlanningCoordinatorAsync(string directory, string repository,
        Action<bool, string> check)
    {
        var route = new ModelRoute("project-plan-pipe", "planner-v1");
        var graph = new[]
        {
            new PlannedTask("contract", "Define the shared project contract", [], "The check finds the contract marker", 15,
                Files: ["contract.txt"]),
            new PlannedTask("first", "Update the first project file", ["contract"], "The check finds the first marker", 30,
                Files: ["people.csv"]),
            new PlannedTask("second", "Update the second project file", ["contract"], "The check finds the second marker", 30,
                Files: ["alternate.txt"]),
            new PlannedTask("coverage", "Verify the integrated project", ["first", "second"],
                "The check finds the coverage marker", 15, Files: ["coverage.txt"])
        };
        var workerTurns = 0;
        var plannerTurns = 0;
        var activeWorkerTurns = 0;
        var peakWorkerTurns = 0;
        using var workerBarrier = new CountdownEvent(2);
        var connection = new ScriptedConnection(route.ConnectionId, route.ModelId, input =>
        {
            var jsonStart = input.IndexOf('{');
            using var document = JsonDocument.Parse(input[jsonStart..]);
            if (document.RootElement.TryGetProperty("task", out var assigned))
            {
                Interlocked.Increment(ref workerTurns);
                var taskId = assigned.GetProperty("Id").GetString();
                if (taskId is "first" or "second")
                {
                    var current = Interlocked.Increment(ref activeWorkerTurns);
                    int peak;
                    while (current > (peak = Volatile.Read(ref peakWorkerTurns)) &&
                        Interlocked.CompareExchange(ref peakWorkerTurns, current, peak) != peak) { }
                    try
                    {
                        workerBarrier.Signal();
                        if (!workerBarrier.Wait(TimeSpan.FromSeconds(10)))
                            throw new TimeoutException("Independent project workers did not overlap.");
                    }
                    finally { Interlocked.Decrement(ref activeWorkerTurns); }
                }
                return taskId switch
                {
                    "contract" => JsonSerializer.Serialize(new[] { new { Path = "contract.txt", Content = "Shared contract worker\n" } }),
                    "first" => JsonSerializer.Serialize(new[] { new { Path = "people.csv", Content = "id,name\nFirst worker\n" } }),
                    "second" => JsonSerializer.Serialize(new[] { new { Path = "alternate.txt", Content = "Second worker\n" } }),
                    "coverage" or "coverage-v2" => JsonSerializer.Serialize(new[] { new { Path = "coverage.txt", Content = "Coverage worker\n" } }),
                    _ => throw new InvalidOperationException("Unexpected project task assignment.")
                };
            }
            Interlocked.Increment(ref plannerTurns);
            if (document.RootElement.GetProperty("goal").GetString() != "Plan from the coordinator pipe")
                throw new InvalidOperationException("Coordinator planner received the wrong goal.");
            if (document.RootElement.GetProperty("project").TryGetProperty("priorPlan", out var priorPlan))
            {
                var completed = priorPlan.GetProperty("completedTasks").EnumerateArray()
                    .Select(task => task.GetProperty("Id").GetString()).ToHashSet(StringComparer.Ordinal);
                if (!completed.SetEquals(["contract", "first", "second"]))
                    throw new InvalidOperationException("The revised planner did not receive the completed task evidence.");
                return JsonSerializer.Serialize(new[]
                {
                    new PlannedTask("coverage-v2", "Verify the revised integrated project", ["first", "second"],
                        "The check finds the coverage marker", 15, Files: ["coverage.txt"])
                });
            }
            return JsonSerializer.Serialize(graph);
        }, usage: new TokenUsage(1_000, 100, "scripted"));
        var stateDirectory = Path.Combine(directory, "coordinator");
        var pipe = "HarnessProjectPlan." + Guid.NewGuid().ToString("N");
        var executionRepository = Path.Combine(directory, "parallel project");
        Directory.CreateDirectory(executionRepository);
        await File.WriteAllTextAsync(Path.Combine(executionRepository, "contract.txt"), "contract seed\n");
        await File.WriteAllTextAsync(Path.Combine(executionRepository, "people.csv"), "id,name\nseed,first\n");
        await File.WriteAllTextAsync(Path.Combine(executionRepository, "alternate.txt"), "seed\n");
        await File.WriteAllTextAsync(Path.Combine(executionRepository, "coverage.txt"), "coverage seed\n");
        await CodingRun.Git(executionRepository, "init", "-b", "main");
        await CodingRun.Git(executionRepository, "config", "user.name", "Contract fixture");
        await CodingRun.Git(executionRepository, "config", "user.email", "fixture@example.invalid");
        await CodingRun.Git(executionRepository, "add", "--all");
        await CodingRun.Git(executionRepository, "commit", "-m", "Seed parallel project");
        var stop = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        Task StartServer() => FixtureServer.RunAsync(stateDirectory, pipe,
            providerFactory: _ => connection, serverToken: stop.Token);
        var server = StartServer();
        try
        {
            await Task.Delay(100, stop.Token);
            if (server.IsFaulted) throw new InvalidOperationException("Project planning fixture server failed to start.", server.Exception);
            async Task<Reply> Send(string text) => await FixtureClient.SendAsync(pipe,
                new(Guid.NewGuid(), text), stop.Token);
            async Task<Reply> WaitForIdleWorkersAsync()
            {
                var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                Reply snapshot;
                do
                {
                    snapshot = await Send("/workers");
                    if (snapshot.Workers is { Active: 0 }) return snapshot;
                    await Task.Delay(25, stop.Token);
                } while (DateTimeOffset.UtcNow < deadline);
                return snapshot;
            }

            var add = await Send("/provider add-deepseek-manual project-plan-pipe fixture-credential");
            var models = await Send("/provider set-models project-plan-pipe planner-v1");
            var baseCommit = await CodingRun.Git(executionRepository, "rev-parse", "HEAD");
            var selected = await FixtureClient.SendAsync(pipe,
                new(Guid.NewGuid(), "", new(executionRepository, baseCommit)), stop.Token);
            var profile = await FixtureClient.SendAsync(pipe,
                new(Guid.NewGuid(), "", SaveProfile: new(selected.Project,
                    new ProjectModelProfile(route, [route], null))), stop.Token);
            var launchId = Guid.NewGuid();
            var launch = await FixtureClient.SendAsync(pipe,
                new(launchId, "/plan-project Plan from the coordinator pipe"), stop.Token);
            var replay = await FixtureClient.SendAsync(pipe,
                new(launchId, "/plan-project Plan from the coordinator pipe"), stop.Token);

            Reply status = launch;
            var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while (DateTimeOffset.UtcNow < deadline)
            {
                status = await Send("/status");
                if (status.Run?.Events.Any(item => item.Kind == "Plan accepted") == true) break;
                if (status.Run?.Lifecycle == RunLifecycle.Rejected)
                    throw new InvalidOperationException(status.Run.Events[^1].Text);
                await Task.Delay(50, stop.Token);
            }

            var executionCommand = OperatingSystem.IsWindows()
                ? $"/execute-plan \"{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe")}\" -NoProfile -Command \"if ((Get-Content contract.txt -Raw) -notmatch 'Shared contract worker') {{ exit 1 }}; if ((Get-Content people.csv -Raw) -notmatch 'First worker') {{ exit 1 }}; if ((Get-Content alternate.txt -Raw) -notmatch 'Second worker') {{ exit 1 }}; if ((Get-Content coverage.txt -Raw) -notmatch 'Coverage worker') {{ exit 1 }}\""
                : "/execute-plan \"/bin/sh\" -c \"grep -q 'Shared contract worker' contract.txt && grep -q 'First worker' people.csv && grep -q 'Second worker' alternate.txt && grep -q 'Coverage worker' coverage.txt\"";
            var executeId = Guid.NewGuid();
            var execution = await FixtureClient.SendAsync(pipe, new(executeId, executionCommand), stop.Token);
            var executionReplay = await FixtureClient.SendAsync(pipe, new(executeId, executionCommand), stop.Token);
            async Task<ToolAction[]> WaitForApprovalsAsync(int count)
            {
                var approvalDeadline = DateTimeOffset.UtcNow.AddSeconds(10);
                ToolAction[] current = [];
                while (DateTimeOffset.UtcNow < approvalDeadline)
                {
                    current = (await Send("/approvals")).Approvals ?? [];
                    if (current.Length == count) return current;
                    await Task.Delay(50, stop.Token);
                }
                return current;
            }
            var contractApprovals = await WaitForApprovalsAsync(1);
            if (contractApprovals is not [{ Target: "task:contract" }])
                throw new InvalidOperationException("The prerequisite contract must be the only initial worker approval.");
            var waitingStatus = await Send("/status");
            if (waitingStatus.Run?.Events.Any(item => item.Text.StartsWith("started first ", StringComparison.Ordinal) ||
                    item.Text.StartsWith("started second ", StringComparison.Ordinal) ||
                    item.Text.StartsWith("started coverage ", StringComparison.Ordinal)) == true)
                throw new InvalidOperationException("A dependent project task started before its prerequisite was integrated.");
            _ = await Send($"/approve {contractApprovals[0].Id:D}");
            var branchApprovals = await WaitForApprovalsAsync(2);
            var branchTargets = branchApprovals.Select(action => action.Target).ToHashSet(StringComparer.Ordinal);
            if (!branchTargets.SetEquals(["task:first", "task:second"]))
                throw new InvalidOperationException("Only the independent branches should follow the shared contract.");
            var policyChange = await Send("/planning instructions Revise only unfinished work after active approvals settle.");
            var plannerDirection = await Send("/steer planner Preserve the accepted contract and both integrated branches.");
            var actionIds = branchApprovals.Select(action => action.Id).ToArray();
            var activeWorkers = await WaitForIdleWorkersAsync();
            await stop.CancelAsync();
            try { await server; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            stop.Dispose();
            stop = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            server = StartServer();
            await Task.Delay(100, stop.Token);
            if (server.IsFaulted) throw new InvalidOperationException("Project execution fixture restart failed.", server.Exception);
            var restoredApprovals = await Send("/approvals");
            var restoredIds = restoredApprovals.Approvals?.Select(action => action.Id).ToHashSet();
            var restoredTargets = restoredApprovals.Approvals?.Select(action => action.Target).ToHashSet(StringComparer.Ordinal);
            var restoredWorkers = await WaitForIdleWorkersAsync();
            foreach (var actionId in actionIds) _ = await Send($"/approve {actionId:D}");
            var coverageApprovals = await WaitForApprovalsAsync(1);
            if (coverageApprovals is not [{ Target: "task:coverage-v2" }])
                throw new InvalidOperationException("The revised coverage task must wait until both integrated branches are preserved.");
            _ = await Send($"/approve {coverageApprovals[0].Id:D}");
            var completeDeadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while (DateTimeOffset.UtcNow < completeDeadline)
            {
                status = await Send("/status");
                if (status.Run?.Lifecycle == RunLifecycle.Completed) break;
                if (status.Run?.Lifecycle == RunLifecycle.Rejected)
                    throw new InvalidOperationException(status.Run.Events[^1].Text);
                await Task.Delay(50, stop.Token);
            }
            var integrationRef = $"refs/heads/harness/run-{launch.Run!.Id:N}";
            var integratedContractFile = await CodingRun.Git(executionRepository, "show", $"{integrationRef}:contract.txt");
            var integratedFile = await CodingRun.Git(executionRepository, "show", $"{integrationRef}:people.csv");
            var integratedSecondFile = await CodingRun.Git(executionRepository, "show", $"{integrationRef}:alternate.txt");
            var integratedCoverageFile = await CodingRun.Git(executionRepository, "show", $"{integrationRef}:coverage.txt");

            var persisted = new FixtureJournal(stateDirectory);
            int EventIndex(string prefix) => Array.FindIndex(status.Run!.Events,
                item => item.Text.StartsWith(prefix, StringComparison.Ordinal));
            var contractIntegrated = EventIndex("integrated contract ");
            var firstStarted = EventIndex("started first ");
            var secondStarted = EventIndex("started second ");
            var firstIntegrated = EventIndex("integrated first ");
            var secondIntegrated = EventIndex("integrated second ");
            var coverageStarted = EventIndex("started coverage-v2 ");
            var planRevised = Array.FindIndex(status.Run!.Events, item => item.Kind == "Plan revised");
            check(add.Message.StartsWith("Provider connection saved", StringComparison.Ordinal) &&
                models.Message.StartsWith("Saved 1 manual models", StringComparison.Ordinal) &&
                selected.Project?.BaseCommit == baseCommit && profile.Profile?.Planner == route &&
                launch.Run is { ProjectPlanning: true, ProjectExecution: false } && replay.Run?.Id == launch.Run.Id &&
                status.Run is { ProjectExecution: true, Lifecycle: RunLifecycle.Completed } && executionReplay.Run?.Id == execution.Run?.Id &&
                restoredIds?.SetEquals(actionIds) == true && restoredTargets?.SetEquals(branchTargets) == true &&
                policyChange.Message.StartsWith("Planning policy 1", StringComparison.Ordinal) &&
                plannerDirection.Message.StartsWith("Direction recorded", StringComparison.Ordinal) &&
                workerTurns == 4 && plannerTurns == 2 && peakWorkerTurns == 2 &&
                activeWorkers.Workers is { Active: 0 } && restoredWorkers.Workers is { Active: 0 },
                "a live policy change preserves pending approvals, pauses new admissions, and resumes without repeating worker turns");
            check(status.Run is { Lifecycle: RunLifecycle.Completed, ProjectPlanning: true } &&
                status.Plan?.Select(task => task.Id).SequenceEqual(["contract", "first", "second", "coverage-v2"]) == true &&
                status.Run.Events.Any(item => item.Kind == "Plan accepted") &&
                planRevised > 0 && planRevised < coverageStarted &&
                status.Run.Events.Where(item => item.Kind == "Direction delivered").Any(item => item.Text.Contains("Preserve the accepted contract", StringComparison.Ordinal)) &&
                status.Run.Events.Any(item => item.Text.StartsWith($"model planner {route.ConnectionId} {route.ModelId} ", StringComparison.Ordinal)) &&
                new[] { "contract", "first", "second", "coverage-v2" }.All(id => status.Run.Events.Any(item => item.Text.StartsWith($"integrated {id} ", StringComparison.Ordinal))) &&
                !status.Run.Events.Any(item => item.Text.StartsWith("integrated coverage ", StringComparison.Ordinal)) &&
                contractIntegrated >= 0 && firstStarted > contractIntegrated && secondStarted > contractIntegrated &&
                coverageStarted > firstIntegrated && coverageStarted > secondIntegrated &&
                status.Run.Events.Count(item => item.Text.StartsWith("final project check ", StringComparison.Ordinal)) == 1 &&
                integratedContractFile.Contains("Shared contract worker", StringComparison.Ordinal) &&
                integratedFile.Contains("First worker", StringComparison.Ordinal) &&
                integratedSecondFile.Contains("Second worker", StringComparison.Ordinal) &&
                integratedCoverageFile.Contains("Coverage worker", StringComparison.Ordinal) &&
                persisted.CurrentPlanRevision() == 2 && persisted.PlanHistory().Length == 2 &&
                persisted.PlanHistory()[1].CompletedTasks.ToHashSet(StringComparer.Ordinal).SetEquals(["contract", "first", "second"]) &&
                persisted.SavedPlan()?.Length == graph.Length && persisted.TaskPublications().Length == graph.Length &&
                persisted.TaskPublications().All(publication => publication.Published),
                "variable project DAG integrates in prerequisite order and passes one final check on the combined result");
        }
        finally
        {
            await stop.CancelAsync();
            try { await server; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            stop.Dispose();
        }
    }

    private static PlannedTask[] Chain(string name, int count) => Enumerable.Range(1, count)
        .Select(step => new PlannedTask($"{name}-{step}", "Change the fixture", step == 1 ? [] : [$"{name}-{step - 1}"],
            "Verify the fixture", EstimatedMinutes: 24 * 60)).ToArray();
}
