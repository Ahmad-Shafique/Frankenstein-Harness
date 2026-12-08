using System.Collections.Concurrent;

internal static class ContractCheckResults
{
    private static readonly ConcurrentQueue<string> failures = new();
    private static int failureCount;

    public static void Record(bool passed, string name)
    {
        if (passed)
        {
            Console.WriteLine($"PASS {name}");
            return;
        }
        Interlocked.Increment(ref failureCount);
        failures.Enqueue(name);
        Console.Error.WriteLine($"FAIL {name}");
    }

    public static void Unexpected(string scenario, Exception error)
    {
        Interlocked.Increment(ref failureCount);
        failures.Enqueue($"{scenario}:{Environment.NewLine}{error}");
        Console.Error.WriteLine($"FAIL {scenario}{Environment.NewLine}{error}");
    }

    public static void ReportFailures()
    {
        if (Volatile.Read(ref failureCount) == 0) return;
        Console.Error.WriteLine($"Collected {failureCount} independent contract failure(s):");
        var index = 0;
        foreach (var failure in failures)
            Console.Error.WriteLine($"[{++index}] {failure}");
        Environment.ExitCode = 1;
    }
}
