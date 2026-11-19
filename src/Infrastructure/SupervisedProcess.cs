using System.Diagnostics;
using System.Text;

namespace Harness.Infrastructure;

public static class SupervisedProcess
{
    public static ProcessStartInfo StartInfo(string executable, string directory, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

    public static async Task<GitResult> RunAsync(ProcessStartInfo start, CancellationToken cancellationToken = default,
        Action<int, string>? outputLine = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new IOException("Could not start process.");
        var output = ReadOutputAsync();
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            var exit = process.WaitForExitAsync(cancellationToken);
            if (await Task.WhenAny(exit, output) == output) await output;
            await exit;
            return new(process.ExitCode, await output, await error);
        }
        catch
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (process.HasExited) { }
            await process.WaitForExitAsync();
            try { await Task.WhenAll(output, error); }
            catch when (output.IsFaulted || error.IsFaulted) { }
            throw;
        }

        async Task<string> ReadOutputAsync()
        {
            if (outputLine == null) return await process.StandardOutput.ReadToEndAsync();
            var text = new StringBuilder();
            while (await process.StandardOutput.ReadLineAsync() is { } line)
            {
                text.AppendLine(line);
                outputLine(process.Id, line);
            }
            return text.ToString();
        }
    }
}
