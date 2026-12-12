using Harness.Core.M4.Contracts;

namespace Harness.Core.M4.LocalGateway;

/// <summary>Closed, local-only operation envelope carried on the existing coordinator pipe.</summary>
public sealed record M4LocalRequest(
    string Operation,
    M4ThreadKey? ThreadKey = null,
    string? NativeTurnId = null,
    string? Prompt = null,
    long? AfterSequence = null,
    int? PageSize = null,
    string? CompletionId = null,
    string? DecisionId = null,
    bool? Approved = null,
    string? SettlementId = null);

public sealed record M4LocalHostMetadata(
    string EnvironmentId,
    string FriendlyName,
    string DisplayLabel,
    string OwnerAccountId,
    string ConnectionStatus,
    bool IsCurrentDevice,
    DateTimeOffset LastConfirmedAt,
    string? WorkspaceName = null);

/// <summary>Only the operations implemented by the deterministic local route are advertised.</summary>
public sealed record M4LocalRouteMetadata(
    string HarnessInstanceId,
    string HarnessKind,
    string DisplayName,
    string AccountAlias,
    string ModelId,
    string ModelDisplayName,
    string[] Capabilities);

public sealed record M4LocalThreadRow(
    M4ThreadKey ThreadKey,
    string Title,
    string WorkspacePath,
    M4ExecutionSegmentBinding ActiveSegment,
    M4ThreadReviewProjection Projection,
    long CurrentCursor,
    DateTimeOffset UpdatedAt);

public sealed record M4LocalSidebar(
    M4LocalThreadRow[] NeedsAttention,
    M4LocalThreadRow[] Working,
    M4LocalThreadRow[] Settled);

public sealed record M4LocalReadingMetadata(
    long? DurableReadPosition,
    long AnchorSequence,
    bool ReviewReopened,
    DateTimeOffset ReconnectQuietUntil);

public sealed record M4LocalDecision(
    string DecisionId,
    string Kind,
    string Summary);

public sealed record M4LocalThreadSnapshot(
    M4ThreadKey ThreadKey,
    string Title,
    string WorkspacePath,
    M4ExecutionSegmentBinding ActiveSegment,
    M4ThreadReviewProjection Projection,
    M4ThreadEvent[] Events,
    M4CompletionRecord? LatestCompletion,
    M4LocalDecision? PendingDecision,
    string? ActiveNativeTurnId,
    string? ActivePrompt,
    long ThroughCursor,
    M4LocalReadingMetadata? Reading);

public sealed record M4LocalTurnSubmission(
    M4ThreadKey ThreadKey,
    string NativeTurnId,
    long StartCursor,
    M4CommandReceipt Receipt,
    M4ThreadReviewProjection? Projection);

public sealed record M4LocalPollPage(
    M4ThreadKey ThreadKey,
    string NativeTurnId,
    long AfterSequence,
    long NextCursor,
    long EarliestCursor,
    long LatestCursor,
    bool HasMore,
    bool Done,
    string Status,
    M4ThreadEvent[] Events,
    M4ThreadReviewProjection Projection);

/// <summary>Typed result envelope. Status and reason codes are stable strings at both transports.</summary>
public sealed record M4LocalReply(
    bool Success,
    string Status,
    string? ReasonCode = null,
    string? Reason = null,
    M4LocalHostMetadata? Host = null,
    M4LocalRouteMetadata? Route = null,
    M4LocalSidebar? Sidebar = null,
    M4LocalThreadSnapshot? Snapshot = null,
    M4LocalTurnSubmission? Submission = null,
    M4LocalPollPage? Poll = null,
    M4CommandReceipt? Receipt = null,
    M4ThreadReviewProjection? Projection = null,
    bool? Approved = null);

