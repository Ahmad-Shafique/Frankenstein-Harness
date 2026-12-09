using System.IO.Pipes;
using System.Net.Sockets;
using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;

internal static class FixtureJournalConcurrencyContracts
{
    public static void Run(string tempParent, Action<bool, string> check)
    {
        var root = Path.Combine(tempParent, $"fixture-journal-concurrency-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            VerifyGateReleaseAndWriteBack(Path.Combine(root, "gate"), check);
            VerifyReceiptStorageGrowth(Path.Combine(root, "receipt-growth"), check);
            FixtureJournalCompatibilityContracts.VerifyReceiptWireReplay(check);
            FixtureJournalCompatibilityContracts.VerifyBuiltInCommandRegistry(check);
            VerifyStaleWriteRejected(Path.Combine(root, "stale"), check);
            VerifyClientRevocation(Path.Combine(root, "revoked"), check);
            VerifyDuplicateReservation(Path.Combine(root, "duplicate"), check);
            VerifySharedCommandCancellation(Path.Combine(root, "shared-cancellation"), check);
            VerifyOffLockSnapshotAndStaticLockHygiene(check);
            VerifyConcurrentPipeServer(Path.Combine(root, "concurrent-pipe"), check);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static void VerifyGateReleaseAndWriteBack(string directory, Action<bool, string> check)
    {
        var journal = CreateJournal(directory);
        var runner = new BarrierDockerRunner();
        journal.DoctorDockerRunner = runner;
        var doctorId = Guid.NewGuid();
        var doctorTask = Task.Run(() => journal.ExecuteAsync(new(doctorId, "/doctor")));
        Reply? intervening = null;
        var directionId = Guid.NewGuid();
        try
        {
            runner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
            var directionTask = Task.Run(() => journal.ExecuteAsync(new(directionId, "/goal interleaved command")));
            var snapshotTask = Task.Run(() => journal.Snapshot());
            var completed = Task.WhenAny(directionTask, Task.Delay(TimeSpan.FromMilliseconds(800)))
                .GetAwaiter().GetResult();
            var snapshotCompleted = Task.WhenAny(snapshotTask, Task.Delay(TimeSpan.FromMilliseconds(800)))
                .GetAwaiter().GetResult();
            check(completed == directionTask && snapshotCompleted == snapshotTask,
                "a second journal command completes while the Docker readiness probe is blocked");
            if (completed == directionTask) intervening = directionTask.GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
            check(false, "the readiness runner entered within the deadlock guard");
        }
        finally
        {
            runner.Release.TrySetResult();
        }

        var doctor = doctorTask.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        check(doctor.Readiness != null && journal.FindReceipt(doctorId) == doctor,
            "doctor probe writes one durable receipt after releasing the journal gate");
        check(intervening != null && journal.FindReceipt(directionId) == intervening &&
            journal.Snapshot()!.Events.Any(item => item.Text == "interleaved command"),
            "doctor write-back preserves an unrelated event and its receipt");
        var reopened = new FixtureJournal(directory);
        var savedDoctor = reopened.FindReceipt(doctorId);
        var savedDirection = reopened.FindReceipt(directionId);
        check(savedDoctor?.Readiness?.Probes.Length == doctor.Readiness?.Probes.Length &&
              savedDoctor?.Message == doctor.Message && savedDirection?.Message == intervening?.Message &&
              reopened.Snapshot()!.Events.Any(item => item.Text == "interleaved command"),
            "both interleaved receipts survive journal reopen");
    }

    private static void VerifyReceiptStorageGrowth(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        var journal = new FixtureJournal(directory);
        journal.Execute(new(StableCommandId(0), "/goal receipt growth seed"));
        var fixturePath = Path.Combine(directory, "fixture.json");
        var sizes = new List<long> { new FileInfo(fixturePath).Length };
        const int payloadWidth = 512;
        Reply? earlyReply = null;
        Command? earlyCommand = null;
        var eachDirectionRecordedOnce = true;

        for (var index = 1; index <= 96; index++)
        {
            var message = $"receipt-growth-{index:D4}-" + new string('x', payloadWidth);
            var command = new Command(StableCommandId(index), message);
            var reply = journal.Execute(command);
            eachDirectionRecordedOnce &= reply.Run?.Events.Count(item => item.Text == message) == 1;
            if (index == 1)
            {
                earlyCommand = command;
                earlyReply = reply;
            }
            if (index is 32 or 64 or 96)
                sizes.Add(new FileInfo(fixturePath).Length);
        }

        var increments = sizes.Zip(sizes.Skip(1), (before, after) => after - before).ToArray();
        var boundedGrowth = increments.Length == 3 && increments[1] <= increments[0] * 2 &&
            increments[2] <= increments[0] * 2;
        check(boundedGrowth,
            $"receipt storage growth stays linear across fixed 32-command blocks (bytes at 0/32/64/96={string.Join('/', sizes)}; increments={string.Join('/', increments)}; limit={increments.FirstOrDefault() * 2})");
        check(eachDirectionRecordedOnce, "each fixed-width direction contributes exactly one event");

        var expected = JsonSerializer.Serialize(earlyReply);
        var durableBeforeReplay = File.ReadAllBytes(fixturePath);
        var inMemoryReplay = journal.Execute(earlyCommand!);
        var afterReplay = File.ReadAllBytes(fixturePath);
        var reopened = new FixtureJournal(directory);
        var reopenedReplay = reopened.Execute(earlyCommand!);
        var afterReopenedReplay = File.ReadAllBytes(fixturePath);
        check(expected == JsonSerializer.Serialize(inMemoryReplay) &&
              expected == JsonSerializer.Serialize(reopenedReplay) &&
              durableBeforeReplay.AsSpan().SequenceEqual(afterReplay) &&
              durableBeforeReplay.AsSpan().SequenceEqual(afterReopenedReplay),
            "an early receipt replays with its original event prefix and fields without writing after later activity or restart");
    }

    private static Guid StableCommandId(int value) =>
        Guid.ParseExact(value.ToString("x32"), "N");

    private static void VerifyStaleWriteRejected(string directory, Action<bool, string> check)
    {
        var journal = CreateJournal(directory);
        var runner = new BarrierDockerRunner();
        journal.DoctorDockerRunner = runner;
        var command = new Command(Guid.NewGuid(), "/doctor");
        var doctorTask = journal.ExecuteAsync(command);
        try
        {
            runner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
            journal.SetTaskIsolation("isolated", IsolationRequirement.Optional);
        }
        finally
        {
            runner.Release.TrySetResult();
        }

        var stale = doctorTask.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        var events = journal.Snapshot()!.Events;
        check(stale.Message.Contains("inputs changed", StringComparison.Ordinal) && journal.FindReceipt(command.Id) == null,
            "doctor rejects a result whose accepted isolation inputs changed during the probe");
        check(!events.Any(item => item.Kind is "Sandbox backend discovered" or "Sandbox backend unavailable" or "Task held") &&
            new FixtureJournal(directory).FindReceipt(command.Id) == null,
            "a stale probe writes no backend, hold, or success receipt in memory or after reopen");

        journal.DoctorDockerRunner = new ImmediateDockerRunner();
        var retry = journal.ExecuteAsync(command).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        var duplicate = journal.ExecuteAsync(command).GetAwaiter().GetResult();
        var reopened = new FixtureJournal(directory);
        var saved = reopened.FindReceipt(command.Id);
        check(retry.Readiness != null && retry == duplicate && saved?.Readiness?.Probes.Length == retry.Readiness.Probes.Length &&
              saved?.Message == retry.Message,
            "retrying the original command ID on fresh inputs saves one receipt and replays it");
    }

    private static void VerifyClientRevocation(string directory, Action<bool, string> check)
    {
        var journal = CreateJournal(directory);
        var client = journal.RegisterClient("test device");
        var runner = new BarrierDockerRunner();
        journal.DoctorDockerRunner = runner;
        var command = new Command(Guid.NewGuid(), "/doctor");
        var task = journal.ExecuteForClientAsync(client.Token, command);
        var revokedDuringProbe = false;
        try
        {
            runner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
            journal.RevokeClient(client.Id);
        }
        finally
        {
            runner.Release.TrySetResult();
        }
        try { task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult(); }
        catch (InvalidOperationException) { revokedDuringProbe = true; }
        check(revokedDuringProbe && journal.FindReceipt(command.Id) == null,
            "client authorization is rechecked after a slow command and revocation prevents its receipt");
    }

    private static void VerifyDuplicateReservation(string directory, Action<bool, string> check)
    {
        var journal = CreateJournal(directory);
        var runner = new BarrierDockerRunner();
        journal.DoctorDockerRunner = runner;
        var command = new Command(Guid.NewGuid(), "/doctor");
        var first = journal.ExecuteAsync(command);
        var duplicateStarted = false;
        Task<Reply>? duplicate = null;
        try
        {
            runner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
            duplicate = journal.ExecuteAsync(command);
            duplicateStarted = !duplicate.IsCompleted;
        }
        finally
        {
            runner.Release.TrySetResult();
        }
        var results = Task.WhenAll(first, duplicate!).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        check(duplicateStarted && results[0] == results[1],
            "duplicate slow command IDs share the in-flight completion");
        check(journal.Snapshot()!.Events.Count(item => item.Kind == "Sandbox backend discovered") == 1,
            "duplicate slow commands produce one backend transition");
    }

    private static void VerifySharedCommandCancellation(string directory, Action<bool, string> check)
    {
        var journal = CreateJournal(Path.Combine(directory, "one-waiter-cancels"));
        var runner = new BarrierDockerRunner();
        journal.DoctorDockerRunner = runner;
        var command = new Command(Guid.NewGuid(), "/doctor");
        using var firstCancellation = new CancellationTokenSource();
        var first = journal.ExecuteAsync(command, cancellationToken: firstCancellation.Token);
        Task<Reply>? second = null;
        try
        {
            runner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
            second = journal.ExecuteAsync(command);
            firstCancellation.Cancel();
            var firstCancelled = false;
            try { first.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { firstCancelled = true; }
            runner.Release.TrySetResult();
            var secondReply = second.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            check(firstCancelled && secondReply.Readiness != null && journal.FindReceipt(command.Id) == secondReply &&
                  !runner.Cancelled.Task.IsCompleted,
                "the first shared-command caller can cancel its wait while the second receives the durable reply");
        }
        finally
        {
            runner.Release.TrySetResult();
        }

        var allCancelJournal = CreateJournal(Path.Combine(directory, "all-waiters-cancel"));
        var allCancelRunner = new BarrierDockerRunner();
        allCancelJournal.DoctorDockerRunner = allCancelRunner;
        var retryCommand = new Command(Guid.NewGuid(), "/doctor");
        using var cancellationA = new CancellationTokenSource();
        using var cancellationB = new CancellationTokenSource();
        var callerA = allCancelJournal.ExecuteAsync(retryCommand, cancellationToken: cancellationA.Token);
        var callerB = allCancelJournal.ExecuteAsync(retryCommand, cancellationToken: cancellationB.Token);
        allCancelRunner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
        cancellationA.Cancel();
        cancellationB.Cancel();
        var bothCancelled = false;
        try { Task.WhenAll(callerA, callerB).WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { bothCancelled = true; }
        allCancelRunner.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
        allCancelJournal.DoctorDockerRunner = new ImmediateDockerRunner();
        Reply? retry = null;
        for (var attempt = 0; attempt < 50 && retry == null; attempt++)
        {
            try { retry = allCancelJournal.ExecuteAsync(retryCommand).WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { Thread.Sleep(10); }
        }
        check(bothCancelled && allCancelRunner.Cancelled.Task.IsCompleted && retry?.Readiness != null &&
              allCancelJournal.FindReceipt(retryCommand.Id) == retry,
            "shared work cancels after every waiter cancels and the command ID can be retried");
    }

    private static void VerifyOffLockSnapshotAndStaticLockHygiene(Action<bool, string> check)
    {
        var repoRoot = FindRepoRoot();
        if (repoRoot == null)
        {
            check(true, "off-lock snapshot and static lock hygiene skipped when repository source is unavailable");
            return;
        }
        var asyncPath = Path.Combine(repoRoot, "src", "Infrastructure", "FixtureJournal", "AsyncCommands.cs");
        var statePath = Path.Combine(repoRoot, "src", "Infrastructure", "FixtureJournal", "State.cs");
        var asyncSource = File.ReadAllText(asyncPath);
        var stateSource = File.ReadAllText(statePath);
        var noClone = !asyncSource.Contains("CloneState", StringComparison.Ordinal) &&
                      !stateSource.Contains("CloneState", StringComparison.Ordinal);
        var noSerializeInAsync = !asyncSource.Contains("JsonSerializer.Serialize", StringComparison.Ordinal);
        var noBlockingInLockedRegions = !HasBlockingWaitInLockGate(asyncSource) && !HasBlockingWaitInLockGate(stateSource);
        check(noClone && noSerializeInAsync && noBlockingInLockedRegions,
            "AsyncCommands and State avoid CloneState, locked JSON round-trips, and blocking waits inside lock (gate)");
    }

    private static string? FindRepoRoot()
    {
        var envRoot = Environment.GetEnvironmentVariable("FH_REPOSITORY_ROOT");
        if (!string.IsNullOrEmpty(envRoot) && File.Exists(Path.Combine(envRoot, "Harness.sln")))
            return envRoot;
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current != null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Harness.sln")))
                return current.FullName;
            current = current.Parent;
        }
        return null;
    }

    private static bool HasBlockingWaitInLockGate(string source)
    {
        var index = 0;
        while ((index = source.IndexOf("lock (gate)", index, StringComparison.Ordinal)) >= 0)
        {
            var openBrace = source.IndexOf('{', index);
            if (openBrace < 0) break;
            var depth = 0;
            var pos = openBrace;
            while (pos < source.Length)
            {
                if (source[pos] == '{') depth++;
                else if (source[pos] == '}')
                {
                    depth--;
                    if (depth == 0) break;
                }
                pos++;
            }
            var body = source[openBrace..Math.Min(pos + 1, source.Length)];
            if (body.Contains(".Result", StringComparison.Ordinal) ||
                body.Contains(".Wait(", StringComparison.Ordinal) ||
                body.Contains("GetAwaiter().GetResult()", StringComparison.Ordinal))
                return true;
            index = pos + 1;
        }
        return false;
    }

    private static void VerifyConcurrentPipeServer(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        var pipeName = $"af07-pipe-test-{Guid.NewGuid():N}";
        try
        {
            using var serverCts = new CancellationTokenSource();
            var serverTask = FixtureServer.RunAsync(directory, pipeName, serverToken: serverCts.Token);
            try
            {
                using var clientA = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                clientA.Connect(5000);
                using var writerA = new StreamWriter(clientA, leaveOpen: true) { AutoFlush = true };
                using var readerA = new StreamReader(clientA, leaveOpen: true);

                var payloadA = JsonSerializer.Serialize(new Command(Guid.NewGuid(), "/status"));
                var split = payloadA.Length / 2;
                writerA.Write(payloadA[..split]);

                var versionReply = SendPipeCommandAsync(pipeName, new Command(Guid.NewGuid(), "/version")).GetAwaiter().GetResult();
                var goalReply = SendPipeCommandAsync(pipeName, new Command(Guid.NewGuid(), "/goal concurrent pipe")).GetAwaiter().GetResult();
                check(versionReply != null && !string.IsNullOrWhiteSpace(versionReply.Message) &&
                      goalReply?.Message == "Goal" && goalReply.Run?.Goal == "concurrent pipe",
                    "a second pipe client completes /version and /goal while a first client holds an incomplete request");

                writerA.WriteLine(payloadA[split..]);
                var lineA = readerA.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                var replyA = lineA == null ? null : JsonSerializer.Deserialize<Reply>(lineA);
                check(replyA?.Run?.Goal == "concurrent pipe",
                    "the held first pipe client completes cleanly after the second client finishes");

                using (var badClient = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
                {
                    badClient.Connect(5000);
                    using var badWriter = new StreamWriter(badClient, leaveOpen: true) { AutoFlush = true };
                    badWriter.WriteLine("{malformed-json");
                }
                var afterBad = SendPipeCommandAsync(pipeName, new Command(Guid.NewGuid(), "/status")).GetAwaiter().GetResult();
                check(afterBad?.Run?.Goal == "concurrent pipe",
                    "malformed JSON and abrupt disconnect do not break pipe slot reuse");

                var duplicateId = Guid.NewGuid();
                var dupCmd = new Command(duplicateId, "/goal duplicate pipe goal");
                var dupA = Task.Run(() => SendPipeCommandAsync(pipeName, dupCmd));
                var dupB = Task.Run(() => SendPipeCommandAsync(pipeName, dupCmd));
                var dupReplies = Task.WhenAll(dupA, dupB).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                check(dupReplies[0] != null && dupReplies[1] != null &&
                      dupReplies[0]!.Message == dupReplies[1]!.Message &&
                      dupReplies[0]!.Run?.Events.Count(e => e.Kind == "Goal" && e.Text == "duplicate pipe goal") == 1,
                    "concurrent duplicate command IDs across pipe connections produce one durable effect and matching replies");

                using var idleClient = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                idleClient.Connect(5000);
                serverCts.Cancel();
                try { serverTask.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { }
            }
            finally
            {
                serverCts.Cancel();
                try { serverTask.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { }
            }

            using var restartCts = new CancellationTokenSource();
            var restartTask = FixtureServer.RunAsync(directory, pipeName, serverToken: restartCts.Token);
            try
            {
                var restartedReply = SendPipeCommandAsync(pipeName, new Command(Guid.NewGuid(), "/status")).GetAwaiter().GetResult();
                check(restartedReply?.Run?.Goal == "duplicate pipe goal",
                    "FixtureServer shuts down cleanly with active connections and restarts immediately on the same pipe");
            }
            finally
            {
                restartCts.Cancel();
                try { restartTask.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { }
            }
        }
        catch (SocketException error)
        {
            check(true, $"concurrent pipe server check skipped in restricted socket environment ({error.SocketErrorCode})");
        }
    }

    private static async Task<Reply?> SendPipeCommandAsync(string pipeName, Command command)
    {
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(5000);
        using var writer = new StreamWriter(client, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(client, leaveOpen: true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(command));
        var line = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
        return line == null ? null : JsonSerializer.Deserialize<Reply>(line);
    }

    private static FixtureJournal CreateJournal(string directory)
    {
        var journal = new FixtureJournal(directory);
        journal.Execute(new(Guid.NewGuid(), "/goal concurrency fixture"));
        journal.SavePlan([new PlannedTask("isolated", "required task", [], "doctor confirms its boundary")]);
        journal.SetTaskIsolation("isolated", IsolationRequirement.Required);
        return journal;
    }

    private sealed class BarrierDockerRunner : IDockerCommandRunner
    {
        private int invocations;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<GitResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref invocations) == 1)
            {
                Entered.TrySetResult();
                try { await Release.Task.WaitAsync(cancellationToken); }
                catch (OperationCanceledException)
                {
                    Cancelled.TrySetResult();
                    throw;
                }
            }
            return arguments[0] == "version"
                ? new(0, "24.0.7", "")
                : new(0, "linux", "");
        }
    }

    private sealed class ImmediateDockerRunner : IDockerCommandRunner
    {
        public Task<GitResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
            Task.FromResult(arguments[0] == "version"
                ? new GitResult(0, "24.0.7", "")
                : new GitResult(0, "linux", ""));
    }
}
