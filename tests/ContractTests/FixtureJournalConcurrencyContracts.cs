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
            VerifyStaleWriteRejected(Path.Combine(root, "stale"), check);
            VerifyClientRevocation(Path.Combine(root, "revoked"), check);
            VerifyDuplicateReservation(Path.Combine(root, "duplicate"), check);
            VerifySharedCommandCancellation(Path.Combine(root, "shared-cancellation"), check);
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
        var doctorTask = journal.ExecuteAsync(new(doctorId, "/doctor"));
        Reply? intervening = null;
        var directionId = Guid.NewGuid();
        try
        {
            runner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
            var directionTask = journal.ExecuteAsync(new(directionId, "/goal interleaved command"));
            var completed = Task.WhenAny(directionTask, Task.Delay(TimeSpan.FromMilliseconds(800)))
                .GetAwaiter().GetResult();
            check(completed == directionTask,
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
