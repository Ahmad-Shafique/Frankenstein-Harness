using Harness.Core.M4.Contracts;

namespace Harness.Coordinator.M4.LocalGateway;

/// <summary>Route identity and turn execution boundary for the local M4 gateway.</summary>
public interface IM4TurnBackend
{
    string HarnessInstanceId { get; }
    string HarnessKind { get; }
    M4HarnessKind BindingHarnessKind { get; }
    string DisplayName { get; }
    string AccountAlias { get; }
    string ModelId { get; }
    string ModelDisplayName { get; }
    IReadOnlyList<string> Capabilities { get; }
    bool IsAvailable { get; }
    string? UnavailableReasonCode { get; }
    string? UnavailableReason { get; }
    string[] CreateChunks(string prompt);
    Task WaitBeforeChunkAsync(int chunkIndex, CancellationToken cancellationToken);
    string CompletionSummary(string prompt);
}

/// <summary>The honest default when no real harness adapter is configured.</summary>
public sealed class M4UnavailableTurnBackend : IM4TurnBackend
{
    private const string Refusal = "No harness is available to answer this turn.";

    public string HarnessInstanceId => "m4-unavailable";
    public string HarnessKind => "unavailable";
    public M4HarnessKind BindingHarnessKind => M4HarnessKind.Unavailable;
    public string DisplayName => "Unavailable";
    public string AccountAlias => "This device";
    public string ModelId => "unavailable";
    public string ModelDisplayName => "No model available";
    public IReadOnlyList<string> Capabilities => Array.Empty<string>();
    public bool IsAvailable => false;
    public string? UnavailableReasonCode => "no_harness_available";
    public string? UnavailableReason => Refusal;

    public string[] CreateChunks(string prompt) => throw new InvalidOperationException(Refusal);
    public Task WaitBeforeChunkAsync(int chunkIndex, CancellationToken cancellationToken) =>
        Task.FromException(new InvalidOperationException(Refusal));
    public string CompletionSummary(string prompt) => throw new InvalidOperationException(Refusal);
}

/// <summary>A deterministic echo route for explicit tests and demos only.</summary>
public sealed class M4StubTurnBackend : IM4TurnBackend
{
    private static readonly string[] StubCapabilities =
    ["start_session", "submit_turn", "stream_events", "approval_decision", "interrupt", "mark_reviewed_and_settle", "undo_settlement"];

    private readonly M4LocalTurnProvider provider;

    public M4StubTurnBackend(M4LocalTurnProvider? provider = null) =>
        this.provider = provider ?? new M4LocalTurnProvider();

    public string HarnessInstanceId => M4LocalGateway.HarnessInstanceId;
    public string HarnessKind => "local_stub";
    public M4HarnessKind BindingHarnessKind => M4HarnessKind.LocalStub;
    public string DisplayName => "Local stub (test only)";
    public string AccountAlias => "This device";
    public string ModelId => M4LocalGateway.ModelId;
    public string ModelDisplayName => "Local deterministic (test only)";
    public IReadOnlyList<string> Capabilities => StubCapabilities;
    public bool IsAvailable => true;
    public string? UnavailableReasonCode => null;
    public string? UnavailableReason => null;

    public string[] CreateChunks(string prompt) => provider.CreateChunks(prompt);
    public Task WaitBeforeChunkAsync(int chunkIndex, CancellationToken cancellationToken) =>
        provider.WaitBeforeChunkAsync(chunkIndex, cancellationToken);
    public string CompletionSummary(string prompt) => provider.CompletionSummary(prompt);
}
