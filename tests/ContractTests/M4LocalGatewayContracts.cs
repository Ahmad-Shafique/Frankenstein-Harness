using System.Diagnostics;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Text.Json;
using Harness.Coordinator;
using Harness.Coordinator.M4.LocalGateway;
using Harness.Coordinator.M4.Threads;
using Harness.Core;
using Harness.Core.M4.Contracts;
using Harness.Core.M4.LocalGateway;
using Harness.Infrastructure;
using Harness.Infrastructure.M4.Reading;
using Harness.Infrastructure.M4.Threads;
using Harness.Providers;

internal static class M4LocalGatewayContracts
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        VerifyStoppedApprovalKeepsThreadSettled(check);
        await VerifyReadSnapshotDoesNotWriteAndIdleProducerYieldsAsync(check);
        await VerifyInterruptAsync(check);
        try
        {
            await RunPipeAsync(check);
        }
        catch (Exception error) when (IsSocketPermissionError(error))
        {
            if (!string.Equals(Environment.GetEnvironmentVariable("FH_ALLOW_INPROC_FALLBACK"), "1",
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Unix socket permission was denied for the m4-local named-pipe round trip; " +
                    "set FH_ALLOW_INPROC_FALLBACK=1 only to run the explicit in-process sandbox fallback.", error);
            }

            Console.WriteLine("PENDING-SOCKET-SANDBOX: Unix socket permission denied; running m4-local in-process fallback by explicit opt-in.");
            await RunInProcessAsync(check);
        }
    }

    private static async Task VerifyInterruptAsync(Action<bool, string> check)
    {
        using var rootDirectory = new ContractTempDirectory("harness-m4-local-interrupt-");
        var root = rootDirectory.Path;
        var secondChunkStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSecondChunk = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondChunkReturned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var providerCallsAfterSecondChunk = 0;
        var stop = new CancellationTokenSource();
        M4LocalGateway? gateway = null;
        Task? producer = null;
        var provider = new M4LocalTurnProvider(async (index, cancellationToken) =>
        {
            if (index == 1)
            {
                secondChunkStarted.TrySetResult();
                try { await releaseSecondChunk.Task.WaitAsync(cancellationToken); }
                finally { secondChunkReturned.TrySetResult(); }
            }
            else if (index > 1)
            {
                Interlocked.Increment(ref providerCallsAfterSecondChunk);
            }
        });

        async Task<M4LocalReply> ExecuteAsync(M4LocalGateway target, Guid id, M4LocalRequest request) =>
            await target.ExecuteAsync(id, request, stop.Token);

        async Task<M4LocalThreadSnapshot> WaitForSnapshotAsync(M4LocalGateway target,
            M4ThreadKey key, Func<M4LocalThreadSnapshot, bool> predicate)
        {
            var deadline = DateTimeOffset.UtcNow.AddSeconds(12);
            M4LocalThreadSnapshot? latest = null;
            while (DateTimeOffset.UtcNow < deadline)
            {
                latest = (await ExecuteAsync(target, Guid.NewGuid(), new M4LocalRequest("thread.get", key))).Snapshot;
                if (latest != null && predicate(latest)) return latest;
                await Task.Delay(20);
            }
            throw new TimeoutException($"Timed out waiting for interrupt state; cursor={latest?.ThroughCursor}.");
        }

        try
        {
            Directory.CreateDirectory(root);
            gateway = new M4LocalGateway(root, new M4StubTurnBackend(provider));
            producer = gateway.RunProducerAsync(stop.Token);
            var created = await ExecuteAsync(gateway, Guid.NewGuid(), new M4LocalRequest("thread.create"));
            var key = created.Snapshot!.ThreadKey;
            const string prompt = "Stop this local turn while its next chunk is held.";
            var submitted = await ExecuteAsync(gateway, Guid.NewGuid(),
                new M4LocalRequest("turn.send", key, Prompt: prompt));
            var nativeTurnId = submitted.Submission!.NativeTurnId;
            await secondChunkStarted.Task.WaitAsync(TimeSpan.FromSeconds(12));
            var beforeInterrupt = await ExecuteAsync(gateway, Guid.NewGuid(), new M4LocalRequest("thread.get", key));
            var cursorBeforeInterrupt = beforeInterrupt.Snapshot!.ThroughCursor;

            var staleTurn = await ExecuteAsync(gateway, Guid.NewGuid(),
                new M4LocalRequest("turn.interrupt", key, "stale-native-turn"));
            var afterStaleTurn = await ExecuteAsync(gateway, Guid.NewGuid(), new M4LocalRequest("thread.get", key));
            var missingTurnId = await ExecuteAsync(gateway, Guid.NewGuid(),
                new M4LocalRequest("turn.interrupt", ThreadKey: key));
            var missingArguments = await ExecuteAsync(gateway, Guid.NewGuid(), new M4LocalRequest("turn.interrupt"));
            var extraArgument = await ExecuteAsync(gateway, Guid.NewGuid(),
                new M4LocalRequest("turn.interrupt", key, nativeTurnId, Prompt: "not accepted"));
            var foreignThread = await ExecuteAsync(gateway, Guid.NewGuid(),
                new M4LocalRequest("turn.interrupt", new M4ThreadKey("env-foreign", key.LocalThreadId), nativeTurnId));
            var unknownThread = await ExecuteAsync(gateway, Guid.NewGuid(),
                new M4LocalRequest("turn.interrupt", new M4ThreadKey(key.EnvironmentId, "missing-thread"), nativeTurnId));
            check(staleTurn.Status == "stale_target" && staleTurn.ReasonCode == "stale_fence" &&
                afterStaleTurn.Snapshot?.ThroughCursor == cursorBeforeInterrupt &&
                afterStaleTurn.Snapshot.ActiveNativeTurnId == nativeTurnId &&
                afterStaleTurn.Snapshot.Projection == beforeInterrupt.Snapshot.Projection &&
                missingTurnId is { Status: "invalid_request", ReasonCode: "invalid_arguments" } &&
                missingArguments is { Status: "invalid_request", ReasonCode: "invalid_arguments" } &&
                extraArgument is { Status: "invalid_request", ReasonCode: "unexpected_argument" } &&
                foreignThread.Status == "thread_not_found" && unknownThread.Status == "thread_not_found",
                "m4-local interrupt rejects stale, malformed, foreign, and unknown targets without changing thread state");

            var interruptId = Guid.NewGuid();
            var interrupted = await ExecuteAsync(gateway, interruptId,
                new M4LocalRequest("turn.interrupt", key, nativeTurnId));
            releaseSecondChunk.TrySetResult();
            await secondChunkReturned.Task.WaitAsync(TimeSpan.FromSeconds(12));
            var stopped = await WaitForSnapshotAsync(gateway, key, snapshot =>
                snapshot.ActiveNativeTurnId == null && snapshot.Events.Any(item =>
                    item.EventKind == "recovery_decision_requested" && item.NativeTurnId == nativeTurnId));
            await Task.Delay(150);
            var stoppedAgain = await ExecuteAsync(gateway, Guid.NewGuid(), new M4LocalRequest("thread.get", key));
            var pollAfterDelta = await ExecuteAsync(gateway, Guid.NewGuid(), new M4LocalRequest("turn.poll", key,
                nativeTurnId, AfterSequence: cursorBeforeInterrupt, PageSize: 8));
            var terminalPoll = await ExecuteAsync(gateway, Guid.NewGuid(), new M4LocalRequest("turn.poll", key,
                nativeTurnId, AfterSequence: stopped.ThroughCursor, PageSize: 8));
            var staleAfterStop = await ExecuteAsync(gateway, Guid.NewGuid(),
                new M4LocalRequest("turn.interrupt", key, nativeTurnId));
            check(interrupted is { Success: true, Status: "ok", Projection.Group: M4ThreadGroup.NeedsAttention,
                    Projection.AttentionReason: M4AttentionReason.RecoveryDecision,
                    Projection.ActiveWorkRunning: false } &&
                interrupted.Receipt is { Outcome: M4CommandOutcome.Applied, ReasonCode: "stopped", ReasonDetail: "Stopped" } &&
                stopped.PendingDecision is { Kind: "recovery_decision", Summary: "Stopped" } &&
                stopped.Projection.Group == M4ThreadGroup.NeedsAttention && stopped.Projection.AttentionReason == M4AttentionReason.RecoveryDecision &&
                stopped.Events.Count(item => item.EventKind == "turn_delta") == 1 &&
                stoppedAgain.Snapshot?.ThroughCursor == stopped.ThroughCursor &&
                stopped.ActiveSegment.NativeTurnId == null &&
                stoppedAgain.Snapshot.Events.All(item => item.EventKind != "root_completed") &&
                Volatile.Read(ref providerCallsAfterSecondChunk) == 0 &&
                pollAfterDelta.Poll is { Done: true } && pollAfterDelta.Poll.Events.All(item => item.EventKind != "turn_delta") &&
                terminalPoll.Poll is { Done: true, Events.Length: 0 } && staleAfterStop.Status == "stale_target",
                "m4-local interrupt stops provider output, exposes Stopped attention and ends polling without normal completion");

            var originalCursor = stopped.ThroughCursor;
            var originalReceiptId = interrupted.Receipt!.ReceiptId;
            var originalReceiptTime = interrupted.Receipt.AppliedAt;
            await stop.CancelAsync();
            try { await producer; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            producer = null;
            gateway.Dispose();
            gateway = null;

            using var reloaded = new M4LocalGateway(root, new M4StubTurnBackend(provider));
            var replay = await reloaded.ExecuteAsync(interruptId, new M4LocalRequest("turn.interrupt", key, nativeTurnId), default);
            var afterReplay = await reloaded.ExecuteAsync(Guid.NewGuid(), new M4LocalRequest("thread.get", key), default);
            var reusedId = await reloaded.ExecuteAsync(interruptId,
                new M4LocalRequest("turn.interrupt", key, "different-native-turn"), default);
            check(replay is { Success: true, Status: "ok", Receipt.Outcome: M4CommandOutcome.Replayed,
                    Receipt.Deduplicated: true, Receipt.EffectApplied: false,
                    Receipt.ReasonCode: "stopped", Receipt.ReasonDetail: "Stopped" } &&
                replay.Receipt.ReceiptId == originalReceiptId && replay.Receipt.AppliedAt == originalReceiptTime &&
                afterReplay.Snapshot?.ThroughCursor == originalCursor &&
                afterReplay.Snapshot?.ActiveNativeTurnId == null &&
                reusedId is { Status: "invalid_request", ReasonCode: "command_id_reused" },
                "m4-local interrupt retry after reload returns the durable receipt without applying a second effect");
        }
        finally
        {
            releaseSecondChunk.TrySetResult();
            if (producer != null)
            {
                await stop.CancelAsync();
                try { await producer; }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            }
            gateway?.Dispose();
            stop.Dispose();
        }
    }

    private static void VerifyStoppedApprovalKeepsThreadSettled(Action<bool, string> check)
    {
        using var rootDirectory = new ContractTempDirectory("harness-m4-local-stopped-approval-");
        const string environmentId = "env-stopped-approval";
        const string ownerAccountId = "local-host-owner";
        const string stopCommandId = "stop-active-turn";
        const string nativeTurnId = "native-turn-to-stop";
        var threadKey = new M4ThreadKey(environmentId, "thread-stopped-approval");
        var actor = new M4ActorContext(ownerAccountId, "client-test", "Test device");
        var coordinator = new M4ThreadCoordinator(
            new M4ThreadStore(rootDirectory.Path, environmentId, ownerAccountId));
        coordinator.CreateOrBindThread(threadKey, rootDirectory.Path, "Stopped approval",
            new M4ExecutionSegmentBinding("segment-stopped-approval", M4LocalGateway.HarnessInstanceId,
                M4HarnessKind.LocalStub, ownerAccountId, M4SessionOwnership.Managed,
                "native-session", nativeTurnId, M4LocalGateway.ModelId, 0, 0), startWorking: true);

        var stopped = coordinator.InterruptTurn(threadKey, actor, stopCommandId, nativeTurnId);
        var approved = coordinator.ResolveDecision(threadKey, actor, "approve-stopped-turn",
            $"stopped-{stopCommandId}", approved: true);
        var stored = coordinator.Store.Find(threadKey);
        check(stopped.Projection is { Group: M4ThreadGroup.NeedsAttention, ActiveWorkRunning: false } &&
              approved.Projection is { Group: M4ThreadGroup.Settled, ActiveWorkRunning: false } &&
              stored is { ActiveWorkRunning: false } && stored.Identity.ActiveSegment.NativeTurnId == null &&
              stored.PendingRecoveryDecisionIds.Length == 0,
            "m4-local stopped approval remains settled with no active native turn");
    }

    private static bool IsSocketPermissionError(Exception error)
    {
        if (error is SocketException socket && socket.SocketErrorCode == SocketError.AccessDenied) return true;
        if (error is AggregateException aggregate && aggregate.InnerExceptions.Any(IsSocketPermissionError)) return true;
        return error.InnerException is { } inner && IsSocketPermissionError(inner);
    }

    private static async Task VerifyReadSnapshotDoesNotWriteAndIdleProducerYieldsAsync(Action<bool, string> check)
    {
        using var rootDirectory = new ContractTempDirectory("harness-m4-local-read-");
        var root = rootDirectory.Path;
        try
        {
            using var gateway = new M4LocalGateway(root, new M4StubTurnBackend());
            var created = await gateway.ExecuteAsync(Guid.NewGuid(), new M4LocalRequest("thread.create"), default);
            var key = created.Snapshot!.ThreadKey;
            gateway.Reading.OpenReadingView(key,
                new M4ActorContext(M4LocalGateway.OwnerAccountId, M4LocalGateway.ClientId,
                    M4LocalGateway.FriendlyName));
            _ = await gateway.ExecuteAsync(Guid.NewGuid(), new M4LocalRequest("thread.get", key), default);
            var readingPath = Path.Combine(root, "m4-local", "m4-reading.json");
            var bytesBefore = await File.ReadAllBytesAsync(readingPath);
            var modifiedBefore = File.GetLastWriteTimeUtc(readingPath);
            await Task.Delay(20);
            _ = await gateway.ExecuteAsync(Guid.NewGuid(), new M4LocalRequest("thread.get", key), default);
            var bytesAfter = await File.ReadAllBytesAsync(readingPath);
            check(bytesBefore.AsSpan().SequenceEqual(bytesAfter) && File.GetLastWriteTimeUtc(readingPath) == modifiedBefore,
                "m4-local unchanged thread.get leaves m4-reading.json untouched");

            var orphanKey = new M4ThreadKey(gateway.EnvironmentId, "orphan-active-turn");
            gateway.Threads.CreateOrBindThread(orphanKey, Path.Combine(root, "workspace"), "Orphan active turn",
                new M4ExecutionSegmentBinding("orphan-segment", M4LocalGateway.HarnessInstanceId,
                    M4HarnessKind.LocalStub, M4LocalGateway.OwnerAccountId, M4SessionOwnership.Managed,
                    "orphan-session", "orphan-native-turn", M4LocalGateway.ModelId, 0, 0), startWorking: true);
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(180));
            try { await gateway.RunProducerAsync(cancellation.Token); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            check(gateway.ProducerIdleWaitCount > 0,
                "m4-local producer delays after an orphan active turn makes no progress");
        }
        finally
        {
        }
    }

    private static async Task VerifyNullTextDispatchAsync(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        var journal = new FixtureJournal(directory);
        using var extensions = new ExtensionRuntime(journal, BuiltInProviderFactories.Registry(),
            Path.Combine(directory, "extensions"));
        await extensions.LoadAsync();
        var providers = new ProviderCommands(journal,
            _ => throw new InvalidOperationException("No provider should be used by this test."));
        var malformed = await FixtureServer.DispatchCommandAsync(journal, extensions, providers,
            new Command(Guid.NewGuid(), null!), default);
        var following = await FixtureServer.DispatchCommandAsync(journal, extensions, providers,
            new Command(Guid.NewGuid(), "/status"), default);
        check(malformed.Message.Contains("Text cannot be null", StringComparison.Ordinal) &&
              following.M4 == null && following.Message != null,
            "fixture dispatcher replies to null Command.Text and accepts the next command");
    }

    private static async Task RunInProcessAsync(Action<bool, string> check)
    {
        using var rootDirectory = new ContractTempDirectory("harness-m4-local-direct-");
        var root = rootDirectory.Path;
        var gates = Enumerable.Range(0, 3).Select(_ => new SemaphoreSlim(0, 1)).ToArray();
        var stop = new CancellationTokenSource();
        M4LocalGateway? gateway = null;
        Task? producer = null;
        M4LocalTurnProvider Provider() => new((index, cancellationToken) => gates[index].WaitAsync(cancellationToken));

        void StartGateway(bool startProducer = true)
        {
            gateway = new M4LocalGateway(root, new M4StubTurnBackend(Provider()));
            if (startProducer) producer = gateway.RunProducerAsync(stop.Token);
        }

        async Task StopGatewayAsync()
        {
            if (producer != null)
            {
                await stop.CancelAsync();
                try { await producer; }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
                producer = null;
            }
            gateway?.Dispose();
            gateway = null;
            stop.Dispose();
            stop = new CancellationTokenSource();
        }

        Task<M4LocalReply> ExecuteAsync(Guid id, M4LocalRequest request) =>
            gateway!.ExecuteAsync(id, request, stop.Token);

        async Task<M4LocalThreadSnapshot> WaitSnapshotAsync(M4ThreadKey key, Func<M4LocalThreadSnapshot, bool> predicate)
        {
            var deadline = DateTimeOffset.UtcNow.AddSeconds(12);
            M4LocalThreadSnapshot? latest = null;
            while (DateTimeOffset.UtcNow < deadline)
            {
                latest = (await ExecuteAsync(Guid.NewGuid(), new M4LocalRequest("thread.get", key))).Snapshot;
                if (latest != null && predicate(latest)) return latest;
                await Task.Delay(20);
            }
            throw new TimeoutException($"Timed out waiting for direct gateway state; cursor={latest?.ThroughCursor}.");
        }

        try
        {
            Directory.CreateDirectory(root);
            await VerifyNullTextDispatchAsync(Path.Combine(root, "null-text-dispatch"), check);
            var legacyJson = JsonSerializer.Serialize(new Command(Guid.NewGuid(), "/status"));
            var legacyReplyJson = JsonSerializer.Serialize(new Reply("ready", null));
            check(!legacyJson.Contains("\"M4\"", StringComparison.Ordinal) &&
                !legacyReplyJson.Contains("\"M4\"", StringComparison.Ordinal),
                "m4-local legacy command and reply JSON omit the optional typed field");

            StartGateway();
            var empty = await ExecuteAsync(Guid.NewGuid(), new M4LocalRequest("thread.list"));
            check(empty.Success && empty.Host?.ConnectionStatus == "online" && empty.Sidebar is not null,
                "m4-local direct list reports the synthetic host and sidebar");
            var createId = Guid.NewGuid();
            var created = await ExecuteAsync(createId, new M4LocalRequest("thread.create"));
            var key = created.Snapshot!.ThreadKey;
            var duplicate = await ExecuteAsync(createId, new M4LocalRequest("thread.create"));
            check(duplicate.Snapshot?.ThreadKey == key && duplicate.Snapshot.ThroughCursor == 0,
                "m4-local direct create retry reuses its durable key");

            var sendId = Guid.NewGuid();
            const string prompt = "Persist and resume one local turn.";
            var send = await ExecuteAsync(sendId, new M4LocalRequest("turn.send", key, Prompt: prompt));
            var turnId = send.Submission!.NativeTurnId;
            var replayedSend = await ExecuteAsync(sendId, new M4LocalRequest("turn.send", key, Prompt: prompt));
            var reusedSendId = await ExecuteAsync(sendId,
                new M4LocalRequest("review.settle", key, CompletionId: "not-a-completion"));
            var busySend = await ExecuteAsync(Guid.NewGuid(), new M4LocalRequest("turn.send", key,
                Prompt: "A different active turn must be refused."));
            var submitted = await ExecuteAsync(Guid.NewGuid(), new M4LocalRequest("turn.poll", key, turnId,
                AfterSequence: send.Submission.StartCursor, PageSize: 1));
            var repeat = await ExecuteAsync(Guid.NewGuid(), new M4LocalRequest("turn.poll", key, turnId,
                AfterSequence: send.Submission.StartCursor, PageSize: 1));
            check(send.Success && replayedSend.Submission?.NativeTurnId == turnId && replayedSend.Submission.Receipt.Deduplicated &&
                reusedSendId is { Success: false, Status: "invalid_request", ReasonCode: "command_id_reused" } &&
                gateway!.Reading.Store.FindReceipt(sendId.ToString("D")) == null &&
                busySend.Status == "busy" && submitted.Poll?.Events.Single().EventKind == "turn_submitted" &&
                submitted.Poll.Events.Select(item => item.Sequence).SequenceEqual(repeat.Poll!.Events.Select(item => item.Sequence)),
                "m4-local direct API deduplicates active sends, rejects cross-operation ID reuse and fences distinct busy sends");

            gates[0].Release();
            var partial = await WaitSnapshotAsync(key, snapshot => snapshot.Events.Any(item => item.EventKind == "turn_delta"));
            var exclusive = await ExecuteAsync(Guid.NewGuid(), new M4LocalRequest("turn.poll", key, turnId,
                AfterSequence: partial.ThroughCursor, PageSize: 2));
            check(exclusive.Poll?.Events.All(item => item.Sequence > partial.ThroughCursor) == true &&
                exclusive.Poll.Events.Length == 0,
                "m4-local direct poll excludes the inclusive cursor and never replays its final event");
            await StopGatewayAsync();
            StartGateway();
            var resumed = await WaitSnapshotAsync(key, snapshot => snapshot.ActiveNativeTurnId == turnId &&
                snapshot.Events.Count(item => item.EventKind == "turn_delta") == 1);
            check(partial.ThroughCursor == resumed.ThroughCursor && resumed.Events.Count(item => item.EventKind == "turn_delta") == 1,
                "m4-local in-process restart resumes after the committed first chunk");

            gates[1].Release();
            _ = await WaitSnapshotAsync(key, snapshot => snapshot.Events.Count(item => item.EventKind == "turn_delta") == 2);
            gates[2].Release();
            var completed = await WaitSnapshotAsync(key, snapshot => snapshot.ActiveNativeTurnId == null &&
                snapshot.Events.Any(item => item.EventKind == "root_completed"));
            var chunks = completed.Events.Where(item => item.EventKind == "turn_delta").Select(item => item.Summary).ToArray();
            check(chunks.SequenceEqual(Provider().CreateChunks(prompt)) && completed.LatestCompletion != null,
                "m4-local direct producer persists all literal deltas before root completion");

            var completionId = completed.LatestCompletion!.CompletionId;
            var stale = await ExecuteAsync(Guid.NewGuid(), new M4LocalRequest("review.settle", key,
                CompletionId: "stale-completion"));
            var settleId = Guid.NewGuid();
            var settled = await ExecuteAsync(settleId, new M4LocalRequest("review.settle", key,
                CompletionId: completionId));
            var settlementId = settled.Projection!.ActiveSettlement!.SettlementId;
            var replay = await ExecuteAsync(settleId, new M4LocalRequest("review.settle", key,
                CompletionId: completionId));
            check(stale.Status == "stale_target" && settled.Success && replay.Receipt?.Outcome == M4CommandOutcome.Replayed &&
                replay.Status == "ok",
                "m4-local direct settlement enforces the completion fence and idempotent retry");

            await StopGatewayAsync();
            StartGateway(startProducer: false);
            var reloaded = await ExecuteAsync(Guid.NewGuid(), new M4LocalRequest("thread.get", key));
            var list = await ExecuteAsync(Guid.NewGuid(), new M4LocalRequest("thread.list"));
            var reloadedTranscript = reloaded.Snapshot?.Events
                .Where(item => item.EventKind is "turn_submitted" or "turn_delta" or "root_completed")
                .Select(item => (item.Sequence, item.EventKind, item.Summary));
            var originalTranscript = completed.Events
                .Where(item => item.EventKind is "turn_submitted" or "turn_delta" or "root_completed")
                .Select(item => (item.Sequence, item.EventKind, item.Summary));
            check(reloaded.Snapshot?.Projection.Group == M4ThreadGroup.Settled &&
                reloaded.Snapshot.Projection.ReviewedCompletionId == completionId,
                "m4-local direct disk restart restores the settled projection and reviewed completion");
            check(reloadedTranscript?.SequenceEqual(originalTranscript) == true,
                "m4-local direct disk restart restores the same prompt, deltas and root completion");
            check(list.Sidebar?.Settled.Any(item => item.ThreadKey == key) == true,
                "m4-local direct disk restart returns the settled thread in its sidebar");

            var undo = await ExecuteAsync(Guid.NewGuid(), new M4LocalRequest("review.undo", key,
                SettlementId: settlementId, CompletionId: completionId));
            var undoReplay = await ExecuteAsync(Guid.Parse(undo.Receipt!.CommandId), new M4LocalRequest("review.undo", key,
                SettlementId: settlementId, CompletionId: completionId));
            check(undo.Success && undo.Status == "ok" && undo.Projection?.PendingReview == true &&
                undoReplay.Success && undoReplay.Status == "ok" && undoReplay.Receipt?.Outcome == M4CommandOutcome.Replayed,
                "m4-local direct undo reopens the exact settled completion");
        }
        finally
        {
            if (gateway != null) await StopGatewayAsync();
            foreach (var gate in gates) gate.Dispose();
            stop.Dispose();
        }
    }

    private static async Task RunPipeAsync(Action<bool, string> check)
    {
        using var rootDirectory = new ContractTempDirectory("harness-m4-local-");
        var root = rootDirectory.Path;
        var pipe = "HarnessM4Local." + Guid.NewGuid().ToString("N");
        var stepGates = Enumerable.Range(0, 3).Select(_ => new SemaphoreSlim(0, 1)).ToArray();
        var stop = new CancellationTokenSource();
        Task? server = null;

        M4LocalTurnProvider Provider() => new((index, cancellationToken) =>
            stepGates[index].WaitAsync(cancellationToken));

        async Task StartServerAsync()
        {
            server = FixtureServer.RunAsync(root, pipe, serverToken: stop.Token,
                enableM4LocalGateway: true, localTurnBackend: new M4StubTurnBackend(Provider()));
            await Task.Delay(150);
            if (server.IsFaulted) throw new InvalidOperationException("M4 local coordinator failed during startup.", server.Exception);
        }

        async Task StopServerAsync()
        {
            if (server == null) return;
            await stop.CancelAsync();
            try { await server; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            server = null;
            stop.Dispose();
            stop = new CancellationTokenSource();
        }

        async Task<Reply> SendAsync(Guid id, string text) =>
            await FixtureClient.SendAsync(pipe, new Command(id, text), default);

        async Task<Reply> SendNullTextAsync(Guid id) =>
            await FixtureClient.SendAsync(pipe, new Command(id, null!), default);

        async Task<M4LocalReply> M4Async(Guid id, M4LocalRequest request)
        {
            var reply = await FixtureClient.SendAsync(pipe, new Command(id, "", M4: request), default);
            if (reply.M4 == null) throw new InvalidOperationException($"No typed result for {request.Operation}.");
            return reply.M4;
        }

        async Task<M4LocalThreadSnapshot> WaitForSnapshotAsync(M4ThreadKey key, Func<M4LocalThreadSnapshot, bool> predicate)
        {
            var deadline = DateTimeOffset.UtcNow.AddSeconds(12);
            M4LocalThreadSnapshot? latest = null;
            while (DateTimeOffset.UtcNow < deadline)
            {
                var result = await M4Async(Guid.NewGuid(), new M4LocalRequest("thread.get", ThreadKey: key));
                latest = result.Snapshot;
                if (latest != null && predicate(latest)) return latest;
                await Task.Delay(20);
            }
            throw new TimeoutException($"Timed out waiting for local thread state; cursor={latest?.ThroughCursor}.");
        }

        try
        {
            Directory.CreateDirectory(root);
            await StartServerAsync();

            var nullTextReply = await SendNullTextAsync(Guid.NewGuid());
            var afterNullText = await SendAsync(Guid.NewGuid(), "/status");
            check(nullTextReply.Message.Contains("Text cannot be null", StringComparison.Ordinal) &&
                afterNullText.Message != null,
                "fixture coordinator replies to null Command.Text and continues serving its pipe");

            var legacyStatus = await SendAsync(Guid.NewGuid(), "/status");
            check(legacyStatus.M4 == null, "m4-local legacy /status remains on the existing pipe path");

            var empty = await M4Async(Guid.NewGuid(), new M4LocalRequest("thread.list"));
            check(empty.Success && empty.Host?.ConnectionStatus == "online" &&
                empty.Sidebar is { NeedsAttention.Length: 0, Working.Length: 0, Settled.Length: 0 },
                "m4-local empty list reports the synthetic online host and no threads");

            var createId = Guid.NewGuid();
            var created = await M4Async(createId, new M4LocalRequest("thread.create"));
            var key = created.Snapshot!.ThreadKey;
            var duplicateCreate = await M4Async(createId, new M4LocalRequest("thread.create"));
            check(created.Success && duplicateCreate.Success && created.Snapshot.ThreadKey == duplicateCreate.Snapshot!.ThreadKey &&
                created.Snapshot.ThroughCursor == duplicateCreate.Snapshot.ThroughCursor,
                "m4-local create retry returns the original thread without replacing it");

            var sendId = Guid.NewGuid();
            const string prompt = "Trace the deterministic local review loop.";
            var submitted = await M4Async(sendId, new M4LocalRequest("turn.send", ThreadKey: key, Prompt: prompt));
            var submission = submitted.Submission!;
            var replayedSend = await M4Async(sendId, new M4LocalRequest("turn.send", ThreadKey: key, Prompt: prompt));
            var reusedSendId = await M4Async(sendId,
                new M4LocalRequest("review.settle", ThreadKey: key, CompletionId: "not-a-completion"));
            var busySend = await M4Async(Guid.NewGuid(), new M4LocalRequest("turn.send", ThreadKey: key, Prompt: "A second turn must wait."));
            check(submitted.Success && submission.StartCursor == 0 && replayedSend.Success &&
                replayedSend.Submission?.NativeTurnId == submission.NativeTurnId &&
                replayedSend.Submission.Receipt.Deduplicated &&
                reusedSendId is { Success: false, Status: "invalid_request", ReasonCode: "command_id_reused" } &&
                new M4ReadingStore(Path.Combine(root, "m4-local"), M4LocalGateway.OwnerAccountId)
                    .FindReceipt(sendId.ToString("D")) == null &&
                busySend.Status == "busy",
                "m4-local send deduplicates exact retries, rejects cross-operation ID reuse and fences a distinct busy send");

            var invalidPage = await M4Async(Guid.NewGuid(), new M4LocalRequest("turn.poll", key,
                submission.NativeTurnId, AfterSequence: 0, PageSize: 0));
            var unknownPipeArgument = await SendRawM4Async(pipe, Guid.NewGuid(), new
            {
                Operation = "turn.interrupt",
                ThreadKey = key,
                NativeTurnId = submission.NativeTurnId,
                Unrecognized = "reject me"
            });
            var foreign = await M4Async(Guid.NewGuid(), new M4LocalRequest("thread.get",
                new M4ThreadKey("env-not-local", key.LocalThreadId)));
            check(!invalidPage.Success && invalidPage.ReasonCode == "invalid_arguments" &&
                unknownPipeArgument.M4 is { Status: "invalid_request", ReasonCode: "unexpected_argument" } &&
                foreign.Status == "thread_not_found",
                "m4-local validates bounded cursors and arguments and scopes reads to its synthetic environment");

            var other = await M4Async(Guid.NewGuid(), new M4LocalRequest("thread.create"));
            var wrongTurn = await M4Async(Guid.NewGuid(), new M4LocalRequest("turn.poll", other.Snapshot!.ThreadKey,
                submission.NativeTurnId, AfterSequence: 0, PageSize: 2));
            var untouched = await M4Async(Guid.NewGuid(), new M4LocalRequest("thread.get", ThreadKey: other.Snapshot.ThreadKey));
            check(wrongTurn.Status == "stale_target" && untouched.Snapshot?.ThroughCursor == 0,
                "m4-local stale turn polling cannot advance another thread");

            var repeatedBefore = await M4Async(Guid.NewGuid(), new M4LocalRequest("turn.poll", key,
                submission.NativeTurnId, AfterSequence: 0, PageSize: 2));
            var repeatedBeforeAgain = await M4Async(Guid.NewGuid(), new M4LocalRequest("turn.poll", key,
                submission.NativeTurnId, AfterSequence: 0, PageSize: 2));
            check(repeatedBefore.Poll?.Events.Select(item => item.Sequence).SequenceEqual(
                    repeatedBeforeAgain.Poll?.Events.Select(item => item.Sequence) ?? []) == true &&
                repeatedBefore.Poll.Events.Length == 1 && repeatedBefore.Poll.Events[0].EventKind == "turn_submitted",
                "m4-local replay is exclusive of afterSequence and repeating a cursor is stable");

            var ahead = await M4Async(Guid.NewGuid(), new M4LocalRequest("turn.poll", key,
                submission.NativeTurnId, AfterSequence: 999, PageSize: 2));
            check(ahead.Status == "out_of_range", "m4-local rejects a cursor ahead of the durable host tail");

            stepGates[0].Release();
            var afterFirstDelta = await WaitForSnapshotAsync(key, snapshot =>
                snapshot.Events.Count(item => item.EventKind == "turn_delta") == 1);
            var exclusiveCursor = await M4Async(Guid.NewGuid(), new M4LocalRequest("turn.poll", key,
                submission.NativeTurnId, AfterSequence: afterFirstDelta.ThroughCursor, PageSize: 2));
            check(exclusiveCursor.Poll?.Events.Length == 0 && exclusiveCursor.Poll.NextCursor == afterFirstDelta.ThroughCursor,
                "m4-local pipe replay is exclusive of the supplied high-water cursor");
            var partialPage = await M4Async(Guid.NewGuid(), new M4LocalRequest("turn.poll", key,
                submission.NativeTurnId, AfterSequence: 0, PageSize: 2));
            check(partialPage.Poll?.Events.Length == 2 && partialPage.Poll.Events[0].Sequence < partialPage.Poll.Events[1].Sequence &&
                partialPage.Poll.Events[1].Summary == Provider().CreateChunks(prompt)[0] && afterFirstDelta.ThroughCursor == 2,
                "m4-local streams the first literal delta as a durable monotonic event");

            // Restart while the next provider step is held. The producer must resume at chunk 1.
            await StopServerAsync();
            await StartServerAsync();
            var afterRestart = await WaitForSnapshotAsync(key, snapshot =>
                snapshot.ActiveNativeTurnId == submission.NativeTurnId &&
                snapshot.Events.Count(item => item.EventKind == "turn_delta") == 1);
            check(afterRestart.Events.Count(item => item.EventKind == "turn_delta") == 1 && afterRestart.ThroughCursor == 2,
                "m4-local restart reconstructs the active turn from its submitted event and committed delta");

            stepGates[1].Release();
            _ = await WaitForSnapshotAsync(key, snapshot => snapshot.Events.Count(item => item.EventKind == "turn_delta") == 2);
            stepGates[2].Release();
            var completed = await WaitForSnapshotAsync(key, snapshot => snapshot.ActiveNativeTurnId == null &&
                snapshot.Events.Any(item => item.EventKind == "root_completed"));
            var drained = new List<M4ThreadEvent>();
            long cursor = submission.StartCursor;
            for (var pageNumber = 0; pageNumber < 8; pageNumber++)
            {
                var pageReply = await M4Async(Guid.NewGuid(), new M4LocalRequest("turn.poll", key,
                    submission.NativeTurnId, AfterSequence: cursor, PageSize: 2));
                var page = pageReply.Poll!;
                drained.AddRange(page.Events);
                check(page.NextCursor >= cursor, $"m4-local poll cursor is monotonic (page {pageNumber + 1})");
                cursor = page.NextCursor;
                if (page.Done) break;
            }
            var expectedChunks = Provider().CreateChunks(prompt);
            var actualChunks = drained.Where(item => item.EventKind == "turn_delta").Select(item => item.Summary).ToArray();
            var terminalPage = await M4Async(Guid.NewGuid(), new M4LocalRequest("turn.poll", key,
                submission.NativeTurnId, AfterSequence: cursor, PageSize: 2));
            check(actualChunks.SequenceEqual(expectedChunks) && drained.Count(item => item.EventKind == "turn_submitted") == 1 &&
                drained.Count(item => item.EventKind == "root_completed") == 1 && terminalPage.Poll is { Done: true, Events.Length: 0 },
                "m4-local drains the ordered prompt, three literal chunks and one terminal root completion");

            var staleSettle = await M4Async(Guid.NewGuid(), new M4LocalRequest("review.settle", key,
                CompletionId: "completion-stale"));
            var pendingReview = await M4Async(Guid.NewGuid(), new M4LocalRequest("thread.get", key));
            check(!staleSettle.Success && staleSettle.Status == "stale_target" && pendingReview.Snapshot?.Projection.PendingReview == true,
                "m4-local stale completion fence leaves the current review pending");

            var settleId = Guid.NewGuid();
            var completionId = completed.LatestCompletion!.CompletionId;
            var settled = await M4Async(settleId, new M4LocalRequest("review.settle", key, CompletionId: completionId));
            var settledAgain = await M4Async(settleId, new M4LocalRequest("review.settle", key, CompletionId: completionId));
            check(settled.Success && settled.Receipt?.Outcome == M4CommandOutcome.Applied &&
                settled.Projection?.Group == M4ThreadGroup.Settled && settledAgain.Receipt?.Outcome == M4CommandOutcome.Replayed &&
                settledAgain.Receipt.Deduplicated && !settledAgain.Receipt.EffectApplied &&
                settledAgain.Status == "ok" && settledAgain.Receipt.ReceiptId == settled.Receipt.ReceiptId,
                "m4-local exact settlement applies once and replays its durable receipt");

            var settlement = settled.Projection!.ActiveSettlement!;
            var staleUndoId = Guid.NewGuid();
            var staleUndo = await M4Async(staleUndoId, new M4LocalRequest("review.undo", key,
                SettlementId: "settlement-wrong", CompletionId: completionId));
            var reusedUndo = await M4Async(staleUndoId, new M4LocalRequest("review.undo", key,
                SettlementId: "settlement-wrong", CompletionId: "different-completion"));
            check(staleUndo.Status == "stale_target" && reusedUndo.ReasonCode == "command_id_reused",
                "m4-local undo is fenced to the exact settlement and completion targets");

            await StopServerAsync();
            await StartServerAsync();
            var listAfterRestart = await M4Async(Guid.NewGuid(), new M4LocalRequest("thread.list"));
            var settledRow = listAfterRestart.Sidebar!.Settled.SingleOrDefault(item => item.ThreadKey == key);
            var reopened = await M4Async(Guid.NewGuid(), new M4LocalRequest("thread.get", key));
            var duplicateAfterSettlement = await M4Async(createId, new M4LocalRequest("thread.create"));
            check(settledRow != null && reopened.Snapshot?.Projection.Group == M4ThreadGroup.Settled &&
                reopened.Snapshot.Projection.ReviewedCompletionId == completionId &&
                reopened.Snapshot.LatestCompletion?.CompletionId == completionId &&
                reopened.Snapshot.Events.Where(item => item.EventKind is "turn_submitted" or "turn_delta" or "root_completed")
                    .Select(item => (item.Sequence, item.EventKind, item.Summary))
                    .SequenceEqual(completed.Events.Where(item => item.EventKind is "turn_submitted" or "turn_delta" or "root_completed")
                        .Select(item => (item.Sequence, item.EventKind, item.Summary))) &&
                duplicateAfterSettlement.Snapshot?.ThreadKey == key,
                "m4-local coordinator restart preserves the same settled row, completion, transcript and create identity");

            var oldCursorPage = await M4Async(Guid.NewGuid(), new M4LocalRequest("turn.poll", key,
                submission.NativeTurnId, AfterSequence: submission.StartCursor, PageSize: 100));
            var tailPage = await M4Async(Guid.NewGuid(), new M4LocalRequest("turn.poll", key,
                submission.NativeTurnId, AfterSequence: reopened.Snapshot!.ThroughCursor, PageSize: 100));
            var readingStore = new M4ReadingStore(Path.Combine(root, "m4-local"), M4LocalGateway.OwnerAccountId);
            var durableSettlement = readingStore.FindReceipt(settleId.ToString("D"));
            check(oldCursorPage.Poll?.Events.Any(item => item.EventKind == "turn_delta") == true &&
                oldCursorPage.Poll.Events.Select(item => item.Sequence).SequenceEqual(
                    oldCursorPage.Poll.Events.Select(item => item.Sequence).Order()) &&
                tailPage.Poll is { Done: true, Events.Length: 0 } &&
                durableSettlement?.TargetId == completionId && settlement.SettlementId == reopened.Snapshot.Projection.ActiveSettlement?.SettlementId,
                "m4-local old cursor replays durably ordered events while tail polling stays empty and settled");

            var undoId = Guid.NewGuid();
            var undone = await M4Async(undoId, new M4LocalRequest("review.undo", key,
                SettlementId: settlement.SettlementId, CompletionId: completionId));
            var undoReplay = await M4Async(undoId, new M4LocalRequest("review.undo", key,
                SettlementId: settlement.SettlementId, CompletionId: completionId));
            check(undone.Success && undone.Projection?.PendingReview == true &&
                undoReplay.Receipt?.Outcome == M4CommandOutcome.Replayed && undoReplay.Receipt.Deduplicated &&
                undone.Status == "ok" && undoReplay.Status == "ok" &&
                undone.Receipt?.ReceiptId == undoReplay.Receipt?.ReceiptId,
                "m4-local exact undo reopens the same completion and replays its reading receipt");
        }
        finally
        {
            if (server != null)
            {
                try { await StopServerAsync(); }
                catch { }
            }
            foreach (var gate in stepGates) gate.Dispose();
            stop.Dispose();
        }
    }

    private static async Task<Reply> SendRawM4Async(string pipeName, Guid commandId, object request)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        NamedPipeClientStream pipe;
        while (true)
        {
            pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(500);
                break;
            }
            catch (Exception error) when (error is IOException or TimeoutException)
            {
                await pipe.DisposeAsync();
                if (DateTimeOffset.UtcNow >= deadline) throw;
                await Task.Delay(50);
            }
        }

        await using (pipe)
        {
            using var reader = new StreamReader(pipe, leaveOpen: true);
            await using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
            var command = $"{{\"Id\":\"{commandId:D}\",\"Text\":\"\",\"M4\":{JsonSerializer.Serialize(request)}}}";
            await writer.WriteLineAsync(command);
            var line = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5))
                ?? throw new IOException("Coordinator closed without an interrupt reply.");
            return JsonSerializer.Deserialize<Reply>(line)
                ?? throw new InvalidDataException("The local gateway returned an empty pipe reply.");
        }
    }
}

