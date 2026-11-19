using System.Diagnostics;
using Harness.Infrastructure;

internal static class CancellationFixture
{
    private static string AssemblyPath => typeof(CancellationFixture).Assembly.Location;

    public static async Task RunAsync(string tree, Action<string> report, CancellationToken cancellationToken)
    {
        var start = SupervisedProcess.StartInfo("dotnet", tree, [AssemblyPath, "fixture-process-parent"]);
        var result = await SupervisedProcess.RunAsync(start, cancellationToken, (parent, line) =>
        {
            if (int.TryParse(line, out var child)) report($"process tree {parent} {child}");
        });
        result.RequireSuccess();
        throw new InvalidOperationException("Fixture process exited before cancellation.");
    }

    public static async Task<int> RunParentAsync()
    {
        var start = SupervisedProcess.StartInfo("dotnet", Environment.CurrentDirectory,
            [AssemblyPath, "fixture-process-leaf"]);
        using var child = Process.Start(start) ?? throw new IOException("Could not start fixture child.");
        Console.WriteLine(child.Id);
        await child.WaitForExitAsync();
        return child.ExitCode;
    }
}
