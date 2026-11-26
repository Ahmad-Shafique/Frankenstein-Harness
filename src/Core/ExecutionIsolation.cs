namespace Harness.Core;

/// <summary>The complete authority granted to one command in a sandbox.</summary>
public sealed record SandboxExecutionRequest(
    string Target,
    string WorkspacePath,
    string WorkingDirectory,
    string Image,
    string Executable,
    string[] Arguments,
    bool NetworkAccess = false,
    string[]? CredentialTargets = null,
    int ProcessLimit = 64);

public sealed record SandboxExecutionResult(int ExitCode, string Output, string Error);

/// <summary>External sandbox operations stay behind an Infrastructure implementation.</summary>
public interface ISandboxExecutionBackend
{
    Task<SandboxBackend> DiscoverAsync(string image, CancellationToken cancellationToken = default);
    Task<SandboxExecutionResult> ExecuteAsync(SandboxExecutionRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class SandboxBackendUnavailableException(string message, SandboxBackend backend, string? target = null)
    : IOException(message)
{
    public SandboxBackend Backend { get; } = backend;
    public string? Target { get; } = target;
}
