using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    public ComparisonReport[] Comparisons()
    {
        lock (gate) return (state.Comparisons ?? []).ToArray();
    }

    public void RecordComparison(ComparisonReport report)
    {
        lock (gate)
        {
            var run = state.Run == null
                ? null
                : Append(state.Run, "Model comparison recorded",
                    $"{report.Spec.Name} · {report.Trials.Length} trials · leader {report.Leader}");
            Save(state with { Run = run, Comparisons = [.. state.Comparisons ?? [], report] });
        }
    }

    private Reply CompareCommand(Guid commandId, string text, FixtureRun? run)
    {
        if (text == "/compare")
        {
            var latest = (state.Comparisons ?? []).LastOrDefault();
            return latest == null
                ? new("No model comparison recorded. A live comparison is unavailable.", run)
                : FormatSimulatedComparison(latest, run);
        }

        return new("A live comparison is unavailable. This command does not run fixture simulations.", run);
    }

    private Reply CompareFixtureCommand(Guid commandId, string text, FixtureRun? run)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("HARNESS_FIXTURE_COMPARE"), "1", StringComparison.Ordinal))
            return new("SIMULATED fixture-only comparison is disabled; set HARNESS_FIXTURE_COMPARE=1 to enable this test path.", run);
        throw new InvalidOperationException("/compare-fixture must run through FixtureJournal.ExecuteAsync.");
    }

    private static ComparisonReport MarkComparisonSimulated(ComparisonReport report)
    {
        const string prefix = "SIMULATED fixture-only";
        var name = report.Spec.Name.StartsWith(prefix, StringComparison.Ordinal)
            ? report.Spec.Name
            : $"{prefix} · {report.Spec.Name}";
        return report with { Spec = report.Spec with { Name = name } };
    }

    private static Reply FormatSimulatedComparison(ComparisonReport report, FixtureRun? run)
    {
        var simulated = MarkComparisonSimulated(report);
        return new($"{SimulatedComparisonMarker}{Environment.NewLine}{simulated.FormatText()}", run,
            Comparison: simulated);
    }

}
