using System;
using System.IO;

/// <summary>
/// A check executable for tests that need an absolute, immediately successful
/// process. Windows fixtures used cmd.exe/PowerShell directly; the same tests
/// must also run on the Linux verification host.
/// </summary>
internal static class TestProcess
{
    private static readonly Lazy<(string Executable, string[] Arguments)> NoOp = new(() =>
    {
        if (OperatingSystem.IsWindows())
            return (Path.Combine(Environment.SystemDirectory, "cmd.exe"), new[] { "/d", "/c", "exit", "0" });

        // The /execute-plan parser accepts only a fully qualified *.exe, so a
        // POSIX no-op is copied to that shape and marked executable.
        var path = Path.Combine(Path.GetTempPath(), $"harness-test-noop-{Environment.ProcessId}-{Guid.NewGuid():N}.exe");
        if (!File.Exists(path))
        {
            File.Copy("/bin/true", path, overwrite: true);
            File.SetUnixFileMode(path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        return (path, Array.Empty<string>());
    });

    public static string NoOpExecutable => NoOp.Value.Executable;

    public static string[] NoOpArguments => NoOp.Value.Arguments;

    private static readonly Lazy<(string Executable, string[] Arguments)> Fail = new(() =>
    {
        if (OperatingSystem.IsWindows())
            return (Path.Combine(Environment.SystemDirectory, "cmd.exe"), new[] { "/d", "/c", "exit", "1" });
        var path = Path.Combine(Path.GetTempPath(), $"harness-test-fail-{Environment.ProcessId}-{Guid.NewGuid():N}.exe");
        if (!File.Exists(path))
        {
            File.Copy("/bin/false", path, overwrite: true);
            File.SetUnixFileMode(path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        return (path, Array.Empty<string>());
    });

    public static (string Executable, string[] Arguments) FailCheck => Fail.Value;

    public static void CleanupOwnedFiles()
    {
        if (OperatingSystem.IsWindows()) return;
        foreach (var executable in new[] { NoOp, Fail }.Where(item => item.IsValueCreated).Select(item => item.Value.Executable))
        {
            try { File.Delete(executable); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Single-quoted command string for the /execute-plan parser.</summary>
    public static string NoOpCommand => NoOpArguments.Length == 0
        ? $"\"{NoOpExecutable}\""
        : $"\"{NoOpExecutable}\" {string.Join(' ', NoOpArguments)}";
}
