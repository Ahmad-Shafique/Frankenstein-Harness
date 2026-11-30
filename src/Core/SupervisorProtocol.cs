namespace Harness.Core;

/// <summary>
/// Unattended build supervision, worker recovery, parallel admission, and crash-safe closure
/// protocol (S01–S04 / M3-01..M3-04). Pure policy layer independent of host scheduler I/O.
/// </summary>
public sealed record ScheduledJobSpec(
    string Role,          // "strategist" | "launcher"
    string Project,
    string BuildId,
    string RolePrompt,
    int CadenceMinutes,
    string Model,
    string Effort);

public sealed record ScheduledJobRecord(
    string JobId,
    string Role,
    string Project,
    string BuildId,
    string RolePrompt,
    int CadenceMinutes,
    string Model,
    string Effort,
    string Status,        // "active" | "paused"
    DateTimeOffset UpdatedAt,
    DateTimeOffset? NextWakeAt = null);

public interface ISchedulerHost
{
    ScheduledJobRecord RegisterJob(ScheduledJobSpec spec);
    ScheduledJobRecord? ReadJob(string jobId);
    ScheduledJobRecord PauseJob(string jobId);
    ScheduledJobRecord[] ListJobs();
}

public sealed record SupervisionProfile(
    string BuildId,
    string Project,
    string Mode,                // "scheduled" | "direct"
    int WorkerCap,
    long TokenBudgetCap,
    bool ObserveOnly,
    bool AutoRecoverWorkers,
    ScheduledJobSpec? StrategistJob,
    ScheduledJobSpec? LauncherJob,
    string? ExpectedOwnerBinding = null);

public sealed record WorkerLeaseRecord(
    string TaskId,
    long Generation,
    string Goal,
    int PlanRevision,
    string WorktreePath,
    string BaseCommit,
    string Status,              // "pending-setup" | "productive" | "blocked" | "recovered" | "accepted" | "quarantined"
    string? Checkpoint = null,
    int Attempt = 1,
    string? CandidateCommit = null,
    string? VerifierReceipt = null,
    bool VerifierPassed = false,
    bool HasUncommittedEdits = false,
    string? BlockReason = null,
    DateTimeOffset? RetryAfterUtc = null,
    DateTimeOffset? LastHeartbeatUtc = null,
    DateTimeOffset? LastProgressUtc = null,
    long ReservedTokens = 0,
    string? OperationId = null);

public sealed record JobPauseReadback(
    string JobId,
    string Role,
    string ObservedStatus,
    DateTimeOffset VerifiedAt);

public sealed record WorkerDisposition(
    string TaskId,
    long FinalGeneration,
    string FinalStatus,
    string? AcceptedCommit,
    string? VerifierReceipt);

public sealed record ClosureReceipt(
    string BuildId,
    string Mode,
    string Phase,               // "closing" | "closed" | "open-retry-required"
    string PlanRevision,
    string RegisterRevision,
    string TestedCommit,
    string IntegratedCommit,
    string? PackageDigest,
    int PeakWorkers,
    long TotalTokensUsed,
    int NotificationCount,
    bool ScheduleInapplicable,
    JobPauseReadback[] JobReadbacks,
    WorkerDisposition[] WorkerDispositions,
    string[] UnmetRequirements,
    string? RetryAction,
    DateTimeOffset StartedAt,
    DateTimeOffset? ClosedAt = null);

public sealed record BuildSupervisionState(
    string BuildId,
    string Project,
    string Mode,
    string Phase,               // "declined" | "initializing" | "active" | "paused" | "closing" | "closed"
    bool ObserveOnly,
    bool AutoRecoverWorkers,
    int WorkerCap,
    long TokenBudgetCap,
    long SpentTokens,
    int ModelCalls,
    int WorkerStarts,
    int PeakWorkers,
    string? StrategistJobId,
    string? LauncherJobId,
    string? BindingMismatch,
    string? RetryCondition,
    string StateFingerprint,
    WorkerLeaseRecord[] Leases,
    ClosureReceipt? Closure = null,
    int NotificationCount = 0);