public sealed class M4LocalGatewayBridgeTests
{
    [Xunit.Fact]
    public async Task PostWritePipeCloseAnswersUncertain()
    {
        var pipeName = $"fh-m4-uncertain-{Guid.NewGuid():N}";
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = Task.Run(async () =>
        {
            await using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            await server.WaitForConnectionAsync(stop.Token);
            using var reader = new StreamReader(server, leaveOpen: true);
            await reader.ReadLineAsync(stop.Token);
        }, stop.Token);

        Exception? postWriteError = null;
        try
        {
            await FixtureClient.SendAsync(pipeName,
                new Command(Guid.NewGuid(), "", M4: new M4LocalRequest("turn.send",
                    new M4ThreadKey("env-local", "thread-1"), Prompt: "uncertain")),
                stop.Token);
        }
        catch (Exception error)
        {
            postWriteError = error;
        }
        await serverTask;
        Xunit.Assert.Equal("FixturePostWriteUncertainException", postWriteError?.GetType().Name);

        var bridgeAssemblyPath = FindOrBuildBridgeAssembly();

        Xunit.Assert.True(bridgeAssemblyPath != null, "M4Bridge.dll must be built to verify M4BridgeCore.");

        var bridgeAssembly = System.Reflection.Assembly.LoadFrom(bridgeAssemblyPath!);
        var bridgeType = bridgeAssembly.GetType("Harness.M4Bridge.M4BridgeCore", throwOnError: true)!;
        var transportInterface = bridgeAssembly.GetType("Harness.M4Bridge.IM4WebViewTransport", throwOnError: true)!;
        var postedTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var bridgePipe = $"fh-m4-bridge-uncertain-{Guid.NewGuid():N}";
        using var bridgeStop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var bridgeServerTask = Task.Run(async () =>
        {
            await using var server = new NamedPipeServerStream(bridgePipe, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            await server.WaitForConnectionAsync(bridgeStop.Token);
            using var reader = new StreamReader(server, leaveOpen: true);
            await reader.ReadLineAsync(bridgeStop.Token);
        }, bridgeStop.Token);

        var proxy = System.Reflection.DispatchProxy.Create(transportInterface, typeof(CapturingWebViewTransportProxy));
        var proxyState = (CapturingWebViewTransportProxy)(object)proxy;
        proxyState.Initialize(postedTcs);
        var bridge = Activator.CreateInstance(bridgeType, bridgePipe, new[] { "http://127.0.0.1" },
            new Action<string>(_ => { }), null)!;
        try
        {
            bridgeType.GetMethod("Attach")!.Invoke(bridge, new[] { proxy });
            var sessionId = (Guid)bridgeType.GetProperty("SessionId")!.GetValue(bridge)!;
            var requestId = Guid.NewGuid();
            var payload = JsonSerializer.Serialize(new
            {
                type = "m4.send",
                requestId,
                operation = "turn.send",
                bridgeSession = sessionId,
                threadKey = new { environmentId = "env-local", localThreadId = "thread-1" },
                prompt = "uncertain bridge turn",
            });
            proxyState.RaiseMessage("http://127.0.0.1", payload);
            var ackJson = await postedTcs.Task.WaitAsync(bridgeStop.Token);
            await bridgeServerTask;

            using var doc = JsonDocument.Parse(ackJson);
            var root = doc.RootElement;
            var ackType = root.TryGetProperty("type", out var t) ? t.GetString() : null;
            JsonElement resultEl = default;
            var hasResult = root.TryGetProperty("result", out resultEl);
            var status = hasResult && resultEl.TryGetProperty("status", out var s) ? s.GetString() : null;
            var reasonCode = hasResult && resultEl.TryGetProperty("reasonCode", out var rc) ? rc.GetString() : null;
            var uncertain = hasResult && resultEl.TryGetProperty("uncertain", out var u) && u.ValueKind == JsonValueKind.True;

            Xunit.Assert.Equal("m4-ack", ackType);
            Xunit.Assert.Equal("uncertain", status);
            Xunit.Assert.Equal("post_write_uncertain", reasonCode);
            Xunit.Assert.True(uncertain);
        }
        finally
        {
            (bridge as IDisposable)?.Dispose();
        }
    }

    private class CapturingWebViewTransportProxy : System.Reflection.DispatchProxy
    {
        private TaskCompletionSource<string>? _postedTcs;
        private Action<string, string>? _messageReceived;
        public void Initialize(TaskCompletionSource<string> postedTcs) => _postedTcs = postedTcs;
        public void RaiseMessage(string origin, string json) => _messageReceived?.Invoke(origin, json);
        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "add_MessageReceived" && args is [Action<string, string> addHandler])
                _messageReceived += addHandler;
            else if (targetMethod?.Name == "remove_MessageReceived" && args is [Action<string, string> removeHandler])
                _messageReceived -= removeHandler;
            else if (targetMethod?.Name == "PostMessageAsJson" && args is [string json])
                _postedTcs?.TrySetResult(json);
            return null;
        }
    }

    private static string FindOrBuildBridgeAssembly()
    {
        var repositoryRoot = ContractTestRepositoryRoot.Find();
        var bridgeSourceDirectory = Path.Combine(repositoryRoot, "src", "M4Bridge");
        var overridePath = Environment.GetEnvironmentVariable("FH_M4BRIDGE_ASSEMBLY");
        const string buildCommand = "dotnet build src/M4Bridge/M4Bridge.csproj";
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            var explicitAssemblyPath = Path.GetFullPath(overridePath);
            if (!File.Exists(explicitAssemblyPath))
            {
                throw new FileNotFoundException(
                    $"FH_M4BRIDGE_ASSEMBLY points to a missing file: '{explicitAssemblyPath}'. " +
                    $"Build M4Bridge with '{buildCommand}' and point FH_M4BRIDGE_ASSEMBLY to the produced DLL.",
                    explicitAssemblyPath);
            }

            EnsureBridgeAssemblyIsFresh(explicitAssemblyPath, bridgeSourceDirectory, buildCommand);
            return explicitAssemblyPath;
        }

        var temporaryBuildRoot = Path.Combine(Path.GetTempPath(), "harness-m4-bridge-" + Guid.NewGuid().ToString("N"));
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = repositoryRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("build");
        start.ArgumentList.Add(Path.Combine(bridgeSourceDirectory, "M4Bridge.csproj"));
        start.ArgumentList.Add("-v");
        start.ArgumentList.Add("q");
        start.ArgumentList.Add("-m:1");
        start.ArgumentList.Add("-p:UseSharedCompilation=false");
        start.ArgumentList.Add($"-p:FH_BUILD_ROOT={temporaryBuildRoot}");

        using var process = Process.Start(start)
            ?? throw new IOException($"Could not start dotnet to build M4Bridge. Run '{buildCommand}'.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            process.WaitForExit();
            throw new TimeoutException($"Building M4Bridge for its bridge contract timed out. Run '{buildCommand}'.");
        }

        var buildOutput = output.GetAwaiter().GetResult();
        var buildError = error.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"M4Bridge build failed ({process.ExitCode}): {buildOutput}{buildError}Build it with '{buildCommand}'.");
        }

        var testOutput = new DirectoryInfo(AppContext.BaseDirectory);
        var configuration = testOutput.Parent?.Name ?? "Debug";
        var bridgeAssemblyPath = Path.Combine(temporaryBuildRoot, "bin", "M4Bridge", configuration,
            "net9.0", "M4Bridge.dll");
        if (!File.Exists(bridgeAssemblyPath))
        {
            throw new FileNotFoundException(
                $"M4Bridge build produced no assembly at '{bridgeAssemblyPath}'. Run '{buildCommand}'.",
                bridgeAssemblyPath);
        }

        EnsureBridgeAssemblyIsFresh(bridgeAssemblyPath, bridgeSourceDirectory, buildCommand);
        return bridgeAssemblyPath;
    }

    private static void EnsureBridgeAssemblyIsFresh(string assemblyPath, string sourceDirectory, string buildCommand)
    {
        var assemblyTimestamp = File.GetLastWriteTimeUtc(assemblyPath);
        var projectPath = Path.Combine(sourceDirectory, "M4Bridge.csproj");
        var sourceFiles = Directory.EnumerateFiles(sourceDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(
                    new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                    StringSplitOptions.RemoveEmptyEntries)
                .Any(part => string.Equals(part, "bin", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(part, "obj", StringComparison.OrdinalIgnoreCase)))
            .Prepend(projectPath);
        var staleSource = sourceFiles.FirstOrDefault(path => File.GetLastWriteTimeUtc(path) > assemblyTimestamp);
        if (staleSource != null)
        {
            throw new InvalidOperationException(
                $"M4Bridge.dll at '{assemblyPath}' is stale; source '{staleSource}' is newer. " +
                $"Build the bridge with '{buildCommand}'.");
        }
    }
}
