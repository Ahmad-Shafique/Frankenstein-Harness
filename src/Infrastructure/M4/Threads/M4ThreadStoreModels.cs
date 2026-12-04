using Harness.Core;
using Harness.Core.M4.Contracts;

namespace Harness.Infrastructure.M4.Threads;

/// <summary>Sidecar store root persisted atomically at m4-threads.json alongside legacy fixture.json.</summary>
public sealed record M4ThreadStoreDocument(
    string ContractVersion,
    int SchemaVersion,
    string EnvironmentId,
    string HostOwnerAccountId,
    M4LegacyMigrationState? Migration,
    M4StoredThread[] Threads);

/// <summary>Checkpointed legacy migration progress enabling idempotent retry after interruption.</summary>
public sealed record M4LegacyMigrationState(
    string Status,
    string? SourceFixtureSha256,
    Guid[] MigratedLegacyRunIds,
    int ArchivedMigratedCount,
    int ActiveMigratedCount,
    DateTimeOffset? StartedAt = null,
    DateTimeOffset? CompletedAt = null);

/// <summary>Read-only characterization of a legacy fixture.json prior to M4 migration.</summary>
public sealed record M4LegacyJournalCharacterization(
    bool FixtureExists,
    string? FixtureSha256,
    Guid? ActiveRunId,
    RunLifecycle? ActiveLifecycle,
    bool ActiveIsTerminal,
    int ActiveEventCount,
    Guid[] ArchivedRunIds,
    Guid[] UnboundRouteRunIds,
    Guid[] AlreadyMigratedRunIds);

/// <summary>Durable host-authoritative state for one concurrent M4 thread keyed by (environmentId, localThreadId).</summary>
public sealed record M4StoredThread(
    M4ThreadIdentityRecord Identity,
    bool ActiveWorkRunning,
    string[] PendingApprovalIds,
    string[] PendingQuestionIds,
    string[] PendingRecoveryDecisionIds,
    M4CompletionRecord[] RecordedCompletions,
    M4ReadPosition[] ReadPositions,
    long EarliestAvailableSequence,
    long CurrentCursor,
    M4ThreadEvent[] Events,
    M4CommandReceipt[] SettledReceipts,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? LatestRootCompletionId = null,
    string? ReviewedCompletionId = null,
    M4SettlementRecord? ActiveSettlement = null)
{
    public M4ThreadKey ThreadKey => Identity.ThreadKey;

    public M4ThreadReviewState ToReviewState(string? accountId = null)
    {
        var readPos = accountId == null
            ? ReadPositions.FirstOrDefault()
            : ReadPositions.FirstOrDefault(r => string.Equals(r.AccountId, accountId, StringComparison.Ordinal));
        return new M4ThreadReviewState(
            ThreadKey: Identity.ThreadKey,
            HostOwnerAccountId: Identity.OwnerAccountId,
            ActiveWorkRunning: ActiveWorkRunning,
            PendingApprovalIds: PendingApprovalIds,
            PendingQuestionIds: PendingQuestionIds,
            PendingRecoveryDecisionIds: PendingRecoveryDecisionIds,
            RecordedCompletions: RecordedCompletions,
            CurrentCursor: CurrentCursor,
            SettledReceipts: SettledReceipts,
            LatestRootCompletionId: LatestRootCompletionId,
            ReviewedCompletionId: ReviewedCompletionId,
            ActiveSettlement: ActiveSettlement,
            ReadPosition: readPos);
    }
}