public sealed record SupervisionWakeReport(
    string BuildId,
    bool ObserveOnly,
    int ProductiveCount,
    int PendingSetupCount,
    int BlockedCount,
    int NewModelCalls,
    int NewWorkerStarts,
    string[] PlannedActions,
    string Summary);

/// <summary>Pure-policy supervision state machine for S01–S04.</summary>
public static class SupervisionPolicy
{
    public static BuildSupervisionState DeclineActivation(SupervisionProfile profile) =>
        new(
            profile.BuildId, profile.Project, profile.Mode, Phase: "declined",
            profile.ObserveOnly, profile.AutoRecoverWorkers, profile.WorkerCap,
            profile.TokenBudgetCap, SpentTokens: 0, ModelCalls: 0, WorkerStarts: 0, PeakWorkers: 0,
            StrategistJobId: null, LauncherJobId: null, BindingMismatch: null, RetryCondition: null,
            StateFingerprint: "declined", Leases: []);

    public static BuildSupervisionState ActivateOrReconcile(
        SupervisionProfile profile,
        BuildSupervisionState? existing,
        ISchedulerHost scheduler,
        string? actualOwnerBinding = null,
        Action<string>? afterFirstRegistrationHook = null)
    {
        if (profile.WorkerCap is < 1 or > 20)
            throw new ArgumentOutOfRangeException(nameof(profile), "WorkerCap must be from 1 through 20.");

        var state = existing ?? new BuildSupervisionState(
            profile.BuildId, profile.Project, profile.Mode, Phase: "initializing",
            profile.ObserveOnly, profile.AutoRecoverWorkers, profile.WorkerCap,
            profile.TokenBudgetCap, SpentTokens: 0, ModelCalls: 0, WorkerStarts: 0, PeakWorkers: 0,
            StrategistJobId: null, LauncherJobId: null, BindingMismatch: null, RetryCondition: null,
            StateFingerprint: "init", Leases: []);

        if (profile.ExpectedOwnerBinding != null && actualOwnerBinding != null &&
            !string.Equals(profile.ExpectedOwnerBinding, actualOwnerBinding, StringComparison.Ordinal))
        {
            return state with
            {
                Phase = "initializing",
                BindingMismatch = $"Expected owner binding '{profile.ExpectedOwnerBinding}', observed '{actualOwnerBinding}'."
            };
        }

        if (profile.Mode == "direct")
        {
            return state with { Phase = "active", BindingMismatch = null, RetryCondition = null };
        }

        // Scheduled mode strictly requires BOTH strategist and launcher job specs (reject one-job config).
        if (profile.StrategistJob == null || profile.LauncherJob == null)
            throw new InvalidOperationException("Scheduled Software Build mode requires both strategist and launcher jobs; a one-job configuration is rejected.");

        var existingJobs = scheduler.ListJobs().Where(j => j.BuildId == profile.BuildId).ToArray();
        var strategistId = state.StrategistJobId ?? existingJobs.FirstOrDefault(j => j.Role == "strategist")?.JobId;
        var launcherId = state.LauncherJobId ?? existingJobs.FirstOrDefault(j => j.Role == "launcher")?.JobId;

        if (strategistId == null)
        {
            var registered = scheduler.RegisterJob(profile.StrategistJob);
            strategistId = registered.JobId;
            state = state with { StrategistJobId = strategistId };
            afterFirstRegistrationHook?.Invoke(strategistId);
        }

        if (launcherId == null)
        {
            var registered = scheduler.RegisterJob(profile.LauncherJob);
            launcherId = registered.JobId;
            state = state with { LauncherJobId = launcherId };
        }

        // Independent host readback verification for BOTH jobs before leaving "initializing".
        var readStrategist = scheduler.ReadJob(strategistId);
        var readLauncher = scheduler.ReadJob(launcherId);
        var strategistOk = MatchesSpec(readStrategist, profile.StrategistJob);
        var launcherOk = MatchesSpec(readLauncher, profile.LauncherJob);

        if (!strategistOk || !launcherOk)
        {
            var mismatch = !strategistOk
                ? "Strategist job readback failed to match saved specification."
                : "Launcher job readback failed to match saved specification.";
            return state with
            {
                Phase = "initializing",
                StrategistJobId = strategistId,
                LauncherJobId = launcherId,
                BindingMismatch = mismatch,
                RetryCondition = "Reconcile and verify both build-owned scheduler readbacks."
            };
        }

        return state with
        {
            Phase = "active",
            StrategistJobId = strategistId,
            LauncherJobId = launcherId,
            BindingMismatch = null,
            RetryCondition = null
        };
    }

