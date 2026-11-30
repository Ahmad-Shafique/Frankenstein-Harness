namespace Harness.Core;

/// <summary>
/// Controlled model comparison specification and reporting policy (S07 / M3-07).
/// Holds the baseline commit, fixture, and acceptance check fixed while varying one
/// selectable route across isolated worktrees within a shared spend/token cap.
/// </summary>
public sealed record ComparisonSpec(
    string Name,
    string VariableUnderTest,
    string BaselineCommit,
    string FixturePath,
    string AcceptanceCheck,
    ModelRoute[] CandidateRoutes,
    int TrialsPerRoute,
    long TotalTokenBudgetCap,
    decimal? TotalSpendCap = null,
    string? Currency = null);

public sealed record ComparisonTrialRecord(
    Guid TrialId,
    ModelRoute Route,
    int TrialIndex,
    string WorktreePath,
    string BaselineCommit,
    bool Accepted,
    long ElapsedMs,
    int Retries,
    int HumanInterventions,
    long TokensUsed,
    decimal? Cost,
    string? Currency,
    string PricingProvenance,
    string? FailureReason = null);

public sealed record ComparisonRouteSummary(
    ModelRoute Route,
    int SampleSize,
    int AcceptedCount,
    int FailedCount,
    double AcceptanceRate,
    double MeanElapsedMs,
    int TotalRetries,
    int TotalHumanInterventions,
    long TotalTokens,
    decimal? TotalCost,
    bool HasUnknownPrices,
    string CostPerAcceptedDisplay);

public sealed record ComparisonReport(
    Guid Id,
    ComparisonSpec Spec,
    ComparisonTrialRecord[] Trials,
    ComparisonRouteSummary[] Summaries,
    long TotalTokensSpent,
    decimal? TotalCostSpent,
    bool BudgetCapRespected,
    bool StoppedByBudgetCap,
    string Leader,
    DateTimeOffset RecordedAt)
{
    public string FormatText()
    {
        var lines = new List<string>
        {
            $"Comparison '{Spec.Name}' ({Spec.VariableUnderTest}) · base {Spec.BaselineCommit[..Math.Min(12, Spec.BaselineCommit.Length)]} · " +
            $"budget {TotalTokensSpent}/{Spec.TotalTokenBudgetCap} tokens · leader: {Leader}" +
            (StoppedByBudgetCap ? " · stopped at budget cap" : "")
        };
        foreach (var row in Summaries)
        {
            lines.Add(
                $"  {row.Route.ConnectionId}/{row.Route.ModelId}: " +
                $"n={row.SampleSize} (accepted {row.AcceptedCount}, failed {row.FailedCount}, rate {row.AcceptanceRate:P0}) · " +
                $"avg {row.MeanElapsedMs:F0} ms · retries {row.TotalRetries} · interventions {row.TotalHumanInterventions} · " +
                $"cost/accepted {row.CostPerAcceptedDisplay}");
        }
        return string.Join(Environment.NewLine, lines);
    }
}

public static class ModelComparisonPolicy
{
    public static ComparisonReport Summarize(
        ComparisonSpec spec,
        ComparisonTrialRecord[] trials,
        bool stoppedByBudgetCap)
    {
        var summaries = new List<ComparisonRouteSummary>();
        foreach (var route in spec.CandidateRoutes)
        {
            var group = trials.Where(item => item.Route == route).ToArray();
            var sampleSize = group.Length;
            var accepted = group.Count(item => item.Accepted);
            var failed = sampleSize - accepted;
            var denominator = Math.Max(1, sampleSize);
            var rate = sampleSize == 0 ? 0.0 : (double)accepted / denominator;
            var meanMs = sampleSize == 0 ? 0.0 : group.Average(item => (double)item.ElapsedMs);
            var retries = group.Sum(item => item.Retries);
            var interventions = group.Sum(item => item.HumanInterventions);
            var tokens = group.Sum(item => item.TokensUsed);
            var unknownPrice = group.Any(item => item.Cost == null || item.PricingProvenance == "unknown");
            decimal? totalCost = unknownPrice || sampleSize == 0 ? null : group.Sum(item => item.Cost!.Value);
            var currency = group.Select(item => item.Currency).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c)) ?? spec.Currency ?? "USD";

            string costPerAccepted;
            if (accepted == 0)
                costPerAccepted = "N/A (0 accepted)";
            else if (unknownPrice || totalCost == null)
                costPerAccepted = "unknown (unpriced trials)";
            else
                costPerAccepted = $"{(totalCost.Value / accepted):F4} {currency}";

            summaries.Add(new ComparisonRouteSummary(
                route, sampleSize, accepted, failed, rate, meanMs, retries, interventions,
                tokens, totalCost, unknownPrice, costPerAccepted));
        }

        var totalTokens = trials.Sum(item => item.TokensUsed);
        var anyUnknown = trials.Any(item => item.Cost == null || item.PricingProvenance == "unknown");
        decimal? grandCost = anyUnknown || trials.Length == 0 ? null : trials.Sum(item => item.Cost!.Value);
        var capRespected = totalTokens <= spec.TotalTokenBudgetCap &&
            (spec.TotalSpendCap == null || grandCost == null || grandCost.Value <= spec.TotalSpendCap.Value);

        var eligible = summaries
            .Where(item => item.AcceptedCount > 0)
            .OrderByDescending(item => item.AcceptanceRate)
            .ThenBy(item => item.TotalCost ?? decimal.MaxValue)
            .ThenBy(item => item.MeanElapsedMs)
            .FirstOrDefault();

        var leader = eligible == null
            ? "none (zero accepted trials)"
            : $"{eligible.Route.ConnectionId}/{eligible.Route.ModelId}";

        return new ComparisonReport(
            Guid.NewGuid(),
            spec,
            trials,
            summaries.ToArray(),
            totalTokens,
            grandCost,
            capRespected,
            stoppedByBudgetCap,
            leader,
            DateTimeOffset.UtcNow);
    }
}
