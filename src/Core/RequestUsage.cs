namespace Harness.Core;

public sealed record TokenUsage(long? Input, long? Output, string Source, long? ProviderTotal = null,
    long? CacheHitsIncludedInInput = null, long? CacheMissesIncludedInInput = null,
    long? ReasoningIncludedInOutput = null);
public sealed record MoneyAmount(decimal Amount, string Currency);
public sealed record ModelPriceRevision(ModelRoute Route, long Revision, string Currency,
    decimal InputPerMillion, decimal OutputPerMillion, decimal? CachedInputPerMillion,
    DateTimeOffset SavedAt, Guid CommandId);
public sealed record CostEstimate(MoneyAmount Amount, long PriceRevision, DateTimeOffset EstimatedAt);
public sealed record ProviderCharge(MoneyAmount Amount, string Source, DateTimeOffset ReportedAt, Guid? CommandId = null);
public sealed record UsageCurrencyCost(string Currency, decimal ProviderReported, decimal Estimated, decimal Spend);
public sealed record UsageCostSummary(UsageCurrencyCost[] Currencies, int UnknownPriceRequests,
    int UnresolvedCharges, DateTimeOffset? LastProviderReport)
{
    public static UsageCostSummary From(IEnumerable<ModelAttempt> records)
    {
        var attempts = records.ToArray();
        var totals = new Dictionary<string, (decimal Reported, decimal Estimated, decimal Spend)>(StringComparer.Ordinal);
        var unknownPrice = 0;
        var unresolved = 0;
        var reports = new List<ProviderCharge>();
        foreach (var attempt in attempts)
        {
            var latest = attempt.ProviderCharges?.LastOrDefault();
            if (attempt.ProviderCharges is { Length: > 0 } charges) reports.AddRange(charges);
            if (latest != null)
            {
                var amount = latest.Amount;
                var total = totals.GetValueOrDefault(amount.Currency);
                totals[amount.Currency] = (total.Reported + amount.Amount, total.Estimated, total.Spend + amount.Amount);
            }
            else if (attempt.EstimatedCost is { } estimate)
            {
                var amount = estimate.Amount;
                var total = totals.GetValueOrDefault(amount.Currency);
                totals[amount.Currency] = (total.Reported, total.Estimated + amount.Amount, total.Spend + amount.Amount);
            }

            if (latest == null && attempt.PriceRevision == null &&
                attempt.Tokens is { Input: not null, Output: not null })
                unknownPrice++;
            if (latest == null && attempt.Outcome is AttemptOutcome.Invoked or AttemptOutcome.Unknown or AttemptOutcome.Cancelled)
                unresolved++;
        }

        var currencies = totals.OrderBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => new UsageCurrencyCost(item.Key, item.Value.Reported, item.Value.Estimated, item.Value.Spend))
            .ToArray();
        DateTimeOffset? lastReport = reports.Count == 0 ? null : reports.Max(report => report.ReportedAt);
        return new(currencies, unknownPrice, unresolved, lastReport);
    }
}
public enum AttemptOutcome { Pending, Invoked, Succeeded, Cancelled, RateLimited, Unknown, NotSent, Disconnected }

public sealed record ModelAttempt(Guid Id, Guid OperationId, Guid RunId, string Role, string? TaskId,
    ModelRoute Route, DateTimeOffset CreatedAt, AttemptOutcome Outcome = AttemptOutcome.Pending,
    string? RequestId = null, TokenUsage? Tokens = null, DateTimeOffset? FinishedAt = null,
    string? ResolvedModel = null, string? BindingTarget = null, long BindingGeneration = 0, long ReservedTokens = 0,
    ModelRoute? RequestedRoute = null, DateTimeOffset? InvokedAt = null,
    ModelPriceRevision? PriceRevision = null, CostEstimate? EstimatedCost = null, ProviderCharge[]? ProviderCharges = null,
    ModelUsageEvent[]? StreamUsageEvents = null, string? Purpose = null, TimeSpan? TimeToFirstToken = null,
    string? ProjectRoot = null, ModelToolCall[]? ToolCalls = null, ModelToolDefinition[]? ToolDefinitions = null);

