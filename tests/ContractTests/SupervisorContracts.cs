using System.Diagnostics;
using Harness.Core;
using Harness.Infrastructure;

internal static class SupervisorContracts
{
    private static ScheduledJobSpec Strategist(string buildId, string project) =>
        new("strategist", project, buildId, "Review strategy every 5 hours.", 300, "astra", "high");

    private static ScheduledJobSpec Launcher(string buildId, string project) =>
        new("launcher", project, buildId, "Reconcile workers every 30 minutes.", 30, "luna", "xhigh");

    public static void RunS01(string directory, Action<bool, string> check)
    {
        directory = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        var now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        var host = new MockSchedulerHost(() => now);
        var store = new SupervisionStore(Path.Combine(directory, "store"));
        var profile = new SupervisionProfile(
            "build-s01", "frankenstein-harness", "scheduled", WorkerCap: 4, TokenBudgetCap: 50_000,
            ObserveOnly: true, AutoRecoverWorkers: false,
            Strategist("build-s01", "frankenstein-harness"),
            Launcher("build-s01", "frankenstein-harness"),
            ExpectedOwnerBinding: "astra/xhigh");

        // 1. Intentional denial: 0 registrations, 0 starts, 0 model calls.
        var declined = SupervisionPolicy.DeclineActivation(profile);
        check(declined.Phase == "declined" && host.RegistrationCount == 0 &&
              declined.WorkerStarts == 0 && declined.ModelCalls == 0,
            "declining supervision starts zero jobs, workers, and model calls");

        // 2. Reject a one-job configuration.
        var oneJobRejected = false;
        try
        {
            _ = SupervisionPolicy.ActivateOrReconcile(profile with { LauncherJob = null }, null, host, "astra/xhigh");
        }
        catch (InvalidOperationException error) when (error.Message.Contains("one-job", StringComparison.Ordinal))
        { oneJobRejected = true; }
        check(oneJobRejected && host.RegistrationCount == 0,
            "scheduled mode rejects a one-job configuration");

        // 3. Binding mismatch holds activation in initializing.
        var mismatched = SupervisionPolicy.ActivateOrReconcile(profile, null, host, actualOwnerBinding: "other/low");
        check(mismatched.Phase == "initializing" && mismatched.BindingMismatch != null && host.RegistrationCount == 0,
            "an owner binding mismatch holds activation without registering jobs");

        // 4. Half-setup interruption after first registration + reconcile -> exactly 2 bound jobs.
        BuildSupervisionState? halfState = null;
        var interrupted = false;
        try
        {
            _ = SupervisionPolicy.ActivateOrReconcile(profile, null, host, "astra/xhigh",
                afterFirstRegistrationHook: firstId =>
                {
                    halfState = new BuildSupervisionState(
                        profile.BuildId, profile.Project, profile.Mode, "initializing",
                        profile.ObserveOnly, profile.AutoRecoverWorkers, profile.WorkerCap, profile.TokenBudgetCap,
                        0, 0, 0, 0, StrategistJobId: firstId, LauncherJobId: null, null, "interrupted after first job",
                        "init", []);
                    store.Save(halfState);
                    throw new IOException("Simulated crash after first job registration.");
                });
        }
        catch (IOException) { interrupted = true; }
        check(interrupted && host.RegistrationCount == 1 && store.Load()!.StrategistJobId != null,
            "half-setup interruption persists the first registered job ID");

        // Corrupt readback holds in initializing until verified.
        host.CorruptReadbackRole = "launcher";
        var badReadback = SupervisionPolicy.ActivateOrReconcile(profile, store.Load(), host, "astra/xhigh");
        check(badReadback.Phase == "initializing" && host.RegistrationCount == 2 && badReadback.BindingMismatch != null,
            "corrupt host readback holds build in initializing with retry condition");

        host.CorruptReadbackRole = null;
        var active = SupervisionPolicy.ActivateOrReconcile(profile, badReadback, host, "astra/xhigh");
        store.Save(active);
        var staleNextPath = Path.Combine(directory, "store", "supervisor.json.next");
        File.WriteAllText(staleNextPath, "stale temporary state");
        var beforeAtomicRetry = store.Load();
        store.Save(beforeAtomicRetry!);
        var reopenedStore = new SupervisionStore(Path.Combine(directory, "store"));
        check(reopenedStore.Load() == beforeAtomicRetry && File.Exists(staleNextPath),
            "supervision saves atomically to the main state file and preserve recoverable state with a stale .next file");
        File.Delete(staleNextPath);
        check(active.Phase == "active" && host.RegistrationCount == 2 &&
              host.ListJobs().Count(j => j.BuildId == "build-s01") == 2 &&
              active.StrategistJobId != null && active.LauncherJobId != null,
            "reconciling half-setup yields exactly two verified jobs without duplicate registration");

        // 5. Observation-only planning mode + duplicate wake -> zero starts and zero model calls!
        PlannedTask[] plan =
        [
            new("a", "Task A", [], "A passes"),
            new("b", "Task B", [], "B passes")
        ];
        var (obs1, report1) = SupervisionPolicy.Wake(store.Load()!, plan, "fp-1", now);
        var (obs2, report2) = SupervisionPolicy.Wake(obs1, plan, "fp-1", now.AddMinutes(30));
        check(report1.ObserveOnly && report1.NewWorkerStarts == 0 && report1.NewModelCalls == 0 &&
              report1.PlannedActions.Any(a => a.Contains("would admit a", StringComparison.Ordinal)) &&
              report2.NewWorkerStarts == 0 && report2.NewModelCalls == 0 &&
              report2.PlannedActions.Any(a => a.Contains("duplicate wake", StringComparison.Ordinal)),
            "observation-only mode and duplicate wakes cost zero model calls and zero worker starts");

        // 6. Paused build wakes cost zero starts/calls.
        var paused = obs2 with { ObserveOnly = false, Phase = "paused" };
        var (_, pausedReport) = SupervisionPolicy.Wake(paused, plan, "fp-2", now.AddMinutes(60));
        check(pausedReport.NewWorkerStarts == 0 && pausedReport.NewModelCalls == 0,
            "paused build wakes start no workers and spend zero model calls");
    }

