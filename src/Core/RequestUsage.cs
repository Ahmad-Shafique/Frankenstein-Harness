namespace Harness.Core;

public sealed record TokenUsage(long? Input, long? Output, string Source, long? ProviderTotal = null,
    long? CacheHitsIncludedInInput = null, long? CacheMissesIncludedInInput = null,
    long? ReasoningIncludedInOutput = null);
public enum AttemptOutcome { Pending, Invoked, Succeeded, Cancelled, RateLimited, Unknown, NotSent }

public sealed record ModelAttempt(Guid Id, Guid OperationId, Guid RunId, string Role, string? TaskId,
    ModelRoute Route, DateTimeOffset CreatedAt, AttemptOutcome Outcome = AttemptOutcome.Pending,
    string? RequestId = null, TokenUsage? Tokens = null, DateTimeOffset? FinishedAt = null,
    string? ResolvedModel = null, string? BindingTarget = null, long BindingGeneration = 0, long ReservedTokens = 0);

public sealed record UsageSummary(int Operations, int Attempts, int Retries, int UnknownUsage,
    int Unresolved, int RateLimited, long? Input, long? Output, string[] Sources)
{
    public long? KnownTotal => Input == null && Output == null ? null : checked((Input ?? 0) + (Output ?? 0));

    public static UsageSummary From(IEnumerable<ModelAttempt> records, IReadOnlySet<Guid>? retryIds = null)
    {
        var attempts = records.Where(record => record.Outcome is not (AttemptOutcome.Pending or AttemptOutcome.NotSent)).ToArray();
        var operations = attempts.Select(record => record.OperationId).Distinct().Count();
        return new(operations, attempts.Length, retryIds == null ? attempts.Length - operations : attempts.Count(attempt => retryIds.Contains(attempt.Id)),
            attempts.Count(record => record.Tokens?.Input == null || record.Tokens?.Output == null),
            attempts.Count(record => record.Outcome is AttemptOutcome.Invoked or AttemptOutcome.Unknown or AttemptOutcome.Cancelled),
            attempts.Count(record => record.Outcome == AttemptOutcome.RateLimited),
            Sum(attempts.Select(record => record.Tokens?.Input)),
            Sum(attempts.Select(record => record.Tokens?.Output)),
            attempts.Select(record => record.Tokens?.Source).OfType<string>().Distinct().Order().ToArray());
    }

    private static long? Sum(IEnumerable<long?> values)
    {
        var known = values.OfType<long>().ToArray();
        return known.Length == 0 ? null : known.Sum();
    }
}

public sealed record UsageGroup(string Key, UsageSummary Usage);
public sealed record UsageBreakdown(string? GroupBy, UsageGroup[] Groups, string? Role, string? Model, string? Task);
public sealed record RunReport(Guid RunId, RunLifecycle Lifecycle, string? AcceptedCommit, UsageSummary Usage);

public static class UsageText
{
    public static string Compact(UsageSummary usage) =>
        $"{usage.Attempts} model attempts · {usage.KnownTotal?.ToString() ?? "unknown"} known tokens · " +
        $"{usage.UnknownUsage} missing · {usage.Unresolved} unresolved";

    public static string Detailed(UsageSummary usage) =>
        $"{Compact(usage)} · {usage.Operations} operations · {usage.Retries} retries · {usage.RateLimited} rate-limited" +
        $" · input {usage.Input?.ToString() ?? "unavailable"}, output {usage.Output?.ToString() ?? "unavailable"}" +
        $" · sources {(usage.Sources.Length == 0 ? "unavailable" : string.Join(", ", usage.Sources))}";
}

public sealed record TokenBudget(long Limit, long ReservePerAttempt);
public sealed record BudgetSummary(long Limit, long Settled, long Reserved, long Remaining);