    public static bool MatchesSpec(ScheduledJobRecord? actual, ScheduledJobSpec expected) =>
        actual != null &&
        actual.Status == "active" &&
        actual.Role == expected.Role &&
        actual.Project == expected.Project &&
        actual.BuildId == expected.BuildId &&
        actual.RolePrompt == expected.RolePrompt &&
        actual.CadenceMinutes == expected.CadenceMinutes &&
        actual.Model == expected.Model &&
        actual.Effort == expected.Effort;

    /// <summary>
    /// Runs one supervision wake (observation-only or active admission). A duplicate wake with an
    /// unchanged fingerprint, a paused build, or a closed build costs zero model calls and zero starts.
    /// </summary>
    public static (BuildSupervisionState Next, SupervisionWakeReport Report) Wake(
        BuildSupervisionState state,
        PlannedTask[] plan,
        string fingerprint,
        DateTimeOffset now,
        long reservePerTask = 1000,
        bool quotaExhausted = false,
        DateTimeOffset? quotaResetAt = null)
    {
        var leases = state.Leases.ToList();
        var plannedActions = new List<string>();
        var newStarts = 0;

        if (state.Phase is "declined" or "initializing" or "paused" or "closing" or "closed")
        {
            plannedActions.Add($"no-op: build is {state.Phase}");
            return BuildWakeResult(state, leases, 0, 0, plannedActions);
        }

        // Duplicate wake with unchanged fingerprint and no expired retries -> zero model calls / zero starts!
        var hasReadyRetry = leases.Any(l => l.Status == "blocked" && l.RetryAfterUtc != null && l.RetryAfterUtc <= now);
        if (state.StateFingerprint == fingerprint && !hasReadyRetry)
        {
            plannedActions.Add("no-op: duplicate wake with unchanged state");
            return BuildWakeResult(state, leases, 0, 0, plannedActions);
        }

        // Release expired rate-limit holds once quota reset time arrives.
        for (var i = 0; i < leases.Count; i++)
        {
            if (leases[i].Status == "blocked" && leases[i].RetryAfterUtc is { } reset && reset <= now && !quotaExhausted)
            {
                if (state.ObserveOnly)
                {
                    plannedActions.Add($"would resume {leases[i].TaskId} after quota reset");
                }
                else
                {
                    leases[i] = leases[i] with
                    {
                        Status = "productive",
                        BlockReason = null,
                        RetryAfterUtc = null,
                        Generation = leases[i].Generation + 1,
                        LastProgressUtc = now
                    };
                    plannedActions.Add($"resumed {leases[i].TaskId} after quota reset");
                }
            }
        }

        // Count active capacity: BOTH productive workers AND pending-setup reservations consume worker cap!
        int Occupied() => leases.Count(l => l.Status is "productive" or "pending-setup");
        long ReservedTotal() => leases.Where(l => l.Status is "productive" or "pending-setup").Sum(l => l.ReservedTokens);
        var acceptedIds = leases.Where(l => l.Status == "accepted").Select(l => l.TaskId).ToHashSet(StringComparer.Ordinal);
        var activeExclusiveResources = leases
            .Where(l => l.Status is "productive" or "pending-setup")
            .SelectMany(l => plan.FirstOrDefault(t => t.Id == l.TaskId)?.ExclusiveResources ?? [])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var task in plan)
        {
            if (leases.Any(l => l.TaskId == task.Id && l.Status is "productive" or "pending-setup" or "accepted" or "blocked"))
                continue;
            if (!task.Prerequisites.All(acceptedIds.Contains))
                continue;
            if ((task.ExclusiveResources ?? []).Any(activeExclusiveResources.Contains))
            {
                plannedActions.Add($"waiting on exclusive resource for {task.Id}");
                continue;
            }
            if (Occupied() >= state.WorkerCap)
            {
                plannedActions.Add($"cap reached ({state.WorkerCap}) before admitting {task.Id}");
                break;
            }
            if (state.SpentTokens + ReservedTotal() + reservePerTask > state.TokenBudgetCap)
            {
                plannedActions.Add($"budget cap reached before admitting {task.Id}");
                break;
            }
            if (quotaExhausted)
            {
                if (!state.ObserveOnly)
                {
                    leases.Add(new WorkerLeaseRecord(
                        task.Id, Generation: 1, Goal: task.Outcome, PlanRevision: 1,
                        WorktreePath: $"wt-{task.Id}", BaseCommit: "HEAD", Status: "blocked",
                        BlockReason: "provider rate limit", RetryAfterUtc: quotaResetAt, ReservedTokens: 0));
                }
                plannedActions.Add($"held {task.Id} until quota reset");
                continue;
            }

            if (state.ObserveOnly)
            {
                plannedActions.Add($"would admit {task.Id} (generation 1)");
                continue;
            }

            leases.Add(new WorkerLeaseRecord(
                task.Id, Generation: 1, Goal: task.Outcome, PlanRevision: 1,
                WorktreePath: $"wt-{task.Id}", BaseCommit: "HEAD", Status: "pending-setup",
                Checkpoint: "setup-sent", Attempt: 1, LastHeartbeatUtc: now, LastProgressUtc: now,
                ReservedTokens: reservePerTask, OperationId: $"claim-{task.Id}-g1"));
            foreach (var r in task.ExclusiveResources ?? []) activeExclusiveResources.Add(r);
            newStarts++;
            plannedActions.Add($"admitted {task.Id} as pending-setup (generation 1)");
        }

