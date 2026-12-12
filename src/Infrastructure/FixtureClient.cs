using System.IO.Pipes;
using System.Text.Json;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed class FixturePostWriteUncertainException : IOException
{
    public FixturePostWriteUncertainException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

public static class FixtureClient
{
    public static async Task<Reply> SendAsync(string pipeName, Command command, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await using var pipe = await ConnectAsync(pipeName, timeout.Token);
        await using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, leaveOpen: true);
        var payload = JsonSerializer.Serialize(command);
        try
        {
            await writer.WriteLineAsync(payload.AsMemory(), timeout.Token);
            var line = await reader.ReadLineAsync(timeout.Token)
                ?? throw new FixturePostWriteUncertainException("Coordinator closed without a reply.");
            return JsonSerializer.Deserialize<Reply>(line)
                ?? throw new FixturePostWriteUncertainException("Empty reply.");
        }
        catch (FixturePostWriteUncertainException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or OperationCanceledException
            or JsonException or InvalidDataException)
        {
            throw new FixturePostWriteUncertainException(
                $"Coordinator connection failed after command write: {error.Message}", error);
        }
    }

    private static async Task<NamedPipeClientStream> ConnectAsync(string pipeName, CancellationToken cancellationToken)
    {
        // On Unix a connect to a not-yet-bound socket fails immediately rather than
        // waiting, so a client that races coordinator startup must retry within the
        // overall command deadline instead of surfacing a broken pipe.
        while (true)
        {
            var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await pipe.ConnectAsync(500, cancellationToken);
                return pipe;
            }
            catch (Exception exception) when (
                exception is IOException or TimeoutException && !cancellationToken.IsCancellationRequested)
            {
                await pipe.DisposeAsync();
                await Task.Delay(50, cancellationToken);
            }
        }
    }
}