public sealed record UsageSummary(int Operations, int Attempts, int Retries, int UnknownUsage,
    int Unresolved, int RateLimited, long? Input, long? Output, string[] Sources, UsageTokenDetails? TokenDetails = null,
    UsageCostSummary? Cost = null)
{
    public long? KnownTotal => Input == null && Output == null ? null : checked((Input ?? 0) + (Output ?? 0));

    public static UsageSummary From(IEnumerable<ModelAttempt> records, IReadOnlySet<Guid>? retryIds = null)
    {
        var attempts = records.Where(record => record.Outcome is not (AttemptOutcome.Pending or AttemptOutcome.NotSent)).ToArray();
        var operations = attempts.Select(record => record.OperationId).Distinct().Count();
        return new(operations, attempts.Length, retryIds == null ? attempts.Length - operations : attempts.Count(attempt => retryIds.Contains(attempt.Id)),
            attempts.Count(record => record.Tokens?.Input == null || record.Tokens?.Output == null),
            attempts.Count(record => record.Outcome is AttemptOutcome.Invoked or AttemptOutcome.Unknown
                or AttemptOutcome.Cancelled or AttemptOutcome.Disconnected),
            attempts.Count(record => record.Outcome == AttemptOutcome.RateLimited),
            Sum(attempts.Select(record => record.Tokens?.Input)),
            Sum(attempts.Select(record => record.Tokens?.Output)),
            attempts.Select(record => record.Tokens?.Source).OfType<string>().Distinct().Order().ToArray(),
            new(
                Sum(attempts.Select(record => record.Tokens?.ProviderTotal)),
                Sum(attempts.Select(record => record.Tokens?.CacheHitsIncludedInInput)),
                Sum(attempts.Select(record => record.Tokens?.CacheMissesIncludedInInput)),
                Sum(attempts.Select(record => record.Tokens?.ReasoningIncludedInOutput))),
            UsageCostSummary.From(attempts));
    }

    private static long? Sum(IEnumerable<long?> values)
    {
        var known = values.OfType<long>().ToArray();
        return known.Length == 0 ? null : known.Sum();
    }
}

public sealed record UsageTokenDetails(long? ProviderTotal, long? CacheHitsIncludedInInput,
    long? CacheMissesIncludedInInput, long? ReasoningIncludedInOutput);

public sealed record UsageGroup(string Key, UsageSummary Usage);
public sealed record UsageAttemptDetail(Guid AttemptId, Guid OperationId, string Role, string? TaskId,
    ModelRoute Route, ModelRoute? RequestedRoute, string? ResolvedModel, AttemptOutcome Outcome, string? RequestId,
    DateTimeOffset CreatedAt, DateTimeOffset? InvokedAt, DateTimeOffset? FinishedAt, TokenUsage? Tokens,
    ModelPriceRevision? PriceRevision, CostEstimate? EstimatedCost, ProviderCharge[]? ProviderCharges,
    ModelUsageEvent[]? StreamUsageEvents = null, string? Purpose = null, TimeSpan? TimeToFirstToken = null,
    Guid RunId = default, string? ProjectRoot = null)
{
    public TimeSpan? Elapsed => InvokedAt is { } invoked && FinishedAt is { } finished && finished >= invoked
        ? finished - invoked : null;

    public static UsageAttemptDetail From(ModelAttempt attempt) => new(attempt.Id, attempt.OperationId,
        attempt.Role, attempt.TaskId, attempt.Route, attempt.RequestedRoute, attempt.ResolvedModel,
        attempt.Outcome, attempt.RequestId, attempt.CreatedAt, attempt.InvokedAt, attempt.FinishedAt, attempt.Tokens,
        attempt.PriceRevision, attempt.EstimatedCost, attempt.ProviderCharges, attempt.StreamUsageEvents, attempt.Purpose,
        attempt.TimeToFirstToken, attempt.RunId, attempt.ProjectRoot);
}

public sealed record UsageBreakdown(string? GroupBy, UsageGroup[] Groups, string? Role, string? Model, string? Task,
    UsageAttemptDetail[]? Attempts = null, string? Purpose = null, Guid? Attempt = null, Guid? Run = null,
    string? Project = null, DateTimeOffset? Since = null, DateTimeOffset? Until = null, string? TimeZone = null,
    bool AllRuns = false);