        var nextPeak = Math.Max(state.PeakWorkers, Occupied());
        var nextState = state.ObserveOnly
            ? state with { StateFingerprint = fingerprint }
            : state with
            {
                StateFingerprint = fingerprint,
                Leases = leases.ToArray(),
                WorkerStarts = state.WorkerStarts + newStarts,
                PeakWorkers = nextPeak
            };
        return BuildWakeResult(nextState, leases, newModelCalls: 0, newStarts, plannedActions);
    }

    public static BuildSupervisionState ConfirmWorkerSetup(BuildSupervisionState state, string taskId, long generation, DateTimeOffset now)
    {
        var leases = state.Leases.ToArray();
        var index = Array.FindIndex(leases, l => l.TaskId == taskId);
        if (index < 0 || leases[index].Generation != generation)
            throw new InvalidOperationException($"Stale worker generation {generation} for {taskId}.");
        if (leases[index].Status == "productive") return state;
        leases[index] = leases[index] with { Status = "productive", Checkpoint = "running", LastHeartbeatUtc = now, LastProgressUtc = now };
        return state with { Leases = leases };
    }

    /// <summary>
    /// Recovers a confirmed dead/lost worker (before commit, after commit, or with a surviving verifier)
    /// by atomically advancing generation, preserving uncommitted edits, and adopting existing verification.
    /// </summary>
    public static BuildSupervisionState RecoverDeadWorker(
        BuildSupervisionState state,
        string taskId,
        long deadGeneration,
        bool preserveUncommittedEdits,
        bool oldWriterExcludable,
        string? existingCandidateCommit,
        string? survivingVerifierReceipt,
        bool survivingVerifierPassed,
        DateTimeOffset now)
    {
        if (!state.AutoRecoverWorkers)
            throw new InvalidOperationException("Automatic worker recovery is disabled for this build.");

        var leases = state.Leases.ToArray();
        var index = Array.FindIndex(leases, l => l.TaskId == taskId);
        if (index < 0) throw new InvalidOperationException($"Unknown worker lease for {taskId}.");
        var current = leases[index];

        // Idempotent recovery: if already advanced past deadGeneration (e.g. supervisor interrupted mid-recovery),
        // return current state without launching a duplicate replacement!
        if (current.Generation > deadGeneration)
            return state;
        if (current.Generation != deadGeneration)
            throw new InvalidOperationException($"Stale recovery generation {deadGeneration} for {taskId}.");

        var nextGen = checked(current.Generation + 1);
        var nextWorktree = oldWriterExcludable ? current.WorktreePath : $"{current.WorktreePath}-fresh-g{nextGen}";

        // If candidate commit + surviving passing verifier receipt exist, adopt directly without redoing work!
        if (!string.IsNullOrWhiteSpace(existingCandidateCommit) && survivingVerifierPassed &&
            !string.IsNullOrWhiteSpace(survivingVerifierReceipt))
        {
            leases[index] = current with
            {
                Generation = nextGen,
                Status = "accepted",
                CandidateCommit = existingCandidateCommit,
                VerifierReceipt = survivingVerifierReceipt,
                VerifierPassed = true,
                Checkpoint = "adopted-surviving-verifier",
                LastProgressUtc = now,
                ReservedTokens = 0
            };
            return state with { Leases = leases, SpentTokens = state.SpentTokens + current.ReservedTokens };
        }

        // Otherwise claim next generation, preserve uncommitted edits, and resume from first unfinished step.
        var nextCheckpoint = !string.IsNullOrWhiteSpace(existingCandidateCommit)
            ? "verify-existing-commit"
            : preserveUncommittedEdits ? "resume-with-preserved-edits" : "restart-clean";

        leases[index] = current with
        {
            Generation = nextGen,
            WorktreePath = nextWorktree,
            Status = "productive",
            Attempt = current.Attempt + 1,
            CandidateCommit = existingCandidateCommit,
            HasUncommittedEdits = preserveUncommittedEdits,
            Checkpoint = nextCheckpoint,
            LastHeartbeatUtc = now,
            LastProgressUtc = now
        };
        return state with { Leases = leases, WorkerStarts = state.WorkerStarts + 1 };
    }

    /// <summary>
    /// Publishes/accepts a worker's result ONLY if the caller holds the current ownership generation.
    /// Rejects late publication from a replaced/stale worker atomically.
    /// </summary>
    public static BuildSupervisionState AcceptWorkerResult(
        BuildSupervisionState state,
        string taskId,
        long generation,
        string candidateCommit,
        string verifierReceipt,
        long actualTokensUsed,
        DateTimeOffset now)
    {
        var leases = state.Leases.ToArray();
        var index = Array.FindIndex(leases, l => l.TaskId == taskId);
        if (index < 0) throw new InvalidOperationException($"Unknown worker lease for {taskId}.");
        var current = leases[index];
        if (current.Generation != generation)
            throw new InvalidOperationException($"Stale worker generation {generation} for {taskId}; current is {current.Generation}.");
        if (current.Status == "accepted")
            return state;

        leases[index] = current with
        {
            Status = "accepted",
            CandidateCommit = candidateCommit,
            VerifierReceipt = verifierReceipt,
            VerifierPassed = true,
            Checkpoint = "accepted",
            LastProgressUtc = now,
            ReservedTokens = 0
        };
        return state with
        {
            Leases = leases,
            SpentTokens = state.SpentTokens + Math.Max(0, actualTokensUsed)
        };
    }

    /// <summary>
    /// Crash-safe build closure (S04 / M3-04). Persists "closing" receipt BEFORE touching schedules,
    /// verifies both job IDs belong to this build, pauses strategist first and launcher last, supports
    /// interrupted-shutdown resume without double-pausing, preserves unrelated jobs, and leaves the
    /// receipt open with a retry action if any readback fails.
    /// </summary>
    public static BuildSupervisionState CloseBuild(
        BuildSupervisionState state,
        ISchedulerHost? scheduler,
        string planRevision,
        string registerRevision,
        string testedCommit,
        string integratedCommit,
        string? packageDigest,
        string[] unmetRequirements,
        DateTimeOffset now,
        Action<ClosureReceipt>? persistBeforeScheduleTouch = null,
        Action<string>? interruptAfterFirstPause = null)
    {
        if (unmetRequirements.Length > 0)
            throw new InvalidOperationException($"Cannot close build with unmet requirements: {string.Join(", ", unmetRequirements)}.");

        var dispositions = state.Leases.Select(l =>
            new WorkerDisposition(l.TaskId, l.Generation, l.Status, l.CandidateCommit, l.VerifierReceipt)).ToArray();

        var existingReadbacks = state.Closure?.JobReadbacks?.ToList() ?? [];
        var receipt = state.Closure ?? new ClosureReceipt(
            state.BuildId,
            state.Mode,
            Phase: "closing",
            planRevision,
            registerRevision,
            testedCommit,
            integratedCommit,
            packageDigest,
            state.PeakWorkers,
            state.SpentTokens,
            NotificationCount: state.NotificationCount + 1,
            ScheduleInapplicable: state.Mode == "direct",
            JobReadbacks: [],
            WorkerDispositions: dispositions,
            UnmetRequirements: [],
            RetryAction: null,
            StartedAt: now);

        // Atomic closing state persisted BEFORE touching any host schedule!
        state = state with { Phase = "closing", Closure = receipt, NotificationCount = receipt.NotificationCount };
        persistBeforeScheduleTouch?.Invoke(receipt);

        if (state.Mode == "direct")
        {
            var closed = receipt with { Phase = "closed", ScheduleInapplicable = true, ClosedAt = now };
            return state with { Phase = "closed", Closure = closed };
        }

        if (scheduler == null || string.IsNullOrWhiteSpace(state.StrategistJobId) || string.IsNullOrWhiteSpace(state.LauncherJobId))
        {
            var retry = receipt with
            {
                Phase = "open-retry-required",
                RetryAction = "Reconnect scheduler host and verify both build-owned job IDs before closing."
            };
            return state with { Phase = "closing", Closure = retry };
        }

        // Pause strategist FIRST, launcher LAST — verifying each job belongs to THIS buildId!
        var ordered = new[] { ("strategist", state.StrategistJobId), ("launcher", state.LauncherJobId) };
        var pauseCountThisPass = 0;
        foreach (var (role, jobId) in ordered)
        {
            if (existingReadbacks.Any(r => r.JobId == jobId && r.ObservedStatus == "paused"))
                continue;

            var currentJob = scheduler.ReadJob(jobId);
            if (currentJob == null || currentJob.BuildId != state.BuildId)
            {
                var retry = receipt with
                {
                    Phase = "open-retry-required",
                    JobReadbacks = existingReadbacks.ToArray(),
                    RetryAction = $"Verify job {jobId} ({role}) belongs to build {state.BuildId} and retry closure."
                };
                return state with { Phase = "closing", Closure = retry };
            }

            if (currentJob.Status != "paused")
                _ = scheduler.PauseJob(jobId);

            pauseCountThisPass++;
            if (pauseCountThisPass == 1 && interruptAfterFirstPause != null)
            {
                interruptAfterFirstPause(jobId);
            }

            var verified = scheduler.ReadJob(jobId);
            if (verified == null || verified.Status != "paused")
            {
                var retry = receipt with
                {
                    Phase = "open-retry-required",
                    JobReadbacks = existingReadbacks.ToArray(),
                    RetryAction = $"Readback for {role} job {jobId} failed or remained active; retry closure."
                };
                return state with { Phase = "closing", Closure = retry };
            }

            existingReadbacks.Add(new JobPauseReadback(jobId, role, verified.Status, now));
        }

        var finalReceipt = receipt with
        {
            Phase = "closed",
            JobReadbacks = existingReadbacks.ToArray(),
            RetryAction = null,
            ClosedAt = now
        };
        return state with { Phase = "closed", Closure = finalReceipt };
    }

    private static (BuildSupervisionState, SupervisionWakeReport) BuildWakeResult(
        BuildSupervisionState state,
        IReadOnlyList<WorkerLeaseRecord> leases,
        int newModelCalls,
        int newWorkerStarts,
        List<string> plannedActions)
    {
        var productive = leases.Count(l => l.Status == "productive");
        var pending = leases.Count(l => l.Status == "pending-setup");
        var blocked = leases.Count(l => l.Status == "blocked");
        var summary = $"phase={state.Phase} productive={productive} pending={pending} blocked={blocked} starts={newWorkerStarts} calls={newModelCalls}";
        return (state, new SupervisionWakeReport(state.BuildId, state.ObserveOnly, productive, pending, blocked,
            newModelCalls, newWorkerStarts, plannedActions.ToArray(), summary));
    }
}
