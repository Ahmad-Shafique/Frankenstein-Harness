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
    string? SettlementId = null,
    string? ModelId = null,
    string? WorkspacePath = null,
    string? RouteId = null);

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

public sealed record M4LocalRouteModel(
    string ModelId,
    string DisplayName,
    string Availability,
    string? UnavailableReason,
    bool IsDefault,
    bool SupportsNextTurnSwitch = true,
    bool RequiresFreshSession = false);

/// <summary>Operator-facing local route capability. `reason` is present for every unavailable route.</summary>
public sealed record M4LocalRouteCapability(
    string Id,
    string Label,
    bool Available,
    string? Reason,
    M4LocalRouteModel[]? Models = null);

public sealed record M4LocalChangedFile(string Path, int Added, int Deleted);

public sealed record M4LocalChangeSet(M4LocalChangedFile[] ChangedFiles, string UnifiedDiff, bool DiffTruncated = false);

public sealed record M4LocalCompletionRecord(
    string CompletionId,
    M4ThreadKey ThreadKey,
    string SegmentId,
    string NativeTurnId,
    bool IsRootCompletion,
    M4TerminalStatus TerminalStatus,
    DateTimeOffset CompletedAt,
    string Summary,
    int ChangedFilesCount,
    int ArtifactsCount,
    long EventSequence,
    M4LocalChangedFile[]? ChangedFiles = null,
    string? UnifiedDiff = null);

public sealed record M4LocalThreadRow(
    M4ThreadKey ThreadKey,
    string Title,
    string WorkspacePath,
    M4ExecutionSegmentBinding ActiveSegment,
    M4ThreadReviewProjection Projection,
    long CurrentCursor,
    DateTimeOffset UpdatedAt,
    string? WorktreePath = null);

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
    M4LocalCompletionRecord? LatestCompletion,
    M4LocalDecision? PendingDecision,
    string? ActiveNativeTurnId,
    string? ActivePrompt,
    long ThroughCursor,
    M4LocalReadingMetadata? Reading,
    string? WorktreePath = null,
    M4LocalChangedFile[]? ChangedFiles = null,
    string? UnifiedDiff = null);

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
    M4ThreadReviewProjection Projection,
    M4LocalChangedFile[]? ChangedFiles = null,
    string? UnifiedDiff = null,
    M4LocalCompletionRecord? Completion = null);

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
    bool? Approved = null,
    M4LocalRouteCapability[]? Routes = null,
    string? WorkspacePath = null);

