using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    public void ConfigureBudget(TokenBudget budget)
    {
        if (budget.Limit <= 0 || budget.ReservePerAttempt <= 0 || budget.ReservePerAttempt > budget.Limit)
            throw new ArgumentOutOfRangeException(nameof(budget));
        lock (gate)
        {
            if (state.Run is not { Steps: < 20, Lifecycle: RunLifecycle.Running } ||
                state.TokenBudget != null || (state.Attempts ?? []).Length > 0)
                throw new InvalidOperationException("Set the token budget before the first attempt.");
            Save(state with { TokenBudget = budget });
        }
    }

    private BudgetSummary? SummarizeBudget()
    {
        if (state.TokenBudget is not { } budget) return null;
        long settled = 0;
        long reserved = 0;
        foreach (var attempt in state.Attempts ?? [])
        {
            if (attempt.RunId != state.Run?.Id || attempt.ReservedTokens == 0 || attempt.Outcome == AttemptOutcome.NotSent) continue;
            var used = attempt.Tokens?.ProviderTotal ??
                (attempt.Tokens is { Input: { } input, Output: { } output } ? checked(input + output) : (long?)null);
            if (used == null) reserved = checked(reserved + attempt.ReservedTokens);
            else settled = checked(settled + used.Value);
        }
        return new(budget.Limit, settled, reserved, Math.Max(0, budget.Limit - settled - reserved));
    }

    private long ReserveTokens(long? required = null)
    {
        if (state.TokenBudget is not { } budget) return 0;
        var reserve = required ?? budget.ReservePerAttempt;
        if (reserve <= 0) throw new InvalidOperationException("A bounded request needs a positive reservation.");
        if (SummarizeBudget()!.Remaining < reserve)
            throw new TokenBudgetExceededException();
        return reserve;
    }

    public ModelAttempt BeginBoundAttempt(ModelRoute defaultRoute, string role, string? taskId, long? required = null,
        Func<ModelRoute, long?>? prepare = null, ModelRoute? fallbackRoute = null, string? purpose = null,
        IReadOnlyList<ModelToolDefinition>? tools = null)
    {
        if (tools is { Count: > 0 }) _ = ModelToolProtocol.DefinitionBytes(tools);
        lock (gate)
        {
            var target = taskId == null ? role : $"task:{taskId}";
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if ((state.ProviderHolds ?? []).TryGetValue(target, out var heldConnection))
                throw new InvalidOperationException(
                    $"Provider disconnected for {target}: reconnect with /provider refresh {heldConnection} before another turn.");
            if (IsolationHoldReason(target) is { } hold)
            {
                run = Append(run, "Task held", hold, target);
                Save(state with { Run = run });
                throw new InvalidOperationException("Task held: " + hold + ".");
            }
            var bindings = new Dictionary<string, ModelBinding>(state.Bindings ?? [], StringComparer.Ordinal);
            var binding = bindings.GetValueOrDefault(target) ?? new(null, null, 0);
            if ((state.Attempts ?? []).Any(attempt => attempt.RunId == run.Id && attempt.BindingTarget == target &&
                attempt.Outcome is AttemptOutcome.Pending or AttemptOutcome.Invoked or AttemptOutcome.Unknown))
                throw new InvalidOperationException("The previous model turn is unresolved.");

            if ((state.Actions ?? []).Any(action => action.RunId == run.Id &&
                (action.BindingTarget ?? action.Target) == target && UnresolvedToolAction(action)))
                throw new InvalidOperationException("The previous tool action is unresolved.");

            var requested = binding.Pending ?? binding.Effective ?? defaultRoute;
            var selected = requested;
            var fallbackApplied = false;
            string? fallbackReason = null;
            long reservation;
            try
            {
                reservation = ReserveFor(selected);
            }
            catch (ModelCapabilityException error) when (fallbackRoute is { } configured && configured != requested)
            {
                if (!RunRoutes().Contains(configured))
                    throw new ModelCapabilityException(
                        $"Model {requested.ConnectionId}/{requested.ModelId} cannot perform the requested operation, and its configured fallback " +
                        $"{configured.ConnectionId}/{configured.ModelId} is unavailable. Choose another route with a /model command.",
                        requested, "fallback_unavailable");
                selected = configured;
                try { reservation = ReserveFor(selected); }
                catch (ModelCapabilityException fallbackError)
                {
                    throw new ModelCapabilityException(
                        $"The configured fallback {selected.ConnectionId}/{selected.ModelId} for {requested.ConnectionId}/{requested.ModelId} " +
                        $"cannot perform the requested operation: {fallbackError.Message}", selected, fallbackError.Capability);
                }
                fallbackApplied = true;
                fallbackReason = error.Capability;
            }
            var generation = checked(binding.Generation + 1);
            bindings[target] = new(selected, null, generation);
            var decisions = state.Decisions;
            if (fallbackApplied)
            {
                run = Append(run, "Model fallback applied",
                    $"{requested.ConnectionId}/{requested.ModelId} -> {selected.ConnectionId}/{selected.ModelId} ({fallbackReason})", target);
                var fallbackDecision = NewDecision(state, run.Id, "model-fallback",
                    $"Model fallback for {target}: {requested.ConnectionId}/{requested.ModelId} -> {selected.ConnectionId}/{selected.ModelId}",
                    $"routed {target} to {selected.ConnectionId}/{selected.ModelId} ({fallbackReason})",
                    "configured fallback after capability or availability refusal",
                    target: target,
                    recordedDeadline: run.Staffing?.Deadline,
                    requestedRoute: requested,
                    selectedRoute: selected,
                    fallbackReason: fallbackReason,
                    policyRevision: run.Policy?.Revision,
                    skillName: run.Policy?.Skill?.Name,
                    skillSha256: run.Policy?.Skill?.Sha256);
                decisions = [.. decisions ?? [], fallbackDecision];
            }
            else if (binding.Pending != null)
                run = Append(run, "Model switch applied", $"{selected.ConnectionId}/{selected.ModelId}", target);
            var attempt = new ModelAttempt(Guid.NewGuid(), Guid.NewGuid(), run.Id, role, taskId, selected,
                DateTimeOffset.UtcNow, BindingTarget: target, BindingGeneration: generation, ReservedTokens: reservation,
                RequestedRoute: requested, PriceRevision: CurrentPrice(selected), Purpose: purpose ??
                    (taskId == null ? role : $"{role} task {taskId}"), ProjectRoot: run.Project?.Root,
                ToolDefinitions: tools?.Select(item => item with { Parameters = item.Parameters.Clone() }).ToArray());
            Save(state with { Run = run, Bindings = bindings, Attempts = [.. state.Attempts ?? [], attempt], Decisions = decisions });
            return attempt;

            long ReserveFor(ModelRoute candidate)
            {
                if (!RunRoutes().Contains(candidate))
                    throw new ModelCapabilityException(
                        $"Model {candidate.ConnectionId}/{candidate.ModelId} cannot perform the requested operation: the route is unavailable.",
                        candidate, "route_unavailable");
                return ReserveTokens(prepare == null ? required : prepare(candidate));
            }
        }
    }

    /// <summary>Replaces the run-level permission rules; task rules refine them under this ceiling.</summary>
    internal static bool UnresolvedToolAction(ToolAction action) =>
        action.ToolCallId == null ? action.VerifiedSha256 == null
        : action.Approval == ApprovalDecision.Pending ||
          (action.Approval == ApprovalDecision.Allowed && !ResolvedToolOutcome(action));

    private static bool ResolvedToolOutcome(ToolAction action) => action.ToolResultJson != null || action.ToolError != null;

    public Guid BeginAttempt(Guid operationId, ModelRoute route, string role, string? taskId, string? purpose = null)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No active coding run.");
            var attempt = new ModelAttempt(Guid.NewGuid(), operationId, run.Id, role, taskId, route,
                DateTimeOffset.UtcNow, ReservedTokens: ReserveTokens(), RequestedRoute: route,
                PriceRevision: CurrentPrice(route), Purpose: purpose ??
                    (taskId == null ? role : $"{role} task {taskId}"), ProjectRoot: run.Project?.Root);
            Save(state with { Attempts = [.. state.Attempts ?? [], attempt] });
            return attempt.Id;
        }
    }

    public void MarkNotSent(Guid id) => UpdateAttempt(id, attempt => attempt.Outcome == AttemptOutcome.Pending
        ? attempt with { Outcome = AttemptOutcome.NotSent, FinishedAt = DateTimeOffset.UtcNow }
        : throw new InvalidOperationException("Only a pending request can be marked unsent."));

    public void RecoverInterruptedProviderDispatch()
    {
        lock (gate)
        {
            var providersConfigured = state.Run is { RunProviders: { Length: > 0 } };
            if (state.Run is not { Steps: < 20 } run) return;
            var attempts = (state.Attempts ?? []).ToArray();
            for (var index = 0; index < attempts.Length; index++)
            {
                var attempt = attempts[index];
                if (attempt.RunId != run.Id || attempt.Outcome is not (AttemptOutcome.Invoked or AttemptOutcome.Unknown))
                    continue;
                // Provider runs reconcile every uncertain dispatch; fixture-only coding runs reconcile the
                // judge's read-only review dispatch, whose verdict cannot resume after a crash.
                if (!providersConfigured && attempt.BindingTarget != "judge") continue;
                attempts[index] = attempt with { Outcome = AttemptOutcome.Unknown };
                run = Append(run, "Provider reconciliation required",
                    $"Attempt {attempt.Id:D} has no confirmed result.", attempt.BindingTarget);
            }

            if (run == state.Run) return;
            Save(state with { Run = run with { Steps = 20, Lifecycle = RunLifecycle.Rejected }, Attempts = attempts });
        }
    }

    public void MarkInvoked(Guid id, DateTimeOffset? invokedAt = null) => UpdateAttempt(id, attempt =>
        attempt.Outcome == AttemptOutcome.Pending
            ? attempt with { Outcome = AttemptOutcome.Invoked, InvokedAt = invokedAt ?? DateTimeOffset.UtcNow }
            : attempt);

    public void RecordStreamUsage(Guid id, ModelUsageEvent usageEvent)
    {
        if (string.IsNullOrWhiteSpace(usageEvent.EventId) || usageEvent.EventId.Length > 256 ||
            !IsValidTokenUsage(usageEvent.Usage))
            throw new ArgumentException("Invalid streaming usage event.", nameof(usageEvent));

        UpdateAttempt(id, attempt =>
        {
            var events = attempt.StreamUsageEvents ?? [];
            var existing = events.FirstOrDefault(item => item.EventId == usageEvent.EventId);
            if (existing != null)
            {
                if (existing.Usage != usageEvent.Usage || existing.IsFinal != usageEvent.IsFinal)
                    throw new InvalidDataException("A replayed streaming usage event changed its payload.");
                return attempt;
            }
            if (attempt.Outcome != AttemptOutcome.Invoked)
                throw new InvalidOperationException("Streaming usage can only be added to an invoked attempt.");
            if (events.Length >= 1000)
                throw new InvalidDataException("Streaming usage event limit exceeded.");
            return attempt with { StreamUsageEvents = [.. events, usageEvent], Tokens = usageEvent.Usage };
        });
    }

    public void FinishAttempt(Guid id, AttemptOutcome outcome, ModelTurn? result = null, DateTimeOffset? observedAt = null)
    {
        if (outcome is AttemptOutcome.Pending or AttemptOutcome.Invoked or AttemptOutcome.NotSent ||
            (outcome == AttemptOutcome.Succeeded) != (result != null))
            throw new ArgumentException("Expected a terminal observation.", nameof(outcome));
        if (!IsValidTokenUsage(result?.Usage))
            throw new ArgumentException("Invalid token observation.", nameof(result));
        if (result?.TimeToFirstToken is { Ticks: < 0 })
            throw new ArgumentException("Invalid first-token latency.", nameof(result));
        if (result?.ProviderReportedCost is { } charge &&
            (charge.Amount.Amount < 0 || !ValidCurrency(charge.Amount.Currency) || string.IsNullOrWhiteSpace(charge.Source)))
            throw new ArgumentException("Invalid provider-reported charge.", nameof(result));
        try { ModelToolProtocol.ValidateCalls(result?.ToolCalls); }
        catch (InvalidDataException error) { throw new ArgumentException("Invalid function-call observation.", nameof(result), error); }

        UpdateAttempt(id, attempt =>
        {
            var incomingTokens = result?.Usage ?? attempt.Tokens;
            var finalStreamUsage = attempt.StreamUsageEvents?.LastOrDefault(item => item.IsFinal);
            if (result?.Usage is { } returnedUsage && finalStreamUsage != null && finalStreamUsage.Usage != returnedUsage)
                throw new InvalidDataException("Provider final usage did not match its streamed usage event.");
            var incomingCharge = result?.ProviderReportedCost;
            var previousCharge = attempt.ProviderCharges?.LastOrDefault();
            var sameCharge = incomingCharge == null || previousCharge is { } observed &&
                observed.Amount == incomingCharge.Amount && observed.Source == incomingCharge.Source;
            var incomingToolCalls = result?.ToolCalls ?? attempt.ToolCalls;
            var sameToolCalls = (attempt.ToolCalls ?? []).SequenceEqual(incomingToolCalls ?? []);
            if (attempt.Outcome == outcome && attempt.RequestId == (result?.RequestId ?? attempt.RequestId) && attempt.Tokens == incomingTokens &&
                attempt.ResolvedModel == (result?.ResolvedModel ?? attempt.ResolvedModel) &&
                attempt.TimeToFirstToken == (result?.TimeToFirstToken ?? attempt.TimeToFirstToken) && sameCharge && sameToolCalls)
                return attempt;
            if (attempt.Outcome is not (AttemptOutcome.Invoked or AttemptOutcome.Unknown))
                throw new InvalidOperationException("Cannot replace a finalized or unsent attempt.");
            var charges = incomingCharge == null || sameCharge ? attempt.ProviderCharges ?? [] :
                [.. attempt.ProviderCharges ?? [], incomingCharge];
            return attempt with
            {
                Outcome = outcome, RequestId = result?.RequestId ?? attempt.RequestId, Tokens = incomingTokens,
                ResolvedModel = result?.ResolvedModel ?? attempt.ResolvedModel,
                ToolCalls = incomingToolCalls,
                TimeToFirstToken = result?.TimeToFirstToken ?? attempt.TimeToFirstToken,
                FinishedAt = observedAt ?? DateTimeOffset.UtcNow,
                EstimatedCost = EstimateCost(attempt.PriceRevision, incomingTokens), ProviderCharges = charges
            };
        });
    }

    private static bool IsValidTokenUsage(TokenUsage? usage)
    {
        if (usage == null) return true;
        if (usage.Input is < 0 || usage.Output is < 0 || usage.ProviderTotal is < 0 ||
            usage.CacheHitsIncludedInInput is < 0 || usage.CacheMissesIncludedInInput is < 0 ||
            usage.ReasoningIncludedInOutput is < 0 || string.IsNullOrWhiteSpace(usage.Source))
            return false;
        if (usage.Input is { } input &&
            ((usage.CacheHitsIncludedInInput is { } hits && hits > input) ||
                (usage.CacheMissesIncludedInInput is { } misses && misses > input) ||
                (usage.CacheHitsIncludedInInput ?? 0) + (usage.CacheMissesIncludedInInput ?? 0) > input))
            return false;
        return usage.Output is not { } output || usage.ReasoningIncludedInOutput is not { } reasoning || reasoning <= output;
    }

    private void UpdateAttempt(Guid id, Func<ModelAttempt, ModelAttempt> update)
    {
        lock (gate)
        {
            var attempts = (state.Attempts ?? []).ToArray();
            var index = Array.FindIndex(attempts, attempt => attempt.Id == id);
            if (index < 0) throw new InvalidOperationException("Unknown attempt.");
            var previous = attempts[index];
            if (previous.BindingTarget is { } target &&
                (previous.RunId != state.Run?.Id ||
                    state.Bindings?.GetValueOrDefault(target)?.Generation != previous.BindingGeneration))
                throw new InvalidOperationException("Stale model turn.");
            var next = update(previous);
            if (next == attempts[index]) return;
            attempts[index] = next;
            Save(state with { Attempts = attempts });
        }
    }

}
