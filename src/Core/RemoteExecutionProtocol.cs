namespace Harness.Core;

/// <summary>
/// Remote execution adapter contract for WSL and SSH qualification (S10 / M3-10).
/// Tracks the owning remote host and credential reference separately from secret material,
/// and supports explicit readiness probing so unavailable hosts park only their own qualification.
/// </summary>
public sealed record RemoteHostTarget(
    string AdapterKind,         // "wsl" | "ssh"
    string HostIdentity,        // e.g. "wsl:Ubuntu-24.04" or "ssh:builder@test-host"
    string CredentialReference, // scoped credential target name (never raw secret)
    string WorkingDirectory,
    int? Port = null,
    string? IdentityFile = null);

public sealed record RemoteHostProbe(
    string AdapterKind,
    string HostIdentity,
    bool Available,
    string Detail,
    string? UnblockStep = null);

public sealed record RemoteBuildReceipt(
    Guid JobId,
    string AdapterKind,
    string HostIdentity,
    string CredentialReference,
    string Command,
    int ExitCode,
    string OutputDigest,
    DateTimeOffset CompletedAt);

public interface IRemoteExecutionAdapter
{
    string AdapterKind { get; }
    RemoteHostProbe Probe(RemoteHostTarget target);
    RemoteBuildReceipt RunPermittedBuild(RemoteHostTarget target, string command);
}
