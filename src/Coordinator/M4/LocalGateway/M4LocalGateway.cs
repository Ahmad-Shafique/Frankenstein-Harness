using System.Security.Cryptography;
using System.Diagnostics;
using System.Text.Json;
using Harness.Core.M4.Contracts;
using Harness.Core.M4.LocalGateway;
using Harness.Coordinator.M4.Reading;
using Harness.Coordinator.M4.Threads;
using Harness.Infrastructure.M4.Reading;
using Harness.Infrastructure.M4.Threads;

namespace Harness.Coordinator.M4.LocalGateway;

/// <summary>
/// Local WebView gateway over the existing M4 environment, thread and reading stores. The only
/// actor, environment and route are server-owned; workspace changes are validated and recorded by
/// this gateway before any per-thread worktree is created.
/// </summary>
public sealed class M4LocalGateway : IDisposable
{
    public const string OwnerAccountId = "local-host-owner";
    public const string ClientId = "local-desktop-client";
    public const string FriendlyName = "This device";
    public const string HarnessInstanceId = "m4-local-deterministic";
    public const string ModelId = "m4-local-deterministic-v1";
    public const int MaximumPromptLength = 4000;
    public const int MaximumPageSize = 100;
    public const long MaximumSafeCursor = 9_007_199_254_740_991;
    private static readonly JsonSerializerOptions LocalJson = new(JsonSerializerDefaults.Web);

    private readonly M4EnvironmentRegistry _environments;
    private readonly M4ThreadCoordinator _threads;
    private readonly M4ReadingCoordinator _reading;
    private readonly IM4TurnBackend _backend;
    private readonly M4ActorContext _actor;
    private readonly string _environmentId;
    private readonly string _dataRoot;
    private readonly string _threadMetadataRoot;
    private readonly string _workspaceSelectionFile;
    private string? _selectedWorkspacePath;
    private int _producerIdleWaitCount;
    private bool _disposed;

    public string EnvironmentId => _environmentId;
    public M4ThreadCoordinator Threads => _threads;
    public M4ReadingCoordinator Reading => _reading;
    internal int ProducerIdleWaitCount => Volatile.Read(ref _producerIdleWaitCount);

    public M4LocalGateway(string coordinatorDirectory, IM4TurnBackend? backend = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(coordinatorDirectory);
        var root = Path.Combine(Path.GetFullPath(coordinatorDirectory), "m4-local");
        Directory.CreateDirectory(root);
        _dataRoot = Path.GetFullPath(root);
        _threadMetadataRoot = Path.Combine(_dataRoot, "thread-runtime");
        _workspaceSelectionFile = Path.Combine(_dataRoot, "workspace-selection.json");
        _selectedWorkspacePath = LoadSelectedWorkspace();
        _backend = backend ?? new M4UnavailableTurnBackend();
        _environments = new M4EnvironmentRegistry(root);

        var existing = _environments.ListHosts(OwnerAccountId)
            .SingleOrDefault(host => host.IsCurrentDevice && host.FriendlyName == FriendlyName);
        if (existing == null)
        {
            _environmentId = "env-local-" + Guid.NewGuid().ToString("N");
            var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var enrolled = _environments.EnrollHost(new M4EnrollHostRequest(
                EnvironmentId: _environmentId,
                FriendlyName: FriendlyName,
                OwnerAccountId: OwnerAccountId,
                EnrollmentSecret: secret,
                IsCurrentDevice: true,
                LabelSource: "coordinator-local-route",
                EnrolledAt: DateTimeOffset.UtcNow));
            if (!enrolled.Enrolled || enrolled.Host == null)
                throw new InvalidOperationException($"Unable to enroll the local M4 host: {enrolled.DenialReasonCode ?? "unknown"}.");
        }
        else
        {
            _environmentId = existing.EnvironmentId;
            _environments.MarkHostOnline(_environmentId, DateTimeOffset.UtcNow);
        }

        var authorization = _environments.AuthorizeActor(
            _environmentId, OwnerAccountId, ClientId, FriendlyName, rawViewerToken: null);
        _actor = authorization.Actor ?? throw new InvalidOperationException(
            $"Unable to authorize the local M4 host: {authorization.DenialReasonCode ?? "unknown"}.");

        var threadStore = new M4ThreadStore(root, _environmentId, OwnerAccountId);
        _threads = new M4ThreadCoordinator(threadStore);
        _reading = new M4ReadingCoordinator(_threads, new M4ReadingStore(root, OwnerAccountId));
    }