    public static void RunS02(string directory, Action<bool, string> check)
    {
        directory = Path.GetFullPath(Path.Combine(directory, Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(directory);
        var now = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var store = new SupervisionStore(Path.Combine(directory, "store"));

        // Prepare real disposable Git worktree with an uncommitted edit!
        var repo = Path.Combine(directory, "repo");
        Directory.CreateDirectory(repo);
        RunGit(repo, "init", "-b", "main");
        RunGit(repo, "config", "user.name", "Harness Test");
        RunGit(repo, "config", "user.email", "test@example.invalid");
        File.WriteAllText(Path.Combine(repo, "export.cs"), "// seed\n");
        RunGit(repo, "add", "export.cs");
        RunGit(repo, "commit", "-m", "Seed export");
        var baseCommit = RunGit(repo, "rev-parse", "HEAD").Trim();
        var worktree = Path.Combine(directory, "wt-export");
        RunGit(repo, "worktree", "add", "--detach", worktree, baseCommit);
        var editFile = Path.Combine(worktree, "export.cs");
        const string uncommittedContent = "// worker-g1 uncommitted change\n";
        File.WriteAllText(editFile, uncommittedContent);

        var state = new BuildSupervisionState(
            "build-s02", "frankenstein-harness", "direct", "active",
            ObserveOnly: false, AutoRecoverWorkers: true, WorkerCap: 4, TokenBudgetCap: 50_000,
            SpentTokens: 0, ModelCalls: 0, WorkerStarts: 1, PeakWorkers: 1,
            null, null, null, null, "fp-1",
            [
                new WorkerLeaseRecord("export", Generation: 1, "Write CSV export", 1, worktree, baseCommit,
                    Status: "productive", Checkpoint: "editing", Attempt: 1, HasUncommittedEdits: true,
                    LastHeartbeatUtc: now, LastProgressUtc: now, ReservedTokens: 500),
                new WorkerLeaseRecord("import", Generation: 1, "Write CSV import", 1, Path.Combine(directory, "wt-import"), baseCommit,
                    Status: "productive", Checkpoint: "verifying", Attempt: 1, CandidateCommit: new string('b', 40),
                    LastHeartbeatUtc: now, LastProgressUtc: now, ReservedTokens: 500)
            ]);
        store.Save(state);

        // 1. Before-commit crash: recover generation 1 -> 2, preserve uncommitted file on disk!
        var recoveredBefore = SupervisionPolicy.RecoverDeadWorker(
            store.Load()!, "export", deadGeneration: 1,
            preserveUncommittedEdits: true, oldWriterExcludable: true,
            existingCandidateCommit: null, survivingVerifierReceipt: null, survivingVerifierPassed: false,
            now.AddMinutes(5));
        store.Save(recoveredBefore);
        var exportLease = recoveredBefore.Leases.Single(l => l.TaskId == "export");
        check(exportLease.Generation == 2 && exportLease.Attempt == 2 &&
              exportLease.Checkpoint == "resume-with-preserved-edits" &&
              File.ReadAllText(editFile) == uncommittedContent,
            "before-commit worker crash advances generation, preserves uncommitted edits, and resumes");

        // 2. Interrupt supervisor mid-recovery: replaying same deadGeneration=1 is idempotent!
        var replayRecovery = SupervisionPolicy.RecoverDeadWorker(
            store.Load()!, "export", deadGeneration: 1,
            preserveUncommittedEdits: true, oldWriterExcludable: true,
            existingCandidateCommit: null, survivingVerifierReceipt: null, survivingVerifierPassed: false,
            now.AddMinutes(6));
        check(replayRecovery.Leases.Single(l => l.TaskId == "export").Generation == 2 &&
              replayRecovery.WorkerStarts == recoveredBefore.WorkerStarts,
            "repeating recovery after supervisor interruption does not launch a duplicate replacement");

        // 3. Stale replaced worker (generation 1) attempting late publication MUST be refused!
        var staleRefused = false;
        try
        {
            _ = SupervisionPolicy.AcceptWorkerResult(replayRecovery, "export", generation: 1,
                new string('c', 40), "receipt-stale", 400, now.AddMinutes(7));
        }
        catch (InvalidOperationException error) when (error.Message.Contains("Stale worker generation", StringComparison.Ordinal))
        { staleRefused = true; }
        check(staleRefused, "late publication by a replaced stale worker generation is refused");

        // 4. Current generation 2 publishes cleanly once!
        var acceptedExport = SupervisionPolicy.AcceptWorkerResult(replayRecovery, "export", generation: 2,
            new string('d', 40), "receipt-export-g2", 450, now.AddMinutes(8));
        check(acceptedExport.Leases.Single(l => l.TaskId == "export") is { Status: "accepted", Generation: 2 },
            "replacement worker generation publishes and accepts exactly one result");

        // 5. After-commit crash with a surviving passing verifier adopts the existing receipt!
        var adoptedImport = SupervisionPolicy.RecoverDeadWorker(
            acceptedExport, "import", deadGeneration: 1,
            preserveUncommittedEdits: false, oldWriterExcludable: true,
            existingCandidateCommit: new string('b', 40),
            survivingVerifierReceipt: "verifier-receipt-ok.json",
            survivingVerifierPassed: true,
            now.AddMinutes(9));
        var importLease = adoptedImport.Leases.Single(l => l.TaskId == "import");
        check(importLease.Status == "accepted" &&
              importLease.CandidateCommit == new string('b', 40) &&
              importLease.VerifierReceipt == "verifier-receipt-ok.json" &&
              importLease.Checkpoint == "adopted-surviving-verifier" &&
              adoptedImport.WorkerStarts == acceptedExport.WorkerStarts,
            "after-commit crash adopts surviving verifier receipt and accepts without redoing work");

        // 6. Unexcludable old writer quarantines checkout into a fresh isolated worktree.
        var quarantineBase = adoptedImport with
        {
            Leases =
            [
                .. adoptedImport.Leases,
                new WorkerLeaseRecord("docs", Generation: 1, "Write docs", 1, "wt-docs", baseCommit,
                    Status: "productive", Checkpoint: "editing", Attempt: 1, ReservedTokens: 300)
            ]
        };
        var quarantined = SupervisionPolicy.RecoverDeadWorker(
            quarantineBase, "docs", deadGeneration: 1,
            preserveUncommittedEdits: false, oldWriterExcludable: false,
            existingCandidateCommit: null, survivingVerifierReceipt: null, survivingVerifierPassed: false,
            now.AddMinutes(10));
        check(quarantined.Leases.Single(l => l.TaskId == "docs").WorktreePath == "wt-docs-fresh-g2",
            "when an old writer cannot be excluded recovery assigns a fresh isolated worktree");

        try { RunGit(repo, "worktree", "remove", "--force", worktree); } catch { }
    }

    public static void RunS03(string directory, Action<bool, string> check)
    {
        var now = new DateTimeOffset(2026, 12, 1, 11, 0, 0, TimeSpan.Zero);
        var tasks25 = Enumerable.Range(1, 25)
            .Select(i => new PlannedTask($"t{i:D2}", $"Task {i}", [], $"Check {i}"))
            .ToArray();

        // 1. Cap = 1 admits exactly 1 worker; cap = 20 admits exactly 20 workers!
        var stateCap1 = new BuildSupervisionState(
            "build-s03-1", "proj", "direct", "active", false, true, WorkerCap: 1, TokenBudgetCap: 100_000,
            0, 0, 0, 0, null, null, null, null, "init", []);
        var (afterCap1, repCap1) = SupervisionPolicy.Wake(stateCap1, tasks25, "fp-cap1", now, reservePerTask: 500);
        check(repCap1.PendingSetupCount == 1 && repCap1.ProductiveCount == 0 && afterCap1.PeakWorkers == 1,
            "worker cap 1 admits exactly one pending setup reservation");

        var stateCap20 = stateCap1 with { BuildId = "build-s03-20", WorkerCap = 20, Leases = [], WorkerStarts = 0, PeakWorkers = 0 };
        var (afterCap20, repCap20) = SupervisionPolicy.Wake(stateCap20, tasks25, "fp-cap20", now, reservePerTask: 500);
        check(repCap20.PendingSetupCount == 20 && afterCap20.PeakWorkers == 20 && afterCap20.Leases.Length == 20,
            "worker cap 20 admits exactly twenty workers without exceeding policy");

        // 2. Overlapping wake + setup acknowledgement loss: pending reservations count toward cap, zero duplicates!
        var (overlapState, overlapRep) = SupervisionPolicy.Wake(afterCap20, tasks25, "fp-overlap", now.AddSeconds(5), reservePerTask: 500);
        check(overlapRep.NewWorkerStarts == 0 && overlapState.Leases.Length == 20,
            "overlapping launcher wakes never double-admit tasks or bypass pending reservations");

        // Confirm setup on t01 -> productive=1, pending=19 (distinctly reported!).
        var confirmed = SupervisionPolicy.ConfirmWorkerSetup(overlapState, "t01", 1, now.AddSeconds(10));
        var (_, countRep) = SupervisionPolicy.Wake(confirmed, tasks25, "fp-overlap", now.AddSeconds(11), reservePerTask: 500);
        check(countRep.ProductiveCount == 1 && countRep.PendingSetupCount == 19 && countRep.BlockedCount == 0,
            "productive, pending-setup, and blocked worker counts are reported separately");

        // 3. Competing exclusive resources + independent lane advancing.
        PlannedTask[] competingPlan =
        [
            new("shared-1", "Edit shared file", [], "Shared 1", ExclusiveResources: ["file:schema.json"]),
            new("shared-2", "Also edit shared file", [], "Shared 2", ExclusiveResources: ["file:schema.json"]),
            new("indep", "Independent work", [], "Indep passes")
        ];
        var compState = stateCap1 with { BuildId = "build-comp", WorkerCap = 4, Leases = [], WorkerStarts = 0, PeakWorkers = 0 };
        var (afterComp, compRep) = SupervisionPolicy.Wake(compState, competingPlan, "fp-comp", now, reservePerTask: 500);
        check(afterComp.Leases.Any(l => l.TaskId == "shared-1") &&
              afterComp.Leases.Any(l => l.TaskId == "indep") &&
              afterComp.Leases.All(l => l.TaskId != "shared-2") &&
              compRep.PlannedActions.Any(a => a.Contains("exclusive resource for shared-2", StringComparison.Ordinal)),
            "competing worktrees serialize on exclusive resources while independent work advances");

        // 4. Budget cap prevents over-budget admission.
        var tightBudget = stateCap1 with { BuildId = "build-budget", WorkerCap = 10, TokenBudgetCap = 1200, Leases = [], WorkerStarts = 0, PeakWorkers = 0 };
        var (afterBudget, _) = SupervisionPolicy.Wake(tightBudget, tasks25, "fp-budget", now, reservePerTask: 500);
        check(afterBudget.Leases.Length == 2 && afterBudget.Leases.Sum(l => l.ReservedTokens) == 1000,
            "token budget cap prevents over-budget worker admission");

        // 5. Quota exhaustion holds task until reset time, then resumes once after reset!
        var quotaState = stateCap1 with { BuildId = "build-quota", WorkerCap = 4, TokenBudgetCap = 20_000, Leases = [], WorkerStarts = 0, PeakWorkers = 0 };
        var resetAt = now.AddMinutes(15);
        var (heldQuota, heldRep) = SupervisionPolicy.Wake(quotaState, [tasks25[0]], "fp-q1", now, reservePerTask: 500,
            quotaExhausted: true, quotaResetAt: resetAt);
        var (stillHeld, _) = SupervisionPolicy.Wake(heldQuota, [tasks25[0]], "fp-q1", now.AddMinutes(5), reservePerTask: 500,
            quotaExhausted: false);
        var (resumedQuota, resumedRep) = SupervisionPolicy.Wake(stillHeld, [tasks25[0]], "fp-q1", resetAt.AddSeconds(1), reservePerTask: 500,
            quotaExhausted: false);
        check(heldRep.BlockedCount == 1 && stillHeld.Leases[0].Status == "blocked" &&
              resumedRep.ProductiveCount == 1 && resumedQuota.Leases[0].Status == "productive" &&
              resumedQuota.Leases[0].Generation == 2,
            "quota exhaustion parks the task until reset time and resumes it once after reset");
    }

    public static void RunS04(string directory, Action<bool, string> check)
    {
        directory = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var host = new MockSchedulerHost(() => now);
        var store = new SupervisionStore(Path.Combine(directory, "store"));

        // Register an UNRELATED goal's job that MUST survive closure untouched!
        var unrelatedJob = host.RegisterJob(new ScheduledJobSpec(
            "launcher", "other-project", "build-unrelated", "Other build wake.", 30, "luna", "xhigh"));

        // Activate our build with 2 jobs (strategist + launcher).
        var profile = new SupervisionProfile(
            "build-s04", "frankenstein-harness", "scheduled", WorkerCap: 4, TokenBudgetCap: 50_000,
            ObserveOnly: false, AutoRecoverWorkers: true,
            Strategist("build-s04", "frankenstein-harness"),
            Launcher("build-s04", "frankenstein-harness"),
            ExpectedOwnerBinding: "astra/xhigh");
        var state = SupervisionPolicy.ActivateOrReconcile(profile, null, host, "astra/xhigh");

        // 1. Omitted requirement review drill via F05 GoalReview: passing tests with missing usage example reopens task!
        var journal = new FixtureJournal(Path.Combine(directory, "journal"), coding: true);
        journal.StartCoding();
        const string csvCriterion = "CSV export quotes fields cleanly.";
        const string exampleCriterion = "Accompanying usage example is included and verified.";
        journal.SavePlan([
            new PlannedTask("csv-export", "Add CSV export", [], csvCriterion),
            new PlannedTask("usage-example", "Add usage example", [], exampleCriterion),
            new PlannedTask("integration-check", "Run combined check", ["csv-export", "usage-example"], "Combined check passes.")
        ]);
        var candidate1 = new string('e', 40);
        var rejectedVerdict = journal.RecordGoalVerdict("complete", "tests passed but example omitted", "reopen usage-example",
            candidate1, [new GoalCitation(csvCriterion, "unit tests pass", candidate1)]);
        check(!rejectedVerdict.Accepted &&
              rejectedVerdict.UnmetCriteria.Contains(exampleCriterion) &&
              rejectedVerdict.ReopenedTasks.Contains("usage-example"),
            "independent review catches an omitted user requirement and reopens its task");

        // Complete reopened task + combined check -> accepted complete verdict on exact commit!
        var finalCommit = new string('f', 40);
        var acceptedVerdict = journal.RecordGoalVerdict("complete", "all criteria verified", "deliver", finalCommit,
        [
            new GoalCitation(csvCriterion, "quoting test passed", finalCommit),
            new GoalCitation(exampleCriterion, "example verified", finalCommit),
            new GoalCitation("Combined check passes.", "integration check green", finalCommit)
        ]);
        check(acceptedVerdict.Accepted && acceptedVerdict.UnmetCriteria.Length == 0,
            "final review accepts completion only after every criterion is cited on the integrated commit");

        // 2. Crash-safe closure: interrupt AFTER strategist pause BEFORE persisting readback, then resume!
        var stateReady = state with
        {
            PeakWorkers = 2,
            SpentTokens = 3200,
            Leases =
            [
                new WorkerLeaseRecord("csv-export", 2, "Add CSV export", 1, "wt-csv", "base", "accepted", CandidateCommit: finalCommit, VerifierReceipt: "ok"),
                new WorkerLeaseRecord("usage-example", 2, "Add usage example", 1, "wt-ex", "base", "accepted", CandidateCommit: finalCommit, VerifierReceipt: "ok")
            ]
        };
        store.Save(stateReady);

        var persistedClosingBeforeTouch = false;
        var closeInterrupted = false;
        try
        {
            _ = SupervisionPolicy.CloseBuild(
                store.Load()!, host, "M3-plan-r3", "M3-reg-r3", finalCommit, finalCommit, "SHA256-PKG-DEMO",
                [], now,
                persistBeforeScheduleTouch: closingReceipt =>
                {
                    persistedClosingBeforeTouch = closingReceipt.Phase == "closing" &&
                        host.PauseCountFor(stateReady.StrategistJobId!) == 0;
                    store.Save(stateReady with { Phase = "closing", Closure = closingReceipt, NotificationCount = closingReceipt.NotificationCount });
                },
                interruptAfterFirstPause: _ => throw new IOException("Simulated crash right after first job pause."));
        }
        catch (IOException) { closeInterrupted = true; }

        check(persistedClosingBeforeTouch && closeInterrupted &&
              host.PauseCountFor(stateReady.StrategistJobId!) == 1 &&
              host.PauseCountFor(stateReady.LauncherJobId!) == 0 &&
              store.Load()!.Phase == "closing",
            "closure persists closing receipt before touching schedules and pauses strategist first");

        // Resume closure on the SAME persisted receipt!
        var closed = SupervisionPolicy.CloseBuild(
            store.Load()!, host, "M3-plan-r3", "M3-reg-r3", finalCommit, finalCommit, "SHA256-PKG-DEMO",
            [], now.AddSeconds(30));
        store.Save(closed);

        check(closed.Phase == "closed" &&
              closed.Closure != null &&
              closed.Closure.Phase == "closed" &&
              closed.Closure.JobReadbacks.Length == 2 &&
              closed.Closure.NotificationCount == 1 &&
              host.PauseOrder.SequenceEqual(["strategist", "launcher"]) &&
              host.PauseCountFor(stateReady.StrategistJobId!) == 1 &&
              host.PauseCountFor(stateReady.LauncherJobId!) == 1 &&
              host.ReadJob(unrelatedJob.JobId)!.Status == "active",
            "resuming interrupted closure pauses each build job once in strategist-then-launcher order and preserves unrelated jobs");

        // 3. Lost readback keeps receipt open with retry action; direct mode records schedule inapplicability.
        var hostLost = new MockSchedulerHost(() => now);
        var stateLost = SupervisionPolicy.ActivateOrReconcile(profile with { BuildId = "build-lost" }, null, hostLost, "astra/xhigh");
        hostLost.SimulateLostReadback = true;
        var openRetry = SupervisionPolicy.CloseBuild(stateLost, hostLost, "M3-plan-r3", "M3-reg-r3", finalCommit, finalCommit, null, [], now);
        check(openRetry.Phase == "closing" && openRetry.Closure!.Phase == "open-retry-required" &&
              !string.IsNullOrWhiteSpace(openRetry.Closure.RetryAction),
            "unverified shutdown readback keeps the closure receipt open with an explicit retry action");

        var directProfile = profile with { BuildId = "build-direct", Mode = "direct", StrategistJob = null, LauncherJob = null };
        var directActive = SupervisionPolicy.ActivateOrReconcile(directProfile, null, hostLost);
        var directClosed = SupervisionPolicy.CloseBuild(directActive, null, "M3-plan-r3", "M3-reg-r3", finalCommit, finalCommit, null, [], now);
        check(directClosed.Phase == "closed" && directClosed.Closure!.ScheduleInapplicable,
            "direct mode closes cleanly and records schedule inapplicability");
    }

    private static string RunGit(string directory, params string[] args)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new IOException($"git failed: {process.StandardError.ReadToEnd()}");
        return output;
    }
}
