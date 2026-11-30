using System.ComponentModel;
using System.Diagnostics;
using Harness.Core;

namespace Harness.Infrastructure;

public interface IDockerCommandRunner
{
    Task<GitResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}

/// <summary>Runs a command in a Linux container on the explicitly selected Docker engine.</summary>
public sealed class DockerSandboxBackend : ISandboxExecutionBackend
{
    private const string Id = "docker";
    private readonly IDockerCommandRunner docker;

    public DockerSandboxBackend(IDockerCommandRunner? docker = null) =>
        this.docker = docker ?? new DockerCommandRunner();

    public async Task<SandboxBackend> DiscoverAsync(string image, CancellationToken cancellationToken = default)
    {
        if (!ValidImageReference(image))
            return Unavailable(image, "a valid container image reference is required");

        try
        {
            var version = await RunBoundedAsync(["version", "--format", "{{.Server.Version}}"], cancellationToken);
            if (version.ExitCode != 0 || string.IsNullOrWhiteSpace(version.Output))
                return Unavailable(image, "Docker engine is not reachable" + Detail(version));

            var engine = await RunBoundedAsync(["info", "--format", "{{.OSType}}"], cancellationToken);
            if (engine.ExitCode != 0 || !engine.Output.Trim().Equals("linux", StringComparison.OrdinalIgnoreCase))
                return Unavailable(image, engine.ExitCode == 0
                    ? $"Docker engine uses {engine.Output.Trim()}; the Linux sandbox requires a Linux engine"
                    : "Docker engine is not reachable" + Detail(engine));

            var context = await RunBoundedAsync(["context", "show"], cancellationToken);
            if (context.ExitCode != 0 || string.IsNullOrWhiteSpace(context.Output))
                return Unavailable(image, "Docker context could not be identified" + Detail(context));

            var imageResult = await RunBoundedAsync(["image", "inspect", "--format", "{{.Id}}", image], cancellationToken);
            if (imageResult.ExitCode != 0 || string.IsNullOrWhiteSpace(imageResult.Output))
                return Unavailable(image, $"container image is not present in Docker context {context.Output.Trim()}: {image}");

            return new(Id, true, [], image);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Unavailable(image, "Docker engine probe timed out");
        }
        catch (Exception error) when (error is Win32Exception or IOException)
        {
            return Unavailable(image, "Docker CLI is unavailable: " + error.Message);
        }
    }

