using System.ComponentModel;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Harness.Infrastructure;

namespace Harness.Infrastructure.Credentials;

/// <summary>Reads Linux credentials from Secret Service, a private config file, or explicit env opt-in.</summary>
[SupportedOSPlatform("linux")]
public sealed class LinuxSecretServiceCredentialStore : ICredentialStore
{
    private const string SecretTool = "secret-tool";
    private const string ServiceName = "frankenstein-harness";
    private const string AllowEnvironmentCredentials = "FH_ALLOW_ENV_CREDENTIALS";
    private static readonly UnixFileMode UnsafeFilePermissions =
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    private readonly string secretToolExecutable;
    private readonly string? configHomeOverride;
    private readonly Func<string, string?> getEnvironmentVariable;

    public LinuxSecretServiceCredentialStore(string secretToolExecutable = SecretTool,
        string? configHome = null, Func<string, string?>? environmentVariable = null)
    {
        this.secretToolExecutable = secretToolExecutable;
        configHomeOverride = configHome;
        getEnvironmentVariable = environmentVariable ?? Environment.GetEnvironmentVariable;
    }

    public string ReadGenericPassword(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
            throw new ArgumentException("A credential target is required.", nameof(target));

        var secret = ReadSecretService(target);
        if (secret != null) return secret;

        secret = ReadCredentialFile(target);
        if (secret != null) return secret;

        secret = ReadEnvironment(target);
        if (secret != null) return secret;

        throw new IOException("No credential is available for the configured target.");
    }

    private string? ReadSecretService(string target)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            var start = SupervisedProcess.StartInfo(secretToolExecutable, Environment.CurrentDirectory,
                ["lookup", "service", ServiceName, "target", target]);
            var result = SupervisedProcess.RunAsync(start, timeout.Token).GetAwaiter().GetResult();
            if (result.ExitCode != 0) return null;
            var value = result.Output.TrimEnd('\r', '\n');
            return value.Length == 0 ? null : value;
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or
            OperationCanceledException or Win32Exception or UnauthorizedAccessException)
        {
            // secret-tool and D-Bus diagnostics can contain environment details. They are never surfaced.
            return null;
        }
    }

    private string? ReadCredentialFile(string target)
    {
        var configHome = configHomeOverride ?? getEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrWhiteSpace(configHome))
            configHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        if (!Path.IsPathFullyQualified(configHome))
            throw new IOException("XDG_CONFIG_HOME must be an absolute path.");

        var path = Path.Combine(configHome, ServiceName, "credentials.json");
        if (!File.Exists(path)) return null;

        UnixFileMode mode;
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException("Credential file must be a regular private file.");
            mode = File.GetUnixFileMode(path);
        }
        catch (UnauthorizedAccessException)
        {
            throw new UnauthorizedAccessException("Credential file permissions could not be verified.");
        }
        catch (Exception error) when (error is IOException or PlatformNotSupportedException)
        {
            throw new IOException("Credential file permissions could not be verified.");
        }

        if ((mode & UnsafeFilePermissions) != 0 || (mode & UnixFileMode.UserRead) == 0)
            throw new UnauthorizedAccessException("Credential file must be readable by its owner and inaccessible to group and other users.");

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty(target, out var value) ||
                value.ValueKind != JsonValueKind.String)
                return null;
            return value.GetString() is { Length: > 0 } secret ? secret : null;
        }
        catch (JsonException)
        {
            throw new IOException("Credential file is not valid JSON.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new IOException("Credential file could not be read.");
        }
        catch (IOException)
        {
            throw new IOException("Credential file could not be read.");
        }
    }

    private string? ReadEnvironment(string target)
    {
        if (!string.Equals(getEnvironmentVariable(AllowEnvironmentCredentials), "1", StringComparison.Ordinal))
            return null;
        return getEnvironmentVariable(EnvironmentKey(target)) is { Length: > 0 } secret ? secret : null;
    }

    public static string EnvironmentKey(string target)
    {
        var name = new StringBuilder(target.Length);
        foreach (var character in target)
            name.Append(char.IsAsciiLetterOrDigit(character) ? char.ToUpperInvariant(character) : '_');
        return "FH_CRED_" + name;
    }
}
