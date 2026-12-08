namespace Harness.Coordinator.M4.LocalGateway;

/// <summary>Deterministic local-only response source. It executes no tools and opens no workspace.</summary>
public sealed class M4LocalTurnProvider
{
    private readonly Func<int, CancellationToken, Task> _waitBeforeChunk;

    public M4LocalTurnProvider(Func<int, CancellationToken, Task>? waitBeforeChunk = null)
    {
        _waitBeforeChunk = waitBeforeChunk ?? ((_, token) => Task.Delay(TimeSpan.FromMilliseconds(120), token));
    }

    public string[] CreateChunks(string prompt)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        return
        [
            $"I received your request: {prompt}",
            " I checked it with the local deterministic route.",
            " This response is complete and ready for review."
        ];
    }

    public Task WaitBeforeChunkAsync(int chunkIndex, CancellationToken cancellationToken) =>
        _waitBeforeChunk(chunkIndex, cancellationToken);

    public string CompletionSummary(string prompt) => string.Concat(CreateChunks(prompt));
}
