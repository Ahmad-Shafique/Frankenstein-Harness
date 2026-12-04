using Harness.Core.M4.Contracts;

// H1 card · coordinator-side environment/host registry models (contract M4/1).
//
// Semantics are adapted from the pinned T3 upstream sources (vendor pin 9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb):
// - docs/internals/04_environment-auth.md: the environment issues its own sessions; pairing delegates
//   scopes and narrows only; only the creation response returns a raw credential ("No recoverable
//   secrets in read models"); revocation cuts a client off at once and is not capped by caller scopes.
// - docs/internals/05_remote.md: an environment keeps its ID across restarts and endpoint changes;
//   a rename changes only the display label, never the binding.
// - docs/internals/09_connection-runtime.md + environment/staleWhileRevalidate.ts: an involuntary
//   disconnect keeps the registration and cached projections; cached state stays readable offline
//   but must never imply a live connection; explicit removal clears credentials.
// - environment/ServerEnvironmentLabel.ts: the friendly label is host-resolved provenance
//   (override > OS name > cwd base name); it is a label, never an identity.
// - docs/internals/06_t3-connect.md: anti-hijack — a linked environment ID must not be relinked
//   under a different key until unlinked (enrollment_conflict below).

/// <summary>Request to enroll a host under its durable, host-persisted <see cref="M4HostDescriptor.EnvironmentId"/>.</summary>
public sealed record M4EnrollHostRequest(
    string EnvironmentId,
    string FriendlyName,
    string OwnerAccountId,
    string EnrollmentSecret,
    string? Disambiguator = null,
    bool RequireDeviceApproval = false,
    bool IsCurrentDevice = true,
    string? LabelSource = null,
    DateTimeOffset EnrolledAt = default);

public sealed record M4EnrollHostResult(
    bool Enrolled,
    bool AlreadyEnrolled,
    string? DenialReasonCode,
    M4EnvironmentHostListing? Host);

public sealed record M4RenameHostRequest(
    string EnvironmentId,
    string NewFriendlyName,
    string RequestedByAccountId,
    DateTimeOffset RenamedAt);

/// <summary>Rename result. Per M4/1 identifiers: only friendlyName/displayLabel change; environmentId,
/// viewer grants, thread keys and settled receipts are untouched.</summary>
public sealed record M4RenameHostResult(
    bool Applied,
    string? DenialReasonCode,
    M4HostRenameEvent? RenameEvent,
    M4EnvironmentHostListing? Host);

/// <summary>Metadata-only host row as discovered by a signed-in account (account isolation: a foreign
/// account never sees the row at all). <see cref="LastStateConfirmed"/> is false while the host is
/// offline: the row is the last-confirmed stale-while-revalidate projection, never a live promise.</summary>
public sealed record M4EnvironmentHostListing(
    string EnvironmentId,
    string FriendlyName,
    string DisplayLabel,
    string? DisambiguatorUsed,
    bool SuffixApplied,
    bool IsCurrentDevice,
    string OwnerAccountId,
    M4HostConnectionStatus ConnectionStatus,
    DateTimeOffset LastConfirmedAt,
    bool LastStateConfirmed,
    bool RequireDeviceApproval,
    int ActiveViewerCount);

/// <summary>Last-known host state kept readable while the host is offline (09_connection-runtime.md:
/// cached projections stay readable offline but never imply a live connection).</summary>
public sealed record M4HostOfflineState(
    string EnvironmentId,
    M4HostConnectionStatus ConnectionStatus,
    DateTimeOffset LastConfirmedAt,
    bool RegistrationRetained,
    bool CachedProjectionsReadable);

public sealed record M4OfflineStateResult(
    bool Found,
    string? DenialReasonCode,
    M4HostOfflineState? State);

public sealed record M4ViewerRegistrationRequest(
    string EnvironmentId,
    string AccountId,
    string ClientId,
    string DeviceLabel,
    DateTimeOffset RequestedAt);

/// <summary>Viewer registration result. When <see cref="RawViewerToken"/> is non-null it is the ONLY
/// place the raw credential ever appears (04_environment-auth.md); later listings carry
/// <see cref="ViewerTokenId"/> metadata only.</summary>
public sealed record M4ViewerRegistrationResult(
    bool Registered,
    bool AlreadyRegistered,
    bool PendingApproval,
    string? DenialReasonCode,
    string? ViewerTokenId,
    string? RawViewerToken,
    string? ApprovalCode,
    DateTimeOffset? ApprovalCodeExpiresAt);

public sealed record M4ViewerApprovalRequest(
    string EnvironmentId,
    string ApprovalCode,
    string ApprovedByAccountId,
    DateTimeOffset ApprovedAt);

public sealed record M4ViewerApprovalResult(
    bool Approved,
    string? DenialReasonCode,
    string? ViewerTokenId,
    string? RawViewerToken,
    string? DeviceLabel,
    string? ClientId);

public sealed record M4ViewerRevocationRequest(
    string EnvironmentId,
    string ViewerTokenId,
    string RevokedByAccountId,
    DateTimeOffset RevokedAt);

public sealed record M4ViewerRevocationResult(
    bool Revoked,
    bool AlreadyRevoked,
    string? DenialReasonCode);

/// <summary>Metadata-only viewer row (04_environment-auth.md: listings expose metadata only).</summary>
public sealed record M4ViewerMetadata(
    string ViewerTokenId,
    string ClientId,
    string DeviceLabel,
    string Status,
    DateTimeOffset RegisteredAt,
    DateTimeOffset? ApprovedAt,
    DateTimeOffset? RevokedAt);

/// <summary>Actor authorization resolved against durable registry state. Reads stay allowed while a
/// host is offline (stale-while-revalidate); only live commands are gated on connectivity.</summary>
public sealed record M4ActorAuthorization(
    bool Allowed,
    string? DenialReasonCode,
    M4ActorContext? Actor);

/// <summary>Environment-scoped command outcome. <see cref="Receipt"/> follows the M4/1 idempotency
/// schema exactly; the wrapper carries environment-scoped hints (offline refusals retain the local
/// draft per MILESTONE-4 "Disable commands that require a live host, retain the draft").</summary>
public sealed record M4EnvironmentCommandResult(
    M4CommandReceipt Receipt,
    bool RetainLocalDraft,
    DateTimeOffset? HostLastConfirmedAt);