    /// <summary>
    /// Harmless doctor probe (S06): asks the engine for its version and OS type only. Unlike
    /// <see cref="DiscoverAsync"/> it never inspects images or contexts, and its failure details are
    /// curated phrases without command output, so doctor receipts stay redacted.
    /// </summary>
    public async Task<SandboxBackend> ProbeEngineAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var version = await RunBoundedAsync(["version", "--format", "{{.Server.Version}}"], cancellationToken);
            if (version.ExitCode != 0 || string.IsNullOrWhiteSpace(version.Output))
                return Unavailable(null!, version.ExitCode == 0
                    ? "the engine returned no version"
                    : $"the engine query failed with exit {version.ExitCode}");
            var engine = await RunBoundedAsync(["info", "--format", "{{.OSType}}"], cancellationToken);
            if (engine.ExitCode != 0)
                return Unavailable(null!, $"the engine query failed with exit {engine.ExitCode}");
            if (!engine.Output.Trim().Equals("linux", StringComparison.OrdinalIgnoreCase))
                return Unavailable(null!, $"the engine uses {engine.Output.Trim()}; the sandbox requires a Linux engine");
            return new(Id, true, [], null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Unavailable(null!, "the engine probe timed out");
        }
        catch (Exception error) when (error is Win32Exception or IOException)
        {
            return Unavailable(null!, "the Docker CLI is not reachable: " + error.Message);
        }
    }

    public async Task<SandboxExecutionResult> ExecuteAsync(SandboxExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateRequest(request);
        var workspace = Path.GetFullPath(request.WorkspacePath);
        var workingDirectory = Path.GetFullPath(request.WorkingDirectory);
        var relativeWorkingDirectory = Path.GetRelativePath(workspace, workingDirectory)
            .Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');
        var containerWorkingDirectory = relativeWorkingDirectory == "."
            ? "/workspace" : "/workspace/" + relativeWorkingDirectory;
        var cidFile = Path.Combine(Path.GetTempPath(), "harness-docker-" + Guid.NewGuid().ToString("N") + ".cid");
        var containerName = "harness-" + Guid.NewGuid().ToString("N");
        var createAttempted = false;

        try
        {
            createAttempted = true;
            var create = await docker.RunAsync(BuildCreateArguments(request with
            {
                WorkspacePath = workspace,
                WorkingDirectory = workingDirectory
            }, cidFile, containerName, containerWorkingDirectory), cancellationToken);
            if (create.ExitCode != 0)
            {
                var backend = await DiscoverAsync(request.Image, cancellationToken);
                if (!backend.Available)
                    throw new SandboxBackendUnavailableException(
                        $"Docker sandbox for {request.Target} became unavailable: {string.Join("; ", backend.MissingPrerequisites)}",
                        backend, request.Target);
                return new(create.ExitCode, create.Output, create.Error);
            }

            var containerId = File.Exists(cidFile) ? (await File.ReadAllTextAsync(cidFile, cancellationToken)).Trim() : "";
            if (containerId.Length == 0)
                throw new IOException("Docker created a sandbox without returning its container ID.");

            var start = await docker.RunAsync(["start", "--attach", containerId], cancellationToken);
            if (start.ExitCode != 0)
            {
                var backend = await DiscoverAsync(request.Image, cancellationToken);
                if (!backend.Available)
                    throw new SandboxBackendUnavailableException(
                        $"Docker sandbox for {request.Target} became unavailable: {string.Join("; ", backend.MissingPrerequisites)}",
                        backend, request.Target);
            }
            return new(start.ExitCode, start.Output, start.Error);
        }
        catch (Win32Exception error)
        {
            var backend = Unavailable(request.Image, "Docker CLI disappeared: " + error.Message);
            throw new SandboxBackendUnavailableException(
                $"Docker sandbox for {request.Target} became unavailable: {string.Join("; ", backend.MissingPrerequisites)}",
                backend, request.Target);
        }
        finally
        {
            if (createAttempted)
            {
                using var cleanupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                try { _ = await docker.RunAsync(["rm", "--force", containerName], cleanupTimeout.Token); }
                catch (Exception error) when (error is IOException or Win32Exception or OperationCanceledException) { }
            }
            try { if (File.Exists(cidFile)) File.Delete(cidFile); }
            catch (IOException) { }
        }
    }

    public static IReadOnlyList<string> BuildCreateArguments(SandboxExecutionRequest request,
        string cidFile, string containerName, string containerWorkingDirectory)
    {
        ValidateRequest(request);
        var workspace = Path.GetFullPath(request.WorkspacePath);
        return [
            "create", "--cidfile", cidFile, "--name", containerName, "--rm", "--init",
            "--network", "none", "--read-only", "--tmpfs", "/tmp:rw,nosuid,size=512m",
            "--cap-drop", "ALL", "--security-opt", "no-new-privileges",
            "--pids-limit", request.ProcessLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--memory", "2g", "--cpus", "2",
            "--env", "HOME=/tmp", "--env", "DOTNET_CLI_HOME=/tmp/dotnet", "--env", "DOTNET_NOLOGO=1",
            "--mount", $"type=bind,source={workspace},target=/workspace",
            "--workdir", containerWorkingDirectory,
            request.Image, request.Executable, .. request.Arguments
        ];
    }

    public static bool ValidImageReference(string? image) => image is { Length: > 0 and <= 255 } &&
        image[0] != '-' && image.All(character => char.IsAsciiLetterOrDigit(character) ||
            character is '.' or '_' or '/' or ':' or '@' or '-');

    private static void ValidateRequest(SandboxExecutionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!ValidImageReference(request.Image)) throw new InvalidDataException("The sandbox image reference is invalid.");
        if (string.IsNullOrWhiteSpace(request.Target) || string.IsNullOrWhiteSpace(request.Executable) ||
            request.Executable.Any(char.IsControl) || request.Arguments == null || request.Arguments.Any(argument =>
                argument == null || argument.Any(char.IsControl)))
            throw new InvalidDataException("The sandbox command is incomplete or contains control characters.");
        if (request.NetworkAccess)
            throw new UnauthorizedAccessException("This Docker sandbox does not grant task network access.");
        if (request.CredentialTargets is { Length: > 0 })
            throw new UnauthorizedAccessException("Task credentials are not available inside this Docker sandbox.");
        if (request.ProcessLimit is < 1 or > 64)
            throw new UnauthorizedAccessException("The sandbox process limit must be between 1 and 64.");
        if (!Directory.Exists(request.WorkspacePath) || !Directory.Exists(request.WorkingDirectory))
            throw new DirectoryNotFoundException("The sandbox workspace and working directory must exist.");

        var workspace = Path.GetFullPath(request.WorkspacePath);
        var workingDirectory = Path.GetFullPath(request.WorkingDirectory);
        var relative = Path.GetRelativePath(workspace, workingDirectory);
        if (Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("The sandbox working directory is outside its task workspace.");
        if (workspace.Contains(',') || workspace.Contains('\n') || workspace.Contains('\r'))
            throw new UnauthorizedAccessException("The task workspace path cannot be represented as a Docker bind mount.");
        EnsureNoReparsePoints(workspace);
    }

    private static void EnsureNoReparsePoints(string workspace)
    {
        string? parent = Path.GetFullPath(workspace);
        while (parent != null)
        {
            if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException("The sandbox workspace path contains a reparse point.");
            parent = Directory.GetParent(parent)?.FullName;
        }
        var pending = new Stack<string>();
        pending.Push(workspace);
        while (pending.TryPop(out var directory))
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new UnauthorizedAccessException("The sandbox workspace contains a reparse point.");
                if ((attributes & FileAttributes.Directory) != 0) pending.Push(entry);
            }
        }
    }

    private async Task<GitResult> RunBoundedAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        return await docker.RunAsync(arguments, timeout.Token);
    }

    private static SandboxBackend Unavailable(string image, string prerequisite) =>
        new(Id, false, [prerequisite], image);

    private static string Detail(GitResult result)
    {
        var message = result.Error.Trim();
        return message.Length == 0 ? $" (exit {result.ExitCode})" : $": {message}";
    }

    private sealed class DockerCommandRunner : IDockerCommandRunner
    {
        public Task<GitResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            var start = SupervisedProcess.StartInfo("docker", Environment.CurrentDirectory, arguments);
            return SupervisedProcess.RunAsync(start, cancellationToken);
        }
    }
}
