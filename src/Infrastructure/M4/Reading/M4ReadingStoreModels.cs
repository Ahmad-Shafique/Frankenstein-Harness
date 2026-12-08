using Harness.Core;
using Harness.Core.M4.Contracts;

namespace Harness.Infrastructure.M4.Reading;

/// <summary>Durable sidecar store root persisted atomically at m4-reading.json next to m4-threads.json.</summary>
public sealed record M4ReadingStoreDocument(
    string ContractVersion,
    int SchemaVersion,
    string HostOwnerAccountId,
    M4EntryAnchor[] EntryAnchors,
    M4UndoRecord[] UndoRecords,
    M4AnnouncementEntry[] Announcements,
    M4ReadingReceipt[] Receipts,
    M4ReopenedReview[] ReopenedReviews,
    M4UnseenAnchor[] UnseenAnchors);

/// <summary>
/// Captured pre-link position for a deep-link entry so entry never advances past skipped
/// content and Back restores exactly where the reader was.
/// </summary>
public sealed record M4EntryAnchor(
    string AnchorToken,
    string AccountId,
    string EnvironmentId,
    string LocalThreadId,
    long PreEntryLastReadSequence,
    long? PreEntryUnseenAnchorSequence,
    long TargetSequence,
    long ProvisionalReadSequence,
    DateTimeOffset StartedAt,
    bool Active);

/// <summary>
/// First-class undo record keyed to its exact settlement (settlementId + reviewedCompletionId).
/// Created at settlement time (or lazily at first undo adjudication from durable settlement state);
/// ExpiresAt is a HARD host-side rejection boundary (settledAt + 15 s transient window).
/// </summary>
public sealed record M4UndoRecord(
    string UndoRecordId,
    string EnvironmentId,
    string LocalThreadId,
    string SettlementId,
    string ReviewedCompletionId,
    string SettledByAccountId,
    string SettledByClientId,
    DateTimeOffset SettledAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? UndoneAt = null,
    string? UndoneByCommandId = null);

/// <summary>Host-side mirror of U1's announcer dedupe ledger: same kind on the same thread never re-announces inside the window.</summary>
public sealed record M4AnnouncementEntry(
    string AccountId,
    string EnvironmentId,
    string LocalThreadId,
    string DedupeKey,
    DateTimeOffset LastAnnouncedAt);

/// <summary>
/// Persisted adjudication receipt for R1 host commands (record-read, jump, undo, recover,
/// deep-link transitions) so retries — including of rejected commands — replay the identical receipt.
/// </summary>
public sealed record M4ReadingReceipt(
    string CommandId,
    string Kind,
    string Outcome,
    string ReceiptId,
    string EnvironmentId,
    string LocalThreadId,
    DateTimeOffset AdjudicatedAt,
    bool EffectApplied,
    long? ResultingSequence,
    string? ResultingGroup,
    string? ReasonCode,
    string? TargetId = null,
    string? TargetCompletionId = null);

/// <summary>Persistent Settled recovery marker: a settled item re-opened as review WITHOUT unsetting or restarting native work.</summary>
public sealed record M4ReopenedReview(
    string AccountId,
    string EnvironmentId,
    string LocalThreadId,
    string SettlementId,
    string CompletionId,
    string CommandId,
    DateTimeOffset ReopenedAt,
    bool Active);

/// <summary>
/// Frozen "Since you last looked" divider per account and thread, captured on entry/reconnect.
/// New events never move it; it deactivates when the reader reads to or past it.
/// Also carries the last reconnect instant for U1 jump-offer reconnect-quiet suppression.
/// </summary>
public sealed record M4UnseenAnchor(
    string AccountId,
    string EnvironmentId,
    string LocalThreadId,
    long AnchorSequence,
    DateTimeOffset CapturedAt,
    bool Active);
