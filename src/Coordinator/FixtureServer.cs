using System.IO.Pipes;
using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;

internal static class FixtureServer
{
    public static async Task<int> RunAsync(string directory, string pipeName, string? csvRepository = null, string? scratch = null, bool holdAfterDraft = false)
    {
        Directory.CreateDirectory(directory);
        using var singleton = new FileStream(
            Path.Combine(directory, "coordinator.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var journal = new FixtureJournal(directory, csvRepository != null);
        using var stop = new CancellationTokenSource();
        var progress = csvRepository == null
            ? TickAsync(journal, stop.Token)
            : RunCodingAsync(journal, csvRepository, scratch!, holdAfterDraft, stop.Token);
        try
        {
            while (true)
            {
                await using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                using var iteration = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                var connect = pipe.WaitForConnectionAsync(iteration.Token);
                if (await Task.WhenAny(progress, connect) == progress)
                {
                    await iteration.CancelAsync();
                    await progress;
                }
                await connect;
                iteration.CancelAfter(TimeSpan.FromSeconds(5));
                using var reader = new StreamReader(pipe, leaveOpen: true);
                await using var writer = new StreamWriter(pipe, leaveOpen: true);
                try
                {
                    var line = await reader.ReadLineAsync(iteration.Token);
                    if (line != null && JsonSerializer.Deserialize<Command>(line) is { } command)
                        await writer.WriteLineAsync(JsonSerializer.Serialize(journal.Execute(command)).AsMemory(), iteration.Token);
                }
                catch (Exception error) when (error is OperationCanceledException or JsonException or IOException)
                {
                    Console.Error.WriteLine(error.GetType().Name);
                }
            }
        }
        finally
        {
            await stop.CancelAsync();
            try { await progress; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
    }

    private static async Task RunCodingAsync(FixtureJournal journal, string repository, string scratch, bool holdAfterDraft,
        CancellationToken cancellationToken)
    {
        var existing = journal.Snapshot();
        if (existing is null) journal.StartCoding();
        if (existing?.Steps != 20)
        {
            var result = await CsvCodingFixture.RunAsync(repository, scratch, false, journal, cancellationToken,
                resume: existing != null, holdAfterDraft: holdAfterDraft);
            journal.RecordCodingEvent(result == 0 ? "completed" : "rejected", terminal: true);
        }
        await Task.Delay(Timeout.Infinite, cancellationToken);
    }

    private static async Task TickAsync(FixtureJournal journal, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(cancellationToken))
            journal.Advance();
    }
}
