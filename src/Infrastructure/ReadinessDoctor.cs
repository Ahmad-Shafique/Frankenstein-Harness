using System.IO.Pipes;
using System.Net.Sockets;
using Harness.Core;

namespace Harness.Infrastructure;

/// <summary>
/// Harmless readiness probes (S06). Every probe answers "can this prerequisite work right now"
/// under the coordinator's identity without installing or changing anything: a Docker engine
/// version/OS query, or a disposable current-user named-pipe round trip. Failure details are
/// curated phrases so doctor receipts carry no credential material, raw command output, or host
/// paths; each failure names the retry condition instead.
/// </summary>
public static class ReadinessDoctor
{
    public const string DockerPrerequisite = "docker engine (required isolation)";
    public const string DockerProbe = "docker engine query";
    public const string PipePrerequisite = "local named-pipe transport";
    public const string PipeProbe = "disposable pipe round trip";

    public static string Identity() => $"{Environment.UserName}@{Environment.MachineName}";

    /// <summary>Value comparison for probe results: record equality would compare the
    /// MissingPrerequisites arrays by reference and re-record identical discoveries.</summary>
    public static bool SameBackend(SandboxBackend? existing, SandboxBackend candidate) => existing != null &&
        existing.Available == candidate.Available && existing.Configuration == candidate.Configuration &&
        existing.MissingPrerequisites.SequenceEqual(candidate.MissingPrerequisites);

    public static async Task<(SandboxBackend Backend, ReadinessProbeResult Row)> ProbeDockerAsync(string target,
        DockerSandboxBackend backend, string identity, CancellationToken cancellationToken = default)
    {
        var probedAt = DateTimeOffset.UtcNow;
        var discovered = await backend.ProbeEngineAsync(cancellationToken);
        var row = discovered.Available
            ? new ReadinessProbeResult(target, DockerPrerequisite, DockerProbe, identity, probedAt, true,
                "the Linux engine answered the version and OS query")
            : new ReadinessProbeResult(target, DockerPrerequisite, DockerProbe, identity, probedAt, false,
                "the engine is unavailable: " + string.Join("; ", discovered.MissingPrerequisites),
                "start the Docker engine and rerun /doctor; the probe never installs or changes host state");
        return (discovered, row);
    }

    public static ReadinessProbeResult ProbeLocalPipe(string target, string identity)
        => ProbeLocalPipeAsync(target, identity).GetAwaiter().GetResult();

    public static async Task<ReadinessProbeResult> ProbeLocalPipeAsync(string target, string identity,
        CancellationToken cancellationToken = default)
    {
        var probedAt = DateTimeOffset.UtcNow;
        var pipeName = "harness-doctor-" + Guid.NewGuid().ToString("N");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await Task.WhenAll(server.WaitForConnectionAsync(timeout.Token), client.ConnectAsync(timeout.Token));
            var requestByte = new byte[1];
            await client.WriteAsync(new byte[] { 0x42 }, timeout.Token);
            await client.FlushAsync(timeout.Token);
            var received = await server.ReadAsync(requestByte, timeout.Token);
            await server.WriteAsync(new byte[] { 0x43 }, timeout.Token);
            await server.FlushAsync(timeout.Token);
            var echoedByte = new byte[1];
            var echoedCount = await client.ReadAsync(echoedByte, timeout.Token);
            var request = received == 0 ? -1 : requestByte[0];
            var echoed = echoedCount == 0 ? -1 : echoedByte[0];
            return request == 0x42 && echoed == 0x43
                ? new ReadinessProbeResult(target, PipePrerequisite, PipeProbe, identity, probedAt, true,
                    "one byte completed a loopback round trip under the current user")
                : new ReadinessProbeResult(target, PipePrerequisite, PipeProbe, identity, probedAt, false,
                    "the round trip returned mismatched bytes",
                    "check that no policy blocks current-user named pipes; rerun /doctor");
        }
        catch (Exception error) when (error is IOException or TimeoutException or ObjectDisposedException or
            UnauthorizedAccessException or SocketException)
        {
            return new ReadinessProbeResult(target, PipePrerequisite, PipeProbe, identity, probedAt, false,
                "the disposable pipe round trip failed: " + error.Message,
                "check named-pipe permissions for the current user; rerun /doctor");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ReadinessProbeResult(target, PipePrerequisite, PipeProbe, identity, probedAt, false,
                "the disposable pipe round trip exceeded its two-second deadline",
                "check named-pipe permissions for the current user; rerun /doctor");
        }
    }
}
