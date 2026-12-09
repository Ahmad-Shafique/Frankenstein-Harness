using System.Diagnostics;
using System.Reflection;

internal static class ContractDiagnosticContracts
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(Environment.ProcessPath
                ?? throw new InvalidOperationException("The current .NET host path is unavailable."))
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            }
        };
        var host = Environment.ProcessPath
            ?? throw new InvalidOperationException("The current .NET host path is unavailable.");
        if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            process.StartInfo.ArgumentList.Add(typeof(ContractDiagnosticContracts).Assembly.Location);
        process.StartInfo.ArgumentList.Add("--contract-diagnostic-fixture");
        if (!process.Start()) throw new IOException("Could not start the contract diagnostic fixture.");

        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            await Task.WhenAll(standardOutput, standardError);
            var output = standardOutput.Result + standardError.Result;
            check(process.ExitCode != 0 &&
                  output.Contains("FAIL ", StringComparison.Ordinal) &&
                  output.Contains("diagnostic primary assertion", StringComparison.Ordinal) &&
                  output.Contains("full diagnostic detail line", StringComparison.Ordinal) &&
                  output.Contains("independent assertion ran after the failure", StringComparison.Ordinal) &&
                  output.Contains("Collected 1 independent contract failure", StringComparison.Ordinal),
                "the CLI prints multiline failures, continues independent checks, and exits nonzero");
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            await process.WaitForExitAsync();
            check(false, "the CLI diagnostic subprocess exits within its deadlock guard");
        }
        catch (Exception error)
        {
            check(false, $"the CLI diagnostic subprocess completed: {error}");
        }
    }
}