public sealed record RunReport(Guid RunId, RunLifecycle Lifecycle, string? AcceptedCommit, UsageSummary Usage);

public static class UsageText
{
    public static string Compact(UsageSummary usage) =>
        $"{usage.Attempts} model attempts · known tokens {usage.KnownTotal?.ToString() ?? "unavailable"} · " +
        $"{usage.UnknownUsage} missing · {usage.Unresolved} unresolved";

    public static string Detailed(UsageSummary usage) =>
        $"{Compact(usage)} · {usage.Operations} operations · {usage.Retries} retries · {usage.RateLimited} rate-limited" +
        $" · input {usage.Input?.ToString() ?? "unavailable"}, output {usage.Output?.ToString() ?? "unavailable"}" +
        $" · sources {(usage.Sources.Length == 0 ? "unavailable" : string.Join(", ", usage.Sources))}" +
        $" · reported total {Available(usage.TokenDetails?.ProviderTotal)}" +
        $" · cache hits in input {usage.TokenDetails?.CacheHitsIncludedInInput?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"}" +
        $" · cache misses in input {usage.TokenDetails?.CacheMissesIncludedInInput?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"}" +
        $" · reasoning in output {Available(usage.TokenDetails?.ReasoningIncludedInOutput)}" +
        $" · {Cost(usage.Cost)}";

    public static string Attempt(UsageAttemptDetail attempt)
    {
        var model = $"{attempt.Route.ConnectionId}/{attempt.ResolvedModel ?? attempt.Route.ModelId}";
        var requested = attempt.RequestedRoute is { } route && route != attempt.Route
            ? $" · requested {route.ConnectionId}/{route.ModelId}" : "";
        var task = attempt.TaskId == null ? "" : $" · task {attempt.TaskId}";
        var elapsed = attempt.Elapsed is { } duration
            ? $"{duration.TotalMilliseconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture)} ms"
            : "unavailable";
        var firstToken = attempt.TimeToFirstToken is { } firstTokenDuration
            ? $"{firstTokenDuration.TotalMilliseconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture)} ms"
            : "unavailable";
        var tokens = attempt.Tokens == null ? "unavailable" :
            $"input {Available(attempt.Tokens.Input)}, output {Available(attempt.Tokens.Output)}";
        var reported = attempt.ProviderCharges?.LastOrDefault();
        var cost = reported != null
            ? $"reported {Money(reported.Amount.Amount)} {reported.Amount.Currency}" +
                (attempt.EstimatedCost is { } replaced ? $" (replaces estimate {Money(replaced.Amount.Amount)} {replaced.Amount.Currency} rev {replaced.PriceRevision})" : "")
            : attempt.EstimatedCost is { } estimate
                ? $"estimated {Money(estimate.Amount.Amount)} {estimate.Amount.Currency} rev {estimate.PriceRevision}"
                : "cost unavailable";
        return $"attempt {attempt.AttemptId} · {attempt.Role}{task} · purpose {attempt.Purpose ?? "unavailable"} · " +
            $"{model}{requested} · {attempt.Outcome} · elapsed {elapsed} · first token {firstToken} · " +
            $"request {attempt.RequestId ?? "unavailable"} · tokens {tokens} · stream usage events {attempt.StreamUsageEvents?.Length ?? 0} · {cost}";
    }

    private static string Cost(UsageCostSummary? cost)
    {
        if (cost == null) return "cost unavailable";
        var currencies = cost.Currencies.Length == 0 ? "amount unavailable" :
            string.Join("; ", cost.Currencies.Select(item =>
                $"{item.Currency} reported {Money(item.ProviderReported)}, estimated {Money(item.Estimated)}, spend {Money(item.Spend)}"));
        return $"cost {currencies} · {cost.UnknownPriceRequests} unknown-price requests · {cost.UnresolvedCharges} unresolved charges";
    }

    private static string Money(decimal value) => value.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);

    private static string Available(long? value) => value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unavailable";
}

public sealed record TokenBudget(long Limit, long ReservePerAttempt);
public sealed record BudgetSummary(long Limit, long Settled, long Reserved, long Remaining);
