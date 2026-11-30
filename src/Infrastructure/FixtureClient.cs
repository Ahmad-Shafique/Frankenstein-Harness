using System.IO.Pipes;
using System.Text.Json;
using Harness.Core;

namespace Harness.Infrastructure;

public static class FixtureClient
{
    public static async Task<Reply> SendAsync(string pipeName, Command command, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(timeout.Token);
        await using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, leaveOpen: true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(command).AsMemory(), timeout.Token);
        var line = await reader.ReadLineAsync(timeout.Token)
            ?? throw new IOException("Coordinator closed without a reply.");
        return JsonSerializer.Deserialize<Reply>(line) ?? throw new InvalidDataException("Empty reply.");
    }
}