    public async Task<M4LocalReply> ExecuteAsync(Guid operationId, M4LocalRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (operationId == Guid.Empty) return Error("invalid_request", "invalid_command_id", "Command ID must be a non-empty UUID.");
        if (TryValidate(request, out var validationError)) return validationError!;

        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var result = request.Operation switch
            {
                "thread.list" => ListThreads(),
                "thread.get" => GetThread(request.ThreadKey!),
                "routes.list" => new M4LocalReply(true, "ok"),
                "workspace.select" => await SelectWorkspaceAsync(request.WorkspacePath!, cancellationToken),
                "thread.create" => await CreateThreadAsync(operationId, request.ModelId, request.RouteId, cancellationToken),
                "turn.send" => await SendTurnAsync(operationId, request.ThreadKey!, request.Prompt!, request.ModelId, request.RouteId, cancellationToken),
                "turn.poll" => PollTurn(request.ThreadKey!, request.NativeTurnId!, request.AfterSequence!.Value,
                    request.PageSize ?? 50),
                "turn.interrupt" => await InterruptTurnAsync(operationId, request.ThreadKey!, request.NativeTurnId!, cancellationToken),
                "review.settle" => SettleReview(operationId, request.ThreadKey!, request.CompletionId!),
                "decision.resolve" => await ResolveDecisionAsync(operationId, request.ThreadKey!, request.DecisionId!, request.Approved!.Value, cancellationToken),
                "review.undo" => UndoReview(operationId, request.ThreadKey!, request.SettlementId!, request.CompletionId!),
                _ => Error("unknown_operation", "unknown_operation", "The requested M4 operation is not supported.")
            };
            return result with { Routes = Routes(), WorkspacePath = _selectedWorkspacePath };
        }
        catch (M4BackendException error)
        {
            return Error("unavailable", error.ReasonCode, error.Message) with { Routes = Routes(), WorkspacePath = _selectedWorkspacePath };
        }
    }

    /// <summary>Reattaches the native Codex sessions stored with local thread bindings.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_backend is not IM4InteractiveTurnBackend interactive) return;
        foreach (var thread in _threads.Store.ListAll().Where(IsLocalThread))
        {
            var nativeId = thread.Identity.ActiveSegment.NativeSessionId;
            if (string.IsNullOrWhiteSpace(nativeId)) continue;
            try
            {
                await interactive.ResumeSessionAsync(thread.ThreadKey.LocalThreadId, nativeId, cancellationToken);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Console.Error.WriteLine($"Codex resume failed for {thread.ThreadKey.LocalThreadId}: {error.Message}");
            }
        }
    }

    /// <summary>Server-owned producer loop. It advances without requiring a WebView poll and resumes from committed deltas.</summary>
    public async Task RunProducerAsync(CancellationToken cancellationToken)
    {
        if (_backend is IM4InteractiveTurnBackend interactive)
        {
            await foreach (var item in interactive.ReadEventsAsync(cancellationToken))
                await ApplyBackendEventAsync(interactive, item, cancellationToken);
            return;
        }
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var active = _threads.Store.ListAll()
                .Where(IsLocalThread)
                .Where(thread => thread.ActiveWorkRunning && !string.IsNullOrWhiteSpace(thread.Identity.ActiveSegment.NativeTurnId))
                .OrderBy(thread => thread.CreatedAt)
                .ToArray();
            if (active.Length == 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
                continue;
            }

            var madeProgress = false;
            foreach (var candidate in active)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var nativeTurnId = candidate.Identity.ActiveSegment.NativeTurnId!;
                var submitted = candidate.Events.LastOrDefault(ev => ev.EventKind == "turn_submitted" &&
                    string.Equals(ev.NativeTurnId, nativeTurnId, StringComparison.Ordinal));
                if (submitted == null) continue;
                var chunks = _backend.CreateChunks(submitted.Summary);
                var committedCount = candidate.Events.Count(ev => ev.EventKind == "turn_delta" &&
                    string.Equals(ev.NativeTurnId, nativeTurnId, StringComparison.Ordinal));

                if (committedCount < chunks.Length)
                {
                    // The injected wait is deliberately outside the gate so reads and other turns continue.
                    await _backend.WaitBeforeChunkAsync(committedCount, cancellationToken);
                    var current = FindLocalThread(candidate.ThreadKey);
                    if (current is null || !current.ActiveWorkRunning ||
                        !string.Equals(current.Identity.ActiveSegment.NativeTurnId, nativeTurnId, StringComparison.Ordinal))
                        continue;
                    var delta = _threads.AppendTurnDelta(candidate.ThreadKey, _actor, nativeTurnId, committedCount,
                        chunks[committedCount]);
                    madeProgress |= delta != null && delta.Sequence > candidate.CurrentCursor;
                    continue;
                }

                var completedThread = FindLocalThread(candidate.ThreadKey);
                if (completedThread is null || !completedThread.ActiveWorkRunning ||
                    !string.Equals(completedThread.Identity.ActiveSegment.NativeTurnId, nativeTurnId, StringComparison.Ordinal))
                    continue;
                var terminalSequence = completedThread.CurrentCursor + 1;
                var completion = new M4CompletionRecord(
                    CompletionId: "completion-" + nativeTurnId,
                    ThreadKey: candidate.ThreadKey,
                    SegmentId: completedThread.Identity.ActiveSegment.SegmentId,
                    NativeTurnId: nativeTurnId,
                    IsRootCompletion: true,
                    TerminalStatus: M4TerminalStatus.Completed,
                    CompletedAt: DateTimeOffset.UtcNow,
                    Summary: _backend.CompletionSummary(submitted.Summary),
                    ChangedFilesCount: 0,
                    ArtifactsCount: 0,
                    EventSequence: terminalSequence);
                var result = _threads.RecordCompletion(candidate.ThreadKey, _actor, "complete-" + nativeTurnId, completion);
                madeProgress |= result.Receipt.Outcome == M4CommandOutcome.Applied;
            }

            if (!madeProgress)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
                Interlocked.Increment(ref _producerIdleWaitCount);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _environments.MarkHostOffline(_environmentId, DateTimeOffset.UtcNow);
        if (_backend is IM4InteractiveTurnBackend interactive) interactive.Dispose();
    }

    private M4LocalReply ListThreads()
    {
        var list = _threads.ListSidebar(_actor, _environmentId);
        if (!list.AccessAllowed || list.Sidebar == null)
            return Error("unavailable", list.DenialReasonCode ?? "host_unavailable", "The local host could not list its threads.");
        var host = HostMetadata();
        var sidebar = new M4LocalSidebar(
            list.Sidebar.NeedsAttention.Select(ToRow).ToArray(),
            list.Sidebar.Working.Select(ToRow).ToArray(),
            list.Sidebar.Settled.Select(ToRow).ToArray());
        return new M4LocalReply(true, "ok", Host: host, Route: RouteMetadata(), Sidebar: sidebar);
    }

    private M4LocalReply GetThread(M4ThreadKey threadKey)
    {
        var snapshot = BuildSnapshot(threadKey);
        return snapshot == null
            ? Error("thread_not_found", "thread_not_found", "The local thread does not exist.")
            : new M4LocalReply(true, "ok", Host: HostMetadata(), Route: RouteMetadata(), Snapshot: snapshot,
                Projection: snapshot.Projection);
    }

    private async Task<M4LocalReply> CreateThreadAsync(Guid commandId, string? requestedModelId, string? routeId,
        CancellationToken cancellationToken)
    {
        var localThreadId = "thread-" + commandId.ToString("N");
        var threadKey = new M4ThreadKey(_environmentId, localThreadId);
        var existing = _threads.Store.Find(threadKey);
        if (existing != null)
        {
            if (!IsLocalThread(existing)) return Error("thread_not_found", "thread_not_found", "The local thread does not exist.");
            var existingSnapshot = BuildSnapshot(threadKey)!;
            return new M4LocalReply(true, "ok", Host: HostMetadata(), Route: RouteMetadata(), Snapshot: existingSnapshot,
                Projection: existingSnapshot.Projection);
        }

        M4LocalRouteModel? selectedModel = null;
        if (_backend.IsAvailable || routeId != null)
        {
            if (TrySelectRoute(routeId, requestedModelId, out _, out selectedModel, out var routeError))
                return routeError!;
        }

        string? worktreePath = null;
        string? nativeSessionId = null;
        var effectiveModelId = selectedModel?.ModelId ?? _backend.ModelId;
        var segmentId = "local-segment-" + commandId.ToString("N");
        if (_backend is IM4InteractiveTurnBackend interactive)
        {
            if (string.IsNullOrWhiteSpace(_selectedWorkspacePath))
                return Error("unavailable", "workspace_not_selected", "Select a Git workspace before creating a Codex thread.");
            worktreePath = await interactive.CreateWorktreeAsync(_selectedWorkspacePath, localThreadId, cancellationToken);
            try
            {
                var session = await interactive.StartSessionAsync(localThreadId, effectiveModelId, worktreePath, cancellationToken);
                nativeSessionId = session.NativeSessionId;
                segmentId = session.SegmentId ?? segmentId;
                effectiveModelId = session.EffectiveModelId ?? effectiveModelId;
            }
            catch
            {
                await interactive.RemoveWorktreeAsync(_selectedWorkspacePath, worktreePath, CancellationToken.None);
                throw;
            }
        }
        else
        {
            nativeSessionId = "local-session-" + commandId.ToString("N");
            worktreePath = _dataRoot;
        }

        var segment = new M4ExecutionSegmentBinding(
            SegmentId: segmentId,
            HarnessInstanceId: _backend.HarnessInstanceId,
            HarnessKind: _backend.BindingHarnessKind,
            AccountRef: OwnerAccountId,
            SessionOwnership: M4SessionOwnership.Managed,
            NativeSessionId: nativeSessionId,
            NativeTurnId: null,
            EffectiveModelId: effectiveModelId,
            SegmentStartSequence: 0,
            SegmentCursor: 0);
        _threads.CreateOrBindThread(threadKey, worktreePath!, "New thread", segment, startWorking: false);
        SaveThreadMetadata(localThreadId, new ThreadRuntimeMetadata(
            _selectedWorkspacePath ?? _dataRoot, worktreePath!, [], null));
        var snapshot = BuildSnapshot(threadKey)!;
        return new M4LocalReply(true, "ok", Host: HostMetadata(), Route: RouteMetadata(), Snapshot: snapshot,
            Projection: snapshot.Projection);
    }

    private async Task<M4LocalReply> SendTurnAsync(Guid commandId, M4ThreadKey threadKey, string prompt,
        string? requestedModelId, string? routeId, CancellationToken cancellationToken)
    {
        var thread = FindLocalThread(threadKey);
        if (thread == null) return Error("thread_not_found", "thread_not_found", "The local thread does not exist.");
        if (!_backend.IsAvailable && routeId == null)
            return Error("unavailable", "no_harness_available", "No harness is available to answer this turn.");
        if (TrySelectRoute(routeId, requestedModelId ?? thread.Identity.ActiveSegment.EffectiveModelId,
                out _, out var selectedModel, out var routeError)) return routeError!;
        if (!_backend.IsAvailable)
            return new M4LocalReply(false, "unavailable", _backend.UnavailableReasonCode ?? "no_harness_available",
                _backend.UnavailableReason ?? "No harness is available to answer this turn.", Route: RouteMetadata());
        var nativeTurnId = "turn-" + commandId.ToString("N");
        var priorReceipt = thread.SettledReceipts.FirstOrDefault(receipt =>
            string.Equals(receipt.CommandId, commandId.ToString("D"), StringComparison.Ordinal) ||
            string.Equals(receipt.CommandId, commandId.ToString("N"), StringComparison.Ordinal));
        if (priorReceipt != null)
        {
            var submitted = thread.Events.FirstOrDefault(ev => ev.EventKind == "turn_submitted" &&
                string.Equals(ev.NativeTurnId, nativeTurnId, StringComparison.Ordinal));
            if (submitted == null || !string.Equals(submitted.Summary, prompt, StringComparison.Ordinal))
                return Error("invalid_request", "command_id_reused", "This command ID was already used with a different operation or payload.");
            return Submission(threadKey, nativeTurnId, submitted.Sequence - 1,
                priorReceipt with { Outcome = M4CommandOutcome.Replayed, Deduplicated = true, EffectApplied = false },
                _threads.GetProjection(threadKey, _actor));
        }
        if (thread.ActiveWorkRunning)
            return Error("busy", "turn_active", "This thread already has an active turn.");

        if (_backend is IM4InteractiveTurnBackend interactive)
        {
            var nativeSessionId = thread.Identity.ActiveSegment.NativeSessionId;
            if (string.IsNullOrWhiteSpace(nativeSessionId))
                return Error("unavailable", "native_session_missing", "The Codex session has no persisted native session id.");
            var turn = await interactive.StartTurnAsync(threadKey.LocalThreadId, nativeSessionId,
                commandId.ToString("D"), prompt, selectedModel?.ModelId ?? _backend.ModelId, cancellationToken);
            if (string.IsNullOrWhiteSpace(turn.NativeTurnId))
                return Error("uncertain", "native_turn_id_missing", "Codex accepted the turn but did not return a native turn id.");
            nativeTurnId = turn.NativeTurnId;
        }

        var result = _threads.SubmitTurn(threadKey, _actor, commandId.ToString("D"), prompt,
            nativeTurnId: nativeTurnId, effectiveModelId: selectedModel?.ModelId ?? _backend.ModelId);
        if (result.Receipt.Outcome is not (M4CommandOutcome.Applied or M4CommandOutcome.Replayed))
            return new M4LocalReply(false, "rejected", result.Receipt.ReasonCode, result.Receipt.ReasonDetail,
                Route: RouteMetadata(), Receipt: result.Receipt, Projection: result.Projection);
        var committed = FindLocalThread(threadKey)!;
        var submittedEvent = committed.Events.Last(ev => ev.EventKind == "turn_submitted" &&
            string.Equals(ev.NativeTurnId, nativeTurnId, StringComparison.Ordinal));
        return Submission(threadKey, nativeTurnId, submittedEvent.Sequence - 1, result.Receipt, result.Projection);
    }

    private M4LocalReply PollTurn(M4ThreadKey threadKey, string nativeTurnId, long afterSequence, int pageSize)
    {
        var thread = FindLocalThread(threadKey);
        if (thread == null) return Error("thread_not_found", "thread_not_found", "The local thread does not exist.");
        if (!thread.Events.Any(ev => ev.EventKind == "turn_submitted" &&
            string.Equals(ev.NativeTurnId, nativeTurnId, StringComparison.Ordinal)))
            return Error("stale_target", "turn_not_found", "The requested turn does not belong to this thread.");
        if (afterSequence > thread.CurrentCursor)
            return Error("out_of_range", "cursor_ahead_of_host", "The requested cursor is ahead of the local host.");

        var replay = _threads.ReplayEvents(new M4CursorReplayRequest(threadKey, _actor, afterSequence, MaxEvents: pageSize));
        if (replay.GapDetected)
            return Error("resync_required", replay.ResyncRequest?.Reason ?? "cursor_gap", "Reload the thread snapshot before replaying.");
        if (replay.Status == M4ReplayStatus.Denied)
            return Error("thread_not_found", replay.DenialReasonCode ?? "thread_not_found", "The local thread does not exist.");

        var matching = replay.Events.Where(ev => string.Equals(ev.NativeTurnId, nativeTurnId, StringComparison.Ordinal)).ToArray();
        var terminal = thread.Events.FirstOrDefault(ev =>
            (ev.EventKind is "root_completed" or "child_completed" ||
             ev.EventKind == "recovery_decision_requested" && ev.Summary == "Stopped") &&
            string.Equals(ev.NativeTurnId, nativeTurnId, StringComparison.Ordinal));
        var projection = _threads.GetProjection(threadKey, _actor)!;
        var metadata = terminal == null ? null : LoadThreadMetadata(threadKey.LocalThreadId);
        var terminalCompletion = terminal == null ? null : thread.RecordedCompletions
            .FirstOrDefault(completion => completion.NativeTurnId == nativeTurnId);
        var page = new M4LocalPollPage(
            ThreadKey: threadKey,
            NativeTurnId: nativeTurnId,
            AfterSequence: afterSequence,
            NextCursor: replay.NextCursor,
            EarliestCursor: thread.EarliestAvailableSequence,
            LatestCursor: thread.CurrentCursor,
            HasMore: replay.HasMore,
            Done: terminal != null && replay.NextCursor >= terminal.Sequence,
            Status: replay.Status == M4ReplayStatus.UpToDate ? "up_to_date" : "ok",
            Events: matching,
            Projection: projection,
            ChangedFiles: metadata?.ChangedFiles,
            UnifiedDiff: metadata?.UnifiedDiff,
            Completion: terminalCompletion == null ? null : ToLocalCompletion(terminalCompletion, metadata));
        return new M4LocalReply(true, "ok", Route: RouteMetadata(), Poll: page, Projection: projection);
    }

    private async Task<M4LocalReply> InterruptTurnAsync(Guid commandId, M4ThreadKey threadKey, string nativeTurnId,
        CancellationToken cancellationToken)
    {
        var thread = FindLocalThread(threadKey);
        if (thread == null) return Error("thread_not_found", "thread_not_found", "The local thread does not exist.");

        if (FindThreadReceipt(thread, commandId) is { } prior)
        {
            if (!ThreadReceiptMatchesTurnInterrupt(thread, prior, nativeTurnId))
                return Error("invalid_request", "command_id_reused", "This command ID was already used with a different operation or target.");
            return MutationResult(prior with
                {
                    Outcome = M4CommandOutcome.Replayed,
                    Deduplicated = true,
                    EffectApplied = false
                }, _threads.GetProjection(threadKey, _actor), "ok");
        }

        if (_backend is IM4InteractiveTurnBackend interactive)
        {
            var nativeSessionId = thread.Identity.ActiveSegment.NativeSessionId;
            if (string.IsNullOrWhiteSpace(nativeSessionId))
                return Error("unavailable", "native_session_missing", "The Codex session has no persisted native session id.");
            await interactive.InterruptAsync(threadKey.LocalThreadId, nativeSessionId, nativeTurnId, cancellationToken);
        }

        var result = _threads.InterruptTurn(threadKey, _actor, commandId.ToString("D"), nativeTurnId);
        var status = result.Receipt.Outcome switch
        {
            M4CommandOutcome.Applied or M4CommandOutcome.Replayed => "ok",
            M4CommandOutcome.RejectedStale => "stale_target",
            _ => "rejected"
        };
        return MutationResult(result.Receipt, result.Projection, status);
    }

    private M4LocalReply SettleReview(Guid commandId, M4ThreadKey threadKey, string completionId)
    {
        var thread = FindLocalThread(threadKey);
        if (thread == null) return Error("thread_not_found", "thread_not_found", "The local thread does not exist.");
        if (_reading.Store.FindReceipt(commandId.ToString("D")) is { } prior)
        {
            if (prior.Kind != "settle_review" || prior.EnvironmentId != threadKey.EnvironmentId ||
                prior.LocalThreadId != threadKey.LocalThreadId || prior.TargetId != completionId)
                return Error("invalid_request", "command_id_reused", "This command ID was already used with a different operation or target.");
        }
        else if (FindThreadReceipt(thread, commandId) is { } priorThread &&
                 !ThreadReceiptMatches(thread, priorThread, "review_settled", completionId))
        {
            return Error("invalid_request", "command_id_reused", "This command ID was already used with a different operation or target.");
        }
        var result = _reading.SettleReview(threadKey, _actor, commandId.ToString("D"), completionId);
        return MutationResult(result.Receipt, result.Projection, result.Receipt.Outcome is M4CommandOutcome.Applied or M4CommandOutcome.Replayed
            ? "ok" : result.Receipt.Outcome == M4CommandOutcome.RejectedStale ? "stale_target" : "rejected");
    }

    private async Task<M4LocalReply> ResolveDecisionAsync(Guid commandId, M4ThreadKey threadKey, string decisionId,
        bool approved, CancellationToken cancellationToken)
    {
        var thread = FindLocalThread(threadKey);
        if (thread == null) return Error("thread_not_found", "thread_not_found", "The local thread does not exist.");
        var prior = thread.SettledReceipts.FirstOrDefault(receipt => receipt.CommandId == commandId.ToString("D"));
        if (prior != null)
        {
            var priorEvent = thread.Events.FirstOrDefault(ev => ev.Sequence == prior.ResultingCursor);
            if (priorEvent?.DecisionId != decisionId ||
                priorEvent.EventKind != (approved ? "decision_approved" : "decision_denied"))
                return Error("invalid_request", "command_id_reused", "This command ID was already used with a different operation or target.");
            return MutationResult(prior with { Outcome = M4CommandOutcome.Replayed, Deduplicated = true, EffectApplied = false },
                _threads.GetProjection(threadKey, _actor), "ok");
        }
        if (_backend is IM4InteractiveTurnBackend interactive)
        {
            var nativeSessionId = thread.Identity.ActiveSegment.NativeSessionId;
            if (string.IsNullOrWhiteSpace(nativeSessionId))
                return Error("unavailable", "native_session_missing", "The Codex session has no persisted native session id.");
            await interactive.ResolveDecisionAsync(threadKey.LocalThreadId, nativeSessionId, decisionId, approved, cancellationToken);
        }
        var result = _threads.ResolveDecision(threadKey, _actor, commandId.ToString("D"), decisionId, approved);
        return MutationResult(result.Receipt, result.Projection,
            result.Receipt.Outcome == M4CommandOutcome.Applied ? "ok" : "stale_target", approved);
    }

    private M4LocalReply UndoReview(Guid commandId, M4ThreadKey threadKey, string settlementId, string completionId)
    {
        var thread = FindLocalThread(threadKey);
        if (thread == null) return Error("thread_not_found", "thread_not_found", "The local thread does not exist.");
        if (_reading.Store.FindReceipt(commandId.ToString("D")) is { } prior)
        {
            if (prior.Kind != "undo_settlement" || prior.EnvironmentId != threadKey.EnvironmentId ||
                prior.LocalThreadId != threadKey.LocalThreadId || prior.TargetId != settlementId ||
                prior.TargetCompletionId is { } priorCompletion && priorCompletion != completionId)
                return Error("invalid_request", "command_id_reused", "This command ID was already used with a different operation or target.");
        }
        else if (FindThreadReceipt(thread, commandId) is { } priorThread &&
                 !ThreadReceiptMatches(thread, priorThread, "settlement_undone", completionId))
        {
            return Error("invalid_request", "command_id_reused", "This command ID was already used with a different operation or target.");
        }
        var result = _reading.UndoSettlement(threadKey, _actor, commandId.ToString("D"), settlementId, completionId);
        return MutationResult(result.Receipt, result.Projection,
            result.Receipt.Outcome is M4CommandOutcome.Applied or M4CommandOutcome.Replayed ? "ok" : "stale_target");
    }

    private async Task<M4LocalReply> SelectWorkspaceAsync(string requestedPath, CancellationToken cancellationToken)
    {
        var fullPath = Path.GetFullPath(requestedPath);
        if (!Directory.Exists(fullPath))
            return Error("invalid_request", "workspace_not_found", "The selected workspace directory does not exist.");
        var git = await RunGitAsync(fullPath, ["rev-parse", "--show-toplevel"], cancellationToken);
        if (git.ExitCode != 0)
            return Error("invalid_request", "workspace_not_git", "Select a directory inside a Git repository.");
        _selectedWorkspacePath = Path.GetFullPath(git.Output.Trim());
        Directory.CreateDirectory(_dataRoot);
        var temporary = _workspaceSelectionFile + ".tmp";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(new { workspacePath = _selectedWorkspacePath }, LocalJson), cancellationToken);
        File.Move(temporary, _workspaceSelectionFile, overwrite: true);
        return new M4LocalReply(true, "ok", WorkspacePath: _selectedWorkspacePath);
    }

    private bool TrySelectRoute(string? requestedRouteId, string? requestedModelId,
        out M4LocalRouteCapability? selectedRoute, out M4LocalRouteModel? selectedModel, out M4LocalReply? error)
    {
        selectedRoute = null;
        selectedModel = null;
        error = null;
        var routes = Routes();
        selectedRoute = requestedRouteId == null
            ? routes.FirstOrDefault(route => route.Available)
            : routes.FirstOrDefault(route => string.Equals(route.Id, requestedRouteId, StringComparison.Ordinal));
        if (selectedRoute == null)
        {
            error = Error("unavailable", "route_not_found", "The requested harness route is not published.");
            return true;
        }
        if (!selectedRoute.Available)
        {
            error = Error("unavailable", selectedRoute.Reason ?? "route_unavailable",
                selectedRoute.Label + " is unavailable on this host.");
            return true;
        }
        if (!_backend.IsAvailable)
        {
            error = Error("unavailable", _backend.UnavailableReasonCode ?? "no_harness_available",
                _backend.UnavailableReason ?? "No harness is available to answer this turn.");
            return true;
        }
        if (requestedModelId != null)
        {
            selectedModel = (selectedRoute.Models ?? []).FirstOrDefault(model => model.ModelId == requestedModelId);
            if (selectedModel == null)
            {
                error = Error("unavailable", "model_not_found", "The selected model is not published for this route.");
                return true;
            }
            if (selectedModel.Availability == "unavailable")
            {
                error = Error("unavailable", selectedModel.UnavailableReason ?? "model_unavailable",
                    selectedModel.DisplayName + " is unavailable.");
                return true;
            }
        }
        else selectedModel = (selectedRoute.Models ?? []).FirstOrDefault(model => model.IsDefault) ?? (selectedRoute.Models ?? []).FirstOrDefault();
        return false;
    }

    private async Task ApplyBackendEventAsync(IM4InteractiveTurnBackend interactive, M4BackendEvent item,
        CancellationToken cancellationToken)
    {
        if (item.EventKind is not ("approval_requested" or "agent_message_delta" or "turn_completed" or "turn_interrupted")) return;
        var key = new M4ThreadKey(_environmentId, item.LocalThreadId);
        M4StoredThread? thread = null;
        // App-server notifications can precede the turn/start response. Wait until the submitted
        // turn is durably bound before allocating local event sequence numbers.
        for (var attempt = 0; attempt < 100; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            thread = FindLocalThread(key);
            if (thread != null && string.Equals(thread.Identity.ActiveSegment.NativeTurnId, item.NativeTurnId, StringComparison.Ordinal)) break;
            await Task.Delay(20, cancellationToken);
        }
        if (thread == null || string.IsNullOrWhiteSpace(item.NativeTurnId) ||
            !string.Equals(thread.Identity.ActiveSegment.NativeTurnId, item.NativeTurnId, StringComparison.Ordinal) || !thread.ActiveWorkRunning)
            return;

        if (item.EventKind == "approval_requested")
        {
            if (string.IsNullOrWhiteSpace(item.DecisionId) || thread.PendingApprovalIds.Contains(item.DecisionId, StringComparer.Ordinal)) return;
            _threads.RecordDecisionRequested(key, _actor, "approval-" + item.DecisionId,
                M4AttentionReason.ApprovalNeeded, item.DecisionId, item.Summary);
            return;
        }
        if (item.EventKind == "agent_message_delta")
        {
            var chunkIndex = thread.Events.Count(ev => ev.EventKind == "turn_delta" && ev.NativeTurnId == item.NativeTurnId);
            _threads.AppendTurnDelta(key, _actor, item.NativeTurnId, chunkIndex, item.Summary);
            return;
        }
        if (item.EventKind == "turn_interrupted") return;

        var worktreePath = thread.Identity.WorkspacePath;
        var changes = await interactive.ReadChangesAsync(worktreePath, cancellationToken);
        var metadata = LoadThreadMetadata(item.LocalThreadId) ?? new ThreadRuntimeMetadata(_selectedWorkspacePath ?? _dataRoot, worktreePath, [], null);
        SaveThreadMetadata(item.LocalThreadId, metadata with
        {
            WorktreePath = worktreePath,
            ChangedFiles = changes.ChangedFiles,
            UnifiedDiff = changes.UnifiedDiff,
        });
        thread = FindLocalThread(key);
        if (thread == null || !thread.ActiveWorkRunning || thread.Identity.ActiveSegment.NativeTurnId != item.NativeTurnId) return;
        var replyText = string.Concat(thread.Events.Where(ev => ev.EventKind == "turn_delta" && ev.NativeTurnId == item.NativeTurnId)
            .OrderBy(ev => ev.Sequence).Select(ev => ev.Summary));
        var completion = new M4CompletionRecord(
            CompletionId: item.CompletionId ?? "completion-" + item.NativeTurnId,
            ThreadKey: key,
            SegmentId: thread.Identity.ActiveSegment.SegmentId,
            NativeTurnId: item.NativeTurnId,
            IsRootCompletion: true,
            TerminalStatus: M4TerminalStatus.Completed,
            CompletedAt: DateTimeOffset.UtcNow,
            Summary: string.IsNullOrWhiteSpace(replyText) ? item.Summary : replyText,
            ChangedFilesCount: changes.ChangedFiles.Length,
            ArtifactsCount: 0,
            EventSequence: thread.CurrentCursor + 1);
        _threads.RecordCompletion(key, _actor, "complete-" + item.NativeTurnId, completion);
    }

    private M4LocalRouteCapability[] Routes()
    {
        if (_backend is IM4InteractiveTurnBackend interactive) return interactive.Routes.ToArray();
        var models = _backend.IsAvailable
            ? new[] { new M4LocalRouteModel(_backend.ModelId, _backend.ModelDisplayName, "available", null, true) }
            : Array.Empty<M4LocalRouteModel>();
        var primary = _backend.IsAvailable
            ? new M4LocalRouteCapability("local_stub", "Local stub (test only)", true, null, models)
            : new M4LocalRouteCapability("codex", "Codex", false,
                _backend.UnavailableReasonCode ?? "codex_binary_not_found");
        return [primary, new M4LocalRouteCapability("deepseek_harness", "DeepSeek Harness", false,
            "dsh_unavailable_on_linux_and_acp_resume_unqualified")];
    }

    private string? LoadSelectedWorkspace()
    {
        try
        {
            if (!File.Exists(_workspaceSelectionFile)) return null;
            using var document = JsonDocument.Parse(File.ReadAllText(_workspaceSelectionFile));
            var value = document.RootElement.TryGetProperty("workspacePath", out var pathValue) ? pathValue.GetString() : null;
            return !string.IsNullOrWhiteSpace(value) && Directory.Exists(value) ? Path.GetFullPath(value) : null;
        }
        catch { return null; }
    }

    private string ThreadMetadataPath(string localThreadId)
    {
        var safeId = new string(localThreadId.Select(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' ? character : '_').ToArray());
        return Path.Combine(_threadMetadataRoot, safeId + ".json");
    }

    private ThreadRuntimeMetadata? LoadThreadMetadata(string localThreadId)
    {
        try
        {
            var file = ThreadMetadataPath(localThreadId);
            return File.Exists(file) ? JsonSerializer.Deserialize<ThreadRuntimeMetadata>(File.ReadAllText(file), LocalJson) : null;
        }
        catch { return null; }
    }

    private void SaveThreadMetadata(string localThreadId, ThreadRuntimeMetadata metadata)
    {
        Directory.CreateDirectory(_threadMetadataRoot);
        var file = ThreadMetadataPath(localThreadId);
        var temporary = file + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(metadata, LocalJson));
        File.Move(temporary, file, overwrite: true);
    }

    private static async Task<(int ExitCode, string Output)> RunGitAsync(string directory, string[] arguments,
        CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = directory, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add("-C"); start.ArgumentList.Add(directory);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        if (!process.Start()) throw new IOException("Unable to start git.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var value = await output;
        _ = await error;
        return (process.ExitCode, value);
    }

    private M4LocalThreadSnapshot? BuildSnapshot(M4ThreadKey threadKey)
    {
        var thread = FindLocalThread(threadKey);
        if (thread == null) return null;
        var view = _reading.GetReadingViewSnapshot(threadKey, _actor);
        var latestCompletion = string.IsNullOrWhiteSpace(thread.LatestRootCompletionId)
            ? null
            : thread.RecordedCompletions.FirstOrDefault(completion => completion.CompletionId == thread.LatestRootCompletionId);
        var activeTurnId = thread.ActiveWorkRunning ? thread.Identity.ActiveSegment.NativeTurnId : null;
        var activePrompt = activeTurnId == null ? null : thread.Events.LastOrDefault(ev => ev.EventKind == "turn_submitted" &&
            string.Equals(ev.NativeTurnId, activeTurnId, StringComparison.Ordinal))?.Summary;
        var metadata = LoadThreadMetadata(threadKey.LocalThreadId);
        return new M4LocalThreadSnapshot(
            ThreadKey: threadKey,
            Title: thread.Identity.Title,
            WorkspacePath: thread.Identity.WorkspacePath,
            ActiveSegment: thread.Identity.ActiveSegment,
            Projection: M4ReviewProjector.Project(thread, _actor.AccountId),
            Events: thread.Events.OrderBy(ev => ev.Sequence).ToArray(),
            LatestCompletion: latestCompletion == null ? null : ToLocalCompletion(latestCompletion, metadata),
            PendingDecision: ResolvePendingDecision(thread),
            ActiveNativeTurnId: activeTurnId,
            ActivePrompt: activePrompt,
            ThroughCursor: thread.CurrentCursor,
            Reading: new M4LocalReadingMetadata(view.DurableReadPosition,
                view.SinceYouLastLooked?.AnchorSequence ?? thread.CurrentCursor + 1,
                view.ReviewReopened, view.ReconnectQuietUntil),
            WorktreePath: thread.Identity.WorkspacePath,
            ChangedFiles: metadata?.ChangedFiles,
            UnifiedDiff: metadata?.UnifiedDiff);
    }

    private static M4LocalCompletionRecord ToLocalCompletion(M4CompletionRecord completion, ThreadRuntimeMetadata? metadata) =>
        new(completion.CompletionId, completion.ThreadKey, completion.SegmentId, completion.NativeTurnId,
            completion.IsRootCompletion, completion.TerminalStatus, completion.CompletedAt, completion.Summary,
            completion.ChangedFilesCount, completion.ArtifactsCount, completion.EventSequence,
            metadata?.ChangedFiles, metadata?.UnifiedDiff);

    private M4LocalDecision? ResolvePendingDecision(M4StoredThread thread)
    {
        var candidates = new[]
        {
            (Ids: thread.PendingApprovalIds, Kind: "approval", EventKind: "approval_requested"),
            (Ids: thread.PendingQuestionIds, Kind: "question", EventKind: "question_requested"),
            (Ids: thread.PendingRecoveryDecisionIds, Kind: "recovery_decision", EventKind: "recovery_decision_requested")
        };
        foreach (var candidate in candidates)
        {
            foreach (var decisionId in candidate.Ids)
            {
                var ev = thread.Events.LastOrDefault(item => item.EventKind == candidate.EventKind && item.DecisionId == decisionId);
                return new M4LocalDecision(decisionId, candidate.Kind, ev?.Summary ?? "A decision is required.");
            }
        }
        return null;
    }

    private M4StoredThread? FindLocalThread(M4ThreadKey key)
    {
        if (!string.Equals(key.EnvironmentId, _environmentId, StringComparison.Ordinal)) return null;
        var thread = _threads.GetThread(key, _actor);
        return thread != null && IsLocalThread(thread) ? thread : null;
    }

    private static M4CommandReceipt? FindThreadReceipt(M4StoredThread thread, Guid commandId)
    {
        var dashed = commandId.ToString("D");
        var compact = commandId.ToString("N");
        return thread.SettledReceipts.FirstOrDefault(receipt =>
            string.Equals(receipt.CommandId, dashed, StringComparison.Ordinal) ||
            string.Equals(receipt.CommandId, compact, StringComparison.Ordinal));
    }

    private static bool ThreadReceiptMatches(M4StoredThread thread, M4CommandReceipt receipt,
        string eventKind, string completionId) =>
        thread.Events.Any(item => item.Sequence == receipt.ResultingCursor &&
            item.EventKind == eventKind && item.CompletionId == completionId);

    private static bool ThreadReceiptMatchesTurnInterrupt(M4StoredThread thread, M4CommandReceipt receipt,
        string nativeTurnId) =>
        thread.Events.Any(item => item.Sequence == receipt.ResultingCursor &&
            item.EventKind == "recovery_decision_requested" && item.Summary == "Stopped" &&
            string.Equals(item.NativeTurnId, nativeTurnId, StringComparison.Ordinal));

    private bool IsLocalThread(M4StoredThread thread) =>
        string.Equals(thread.ThreadKey.EnvironmentId, _environmentId, StringComparison.Ordinal) &&
        string.Equals(thread.Identity.OwnerAccountId, OwnerAccountId, StringComparison.Ordinal) &&
        string.Equals(thread.Identity.ActiveSegment.HarnessInstanceId, _backend.HarnessInstanceId, StringComparison.Ordinal);

    private M4LocalThreadRow ToRow(M4SidebarThreadEntry entry) => new(
        entry.Identity.ThreadKey,
        entry.Identity.Title,
        entry.Identity.WorkspacePath,
        entry.Identity.ActiveSegment,
        entry.Projection,
        entry.CurrentCursor,
        entry.UpdatedAt,
        entry.Identity.WorkspacePath);

    private M4LocalHostMetadata HostMetadata()
    {
        var host = _environments.ListHosts(OwnerAccountId).Single(item => item.EnvironmentId == _environmentId);
        return new M4LocalHostMetadata(host.EnvironmentId, host.FriendlyName, host.DisplayLabel,
            host.OwnerAccountId, host.ConnectionStatus switch
            {
                M4HostConnectionStatus.Online => "online",
                M4HostConnectionStatus.Offline => "offline",
                M4HostConnectionStatus.Reconnecting => "reconnecting",
                _ => "unauthorized"
            }, host.IsCurrentDevice, host.LastConfirmedAt,
            string.IsNullOrWhiteSpace(_selectedWorkspacePath) ? null : Path.GetFileName(_selectedWorkspacePath));
    }

    private M4LocalRouteMetadata RouteMetadata() => new(
        _backend.HarnessInstanceId,
        _backend.HarnessKind,
        _backend.DisplayName,
        _backend.AccountAlias,
        _backend.ModelId,
        _backend.ModelDisplayName,
        _backend.Capabilities.ToArray());

    private static M4LocalReply Submission(M4ThreadKey key, string turnId, long cursor,
        M4CommandReceipt receipt, M4ThreadReviewProjection? projection) =>
        new(true, "ok", Submission: new M4LocalTurnSubmission(key, turnId, cursor, receipt, projection), Projection: projection);

    private M4LocalReply MutationResult(M4CommandReceipt receipt, M4ThreadReviewProjection? projection,
        string status, bool? approved = null) =>
        new(receipt.Outcome is M4CommandOutcome.Applied or M4CommandOutcome.Replayed,
            status, receipt.ReasonCode, receipt.ReasonDetail, Route: RouteMetadata(), Receipt: receipt,
            Projection: projection, Approved: approved);

    private static M4LocalReply Error(string status, string reasonCode, string reason) =>
        new(false, status, reasonCode, reason);

    private static bool TryValidate(M4LocalRequest request, out M4LocalReply? error)
    {
        error = null;
        var allowed = request.Operation switch
        {
            "routes.list" or "thread.list" => Array.Empty<string>(),
            "thread.create" => ["modelId", "routeId"],
            "workspace.select" => ["workspacePath"],
            "thread.get" => ["threadKey"],
            "turn.send" => ["threadKey", "prompt", "modelId", "routeId"],
            "turn.poll" => ["threadKey", "nativeTurnId", "afterSequence", "pageSize"],
            "turn.interrupt" => ["threadKey", "nativeTurnId"],
            "review.settle" => ["threadKey", "completionId"],
            "decision.resolve" => ["threadKey", "decisionId", "approved"],
            "review.undo" => ["threadKey", "settlementId", "completionId"],
            _ => null
        };
        if (allowed == null)
        {
            error = Error("unknown_operation", "unknown_operation", "The requested M4 operation is not supported.");
            return true;
        }
        if (HasUnexpectedFields(request, allowed))
        {
            error = Error("invalid_request", "unexpected_argument", "The operation contains an unsupported argument.");
            return true;
        }
        bool HasKey() => request.ThreadKey is { } key &&
            !string.IsNullOrWhiteSpace(key.EnvironmentId) && key.EnvironmentId.Length <= 200 &&
            !string.IsNullOrWhiteSpace(key.LocalThreadId) && key.LocalThreadId.Length <= 200;
        var valid = request.Operation switch
        {
            "routes.list" or "thread.list" => true,
            "thread.create" => OptionalLength(request.ModelId, 200) && OptionalLength(request.RouteId, 200),
            "workspace.select" => !string.IsNullOrWhiteSpace(request.WorkspacePath) &&
                request.WorkspacePath.Length <= 4096 && Path.IsPathFullyQualified(request.WorkspacePath),
            "thread.get" => HasKey(),
            "turn.send" => HasKey() && !string.IsNullOrWhiteSpace(request.Prompt) && request.Prompt.Length <= MaximumPromptLength &&
                OptionalLength(request.ModelId, 200) && OptionalLength(request.RouteId, 200),
            "turn.poll" => HasKey() && !string.IsNullOrWhiteSpace(request.NativeTurnId) && request.NativeTurnId.Length <= 200 &&
                request.AfterSequence is >= 0 and <= MaximumSafeCursor && request.PageSize is null or (>= 1 and <= MaximumPageSize),
            "turn.interrupt" => HasKey() && !string.IsNullOrWhiteSpace(request.NativeTurnId) && request.NativeTurnId.Length <= 200,
            "review.settle" => HasKey() && !string.IsNullOrWhiteSpace(request.CompletionId) && request.CompletionId.Length <= 200,
            "decision.resolve" => HasKey() && !string.IsNullOrWhiteSpace(request.DecisionId) && request.DecisionId.Length <= 200 && request.Approved != null,
            "review.undo" => HasKey() && !string.IsNullOrWhiteSpace(request.SettlementId) && request.SettlementId.Length <= 200 &&
                !string.IsNullOrWhiteSpace(request.CompletionId) && request.CompletionId.Length <= 200,
            _ => false
        };
        if (!valid)
            error = Error("invalid_request", "invalid_arguments", "Required operation arguments are missing or outside their bounds.");
        return error != null;

        static bool OptionalLength(string? value, int maximum) => value == null || value.Length <= maximum;
    }

    private static bool HasUnexpectedFields(M4LocalRequest request, string[] allowed)
    {
        var fields = new (string Name, bool Present)[]
        {
            ("threadKey", request.ThreadKey != null), ("nativeTurnId", request.NativeTurnId != null),
            ("prompt", request.Prompt != null), ("afterSequence", request.AfterSequence != null),
            ("pageSize", request.PageSize != null), ("completionId", request.CompletionId != null),
            ("decisionId", request.DecisionId != null), ("approved", request.Approved != null),
            ("settlementId", request.SettlementId != null), ("modelId", request.ModelId != null),
            ("workspacePath", request.WorkspacePath != null), ("routeId", request.RouteId != null)
        };
        return fields.Any(field => field.Present && !allowed.Contains(field.Name, StringComparer.Ordinal));
    }

    private sealed record ThreadRuntimeMetadata(string WorkspacePath, string WorktreePath,
        M4LocalChangedFile[] ChangedFiles, string? UnifiedDiff);
}
