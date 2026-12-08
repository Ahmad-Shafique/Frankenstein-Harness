using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    public ProviderConnection? Provider(string id)
    {
        lock (gate) return (state.Providers ?? []).FirstOrDefault(provider => provider.Id == id);
    }

    public ProviderConnection[] DiscoveryConnections()
    {
        lock (gate) return (state.Providers ?? []).Where(provider => provider.ManualModelIds == null).ToArray();
    }

    public Reply SaveProvider(Guid commandId, ProviderConnection connection)
    {
        lock (gate)
        {
            if (state.Receipts.TryGetValue(commandId, out var saved)) return saved;
            var run = state.Run;
            if (fixtureRoutes.Any(route => route.ConnectionId == connection.Id))
                return new("Choose a connection ID distinct from fixture connections.", run);
            var previous = (state.Providers ?? []).FirstOrDefault(provider => provider.Id == connection.Id);
            var catalog = state.ProviderCatalogs ?? [];
            if (previous != null && (previous.CredentialTarget != connection.CredentialTarget || previous.Kind != connection.Kind || previous.Factory != connection.Factory ||
                (previous.ManualModelIds == null) != (connection.ManualModelIds == null)))
                catalog = catalog.Where(item => item.Id != connection.Id).ToArray();
            if (previous != null && connection.MaxConcurrentTurns == null)
                connection = connection with { MaxConcurrentTurns = previous.MaxConcurrentTurns };
            if (previous?.Kind == connection.Kind && previous.ManualModelIds != null && connection.ManualModelIds != null)
                connection = connection with { ManualModelIds = previous.ManualModelIds };
            var nextCommand = connection.ManualModelIds == null ? "refresh" : "set-models";
            var reply = new Reply($"Provider connection saved. Use /provider {nextCommand} {connection.Id}.", run);
            Save(state with
            {
                Providers = [.. (state.Providers ?? []).Where(provider => provider.Id != connection.Id), connection],
                ProviderCatalogs = catalog,
                Receipts = new(state.Receipts) { [commandId] = reply }
            });
            return reply;
        }
    }

    public Reply SaveManualModels(Guid commandId, string id, string[] models)
    {
        lock (gate)
        {
            if (state.Receipts.TryGetValue(commandId, out var saved)) return saved;
            var providers = state.Providers ?? [];
            if (providers.FirstOrDefault(provider => provider.Id == id)?.ManualModelIds == null)
                return new("Configure a manual provider connection first.", state.Run);
            var reply = new Reply($"Saved {models.Length} manual models for {id}.", state.Run);
            Save(state with
            {
                Providers = providers.Select(provider => provider.Id == id ? provider with { ManualModelIds = models } : provider).ToArray(),
                Receipts = new(state.Receipts) { [commandId] = reply }
            });
            return reply;
        }
    }

    public Reply SaveProviderCapacity(Guid commandId, string id, int? maximumConcurrentTurns)
    {
        lock (gate)
        {
            if (state.Receipts.TryGetValue(commandId, out var saved)) return saved;
            if (maximumConcurrentTurns is < 1 or > 20)
                return new("Provider concurrency must be an integer from 1 through 20, or none.", state.Run);
            var providers = state.Providers ?? [];
            var existing = providers.FirstOrDefault(provider => provider.Id == id);
            if (existing == null) return new("Provider connection not configured.", state.Run);
            var updated = existing with { MaxConcurrentTurns = maximumConcurrentTurns };
            var reply = new Reply(maximumConcurrentTurns is { } limit
                ? $"Provider {id} capacity saved at {limit} concurrent turn{(limit == 1 ? "" : "s")}. New runs will use this capacity."
                : $"Provider {id} capacity cleared. New runs will treat its capacity as unspecified.", state.Run);
            Save(state with
            {
                Providers = providers.Select(provider => provider.Id == id ? updated : provider).ToArray(),
                Receipts = new(state.Receipts) { [commandId] = reply }
            });
            return reply;
        }
    }

    public Reply SaveProviderRefresh(Guid? commandId, ProviderConnection connection, CatalogSnapshot? snapshot, string? failure)
    {
        lock (gate)
        {
            if (commandId is { } id && state.Receipts.TryGetValue(id, out var saved)) return saved;
            if (!(state.Providers ?? []).Contains(connection)) return new("Provider configuration changed during refresh.", state.Run);
            var catalogs = state.ProviderCatalogs ?? [];
            var previous = catalogs.FirstOrDefault(item => item.Id == connection.Id);
            var status = new ProviderCatalogStatus(connection.Id, snapshot ?? previous?.Snapshot, failure);
            var reply = new Reply(failure == null ? $"Discovered {snapshot!.Models.Count} models for {connection.Id}." :
                $"Refresh failed for {connection.Id} ({failure}). Cached catalog retained if available.", state.Run);
            Save(state with
            {
                ProviderCatalogs = [.. catalogs.Where(item => item.Id != connection.Id), status],
                Receipts = commandId is { } receiptId ? new(state.Receipts) { [receiptId] = reply } : state.Receipts
            });
            return reply;
        }
    }

    public void SetRunProviderRoutes(IEnumerable<ModelRoute> routes)
    {
        lock (gate) runProviderRoutes = routes.Distinct().ToArray();
    }

    private ModelRoute[] RunRoutes() => state.Run?.RunProviders == null ? fixtureRoutes :
        runProviderRoutes.Length == 0 ? Routes() : runProviderRoutes;

    public void SetCatalog(IEnumerable<ModelRoute> entries)
    {
        lock (gate) fixtureRoutes = entries.Distinct().ToArray();
    }

    public async Task WaitForModelBindingChangeAsync(string target, ModelRoute rejectedRoute, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task wait;
            lock (gate)
            {
                if (state.Bindings?.GetValueOrDefault(target)?.Pending is { } pending && pending != rejectedRoute)
                    return;
                wait = bindingChanged.Task;
            }
            await wait.WaitAsync(cancellationToken);
        }
    }

    internal bool IsBindingTarget(string target) => target is "planner" or "reviewer" or "task:format" or "task:export" or "task:import" ||
        target.StartsWith("task:", StringComparison.Ordinal) &&
        ((state.Plan ?? []).Any(task => task.Id == target[5..]) ||
            target == "task:edit" && state.Run?.TextEdit != null);

    private Reply SwitchModel(Guid id, string text, FixtureRun? run)
    {
        if (run is null || (!coding && !run.ProjectCsv && !run.ProjectPlanning) || run.Steps == 20) return new("No active coding run.", run);
        var parts = text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !IsBindingTarget(parts[1]))
            return new("Use /model planner|reviewer|task:<id> <connection>/<model>.", run);
        var route = Routes().FirstOrDefault(route => $"{route.ConnectionId}/{route.ModelId}" == parts[2]);
        if (route == null || !RunRoutes().Contains(route))
            return new("Model route is unavailable for this run. Use /models.", run);

        var bindings = new Dictionary<string, ModelBinding>(state.Bindings ?? [], StringComparer.Ordinal);
        var binding = bindings.GetValueOrDefault(parts[1]) ?? new(null, null, 0);
        bindings[parts[1]] = binding with { Pending = route };
        run = Append(run, "Model switch queued", parts[2], parts[1]);
        var reply = new Reply("Model switch queued for the next turn.", run, Bindings: CopyBindings(bindings));
        Save(state with { Run = run, Bindings = bindings, Receipts = new(state.Receipts) { [id] = reply } });
        var previous = bindingChanged;
        bindingChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.TrySetResult();
        return reply;
    }

    public void SetPermissionRules(params PermissionRule[] rules)
    {
        lock (gate)
        {
            if (rules.Any(rule => rule.Scope != "run"))
                throw new ArgumentException("Run-level rules must use the run scope.", nameof(rules));
            Save(state with { Permissions = rules });
        }
    }

    /// <summary>Sets one task-scoped rule; it may tighten but never relax the run-level ceiling.</summary>
    public void SetTaskPermission(string target, string operation, PermissionDecision decision)
    {
        lock (gate)
        {
            var rules = (state.Permissions ?? []).ToList();
            var ceiling = rules.SingleOrDefault(rule => rule.Scope == "run" && rule.Operation == operation);
            if (ceiling is { Decision: PermissionDecision.Block } && decision != PermissionDecision.Block)
                throw new InvalidOperationException($"A task rule cannot exceed the run authority ceiling for {operation}.");
            rules.RemoveAll(rule => rule.Scope == target && rule.Operation == operation);
            rules.Add(new(target, operation, decision));
            Save(state with { Permissions = [.. rules] });
        }
    }

    /// <summary>Resolves the effective permission decision for a target and operation, or null when no rule applies.</summary>
    private PermissionDecision? DecidePermission(string target, string operation)
    {
        var rules = state.Permissions ?? [];
        return rules.FirstOrDefault(rule => rule.Scope == target && rule.Operation == operation)?.Decision
            ?? rules.FirstOrDefault(rule => rule.Scope == "run" && rule.Operation == operation)?.Decision;
    }

    /// <summary>Requires every requested operation to match an explicit permission rule; an uncovered
    /// operation is unknown to the run policy and stops dispatch until a rule names it.</summary>
    public void RequirePermissionCoverage(bool required = true)
    {
        lock (gate)
        {
            if (state.PermissionCoverageRequired == required) return;
            Save(state with { PermissionCoverageRequired = required });
        }
    }

    /// <summary>Records an actionable reconnection prompt and holds the binding target after a
    /// disconnected-provider dispatch; /provider refresh releases the hold.</summary>
    public void RecordProviderDisconnection(string target, ModelRoute route, ProviderFailureKind kind)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var holds = new Dictionary<string, string>(state.ProviderHolds ?? [], StringComparer.Ordinal);
            holds[target] = route.ConnectionId;
            Save(state with
            {
                Run = Append(run, "Provider disconnected",
                    $"Model {route.ConnectionId}/{route.ModelId} failed ({kind}). Reconnect with /provider refresh {route.ConnectionId}; the eligible task resumes once the provider answers.", target),
                ProviderHolds = holds
            });
        }
    }

    /// <summary>Releases the reconnection holds of one provider once; replaying without holds changes nothing.</summary>
    public void MarkProviderReconnected(string connectionId)
    {
        lock (gate)
        {
            var holds = state.ProviderHolds ?? [];
            var remaining = holds.Where(pair => pair.Value != connectionId)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            if (remaining.Count == holds.Count) return;
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            Save(state with
            {
                Run = Append(run, "Provider reconnected",
                    $"/provider refresh {connectionId} answered; held targets resume.", null),
                ProviderHolds = remaining.Count == 0 ? null : remaining
            });
            workQueue?.NotifyChanged();
        }
    }

    /// <summary>Opts one discovered provider in or out of cache warming; enabling an unknown provider is
    /// refused, so warming never sends requests through an unconfigured connection.</summary>
    public void SetCacheWarming(string providerId, bool enabled)
    {
        lock (gate)
        {
            if (state.Run == null) throw new InvalidOperationException("No coding run.");
            if (enabled && !RunRoutes().Any(route => route.ConnectionId == providerId))
                throw new InvalidOperationException(
                    $"Provider {providerId} is not configured for this run; cache warming needs a discovered provider.");
            var optIn = new Dictionary<string, bool>(state.CacheWarmingOptIn ?? [], StringComparer.Ordinal);
            if (optIn.TryGetValue(providerId, out var current) && current == enabled) return;
            optIn[providerId] = enabled;
            Save(state with { CacheWarmingOptIn = optIn });
        }
    }

    /// <summary>Returns whether a provider is opted in for cache warming; callers issue the warm turn
    /// themselves, so every warm request stays a metered tracked attempt.</summary>
    public bool CacheWarmingEnabled(string providerId) =>
        (state.CacheWarmingOptIn ?? []).TryGetValue(providerId, out var enabled) && enabled;

    /// <summary>Persists complete content as a referenced artifact next to the journal and returns its descriptor.</summary>
}
