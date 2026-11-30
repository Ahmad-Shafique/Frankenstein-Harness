using System.IO.Pipes;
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
        DockerSandboxBackend backend, string identity)
    {
        var probedAt = DateTimeOffset.UtcNow;
        var discovered = await backend.ProbeEngineAsync();
        var row = discovered.Available
            ? new ReadinessProbeResult(target, DockerPrerequisite, DockerProbe, identity, probedAt, true,
                "the Linux engine answered the version and OS query")
            : new ReadinessProbeResult(target, DockerPrerequisite, DockerProbe, identity, probedAt, false,
                "the engine is unavailable: " + string.Join("; ", discovered.MissingPrerequisites),
                "start the Docker engine and rerun /doctor; the probe never installs or changes host state");
        return (discovered, row);
    }

    public static ReadinessProbeResult ProbeLocalPipe(string target, string identity)
    {
        var probedAt = DateTimeOffset.UtcNow;
        var pipeName = "harness-doctor-" + Guid.NewGuid().ToString("N");
        try
        {
            using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            var client = Task.Run(() =>
            {
                using var stream = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                stream.Connect(2_000);
                stream.WriteByte(0x42);
                return stream.ReadByte();
            });
            var connected = server.WaitForConnectionAsync();
            if (!connected.Wait(2_000)) throw new TimeoutException("the disposable pipe server never connected");
            var request = server.ReadByte();
            server.WriteByte(0x43);
            var echoed = client.Wait(2_000) ? client.Result : -1;
            return request == 0x42 && echoed == 0x43
                ? new ReadinessProbeResult(target, PipePrerequisite, PipeProbe, identity, probedAt, true,
                    "one byte completed a loopback round trip under the current user")
                : new ReadinessProbeResult(target, PipePrerequisite, PipeProbe, identity, probedAt, false,
                    "the round trip returned mismatched bytes",
                    "check that no policy blocks current-user named pipes; rerun /doctor");
        }
        catch (Exception error) when (error is IOException or TimeoutException or ObjectDisposedException)
        {
            return new ReadinessProbeResult(target, PipePrerequisite, PipeProbe, identity, probedAt, false,
                "the disposable pipe round trip failed: " + error.Message,
                "check named-pipe permissions for the current user; rerun /doctor");
        }
    }
}
