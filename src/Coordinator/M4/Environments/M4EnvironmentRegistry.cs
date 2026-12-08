using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Harness.Core.M4.Contracts;
using Harness.Infrastructure;

// H1 card · durable coordinator-side environment/host registry (contract M4/1).
//
// Upstream provenance (vendor pin 9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb, read-only study):
// - ServerEnvironment.ts persists the environment ID host-side and keeps it stable across restarts
//   and endpoint changes; enrollment here is therefore idempotent on that durable ID.
// - 04_environment-auth.md: the host issues access itself; pairing narrows only; raw credentials
//   appear exactly once (creation response); listings are metadata only; revocation cuts a viewer
//   off at once and re-pairing requires a fresh grant.
// - 06_t3-connect.md anti-hijack: an active environment ID must not be re-linked under a different
//   key (enrollment_conflict).
// - 09_connection-runtime.md: an involuntary disconnect keeps the registration (offline rows keep
//   last-confirmed state and cached projections); only explicit removal clears credentials.
// - ServerEnvironmentLabel.ts: the friendly name is host-resolved label provenance, never identity.
//
// Thread-level state (groups, cursors, review) is owned by B1 under the same M4/1 contract; this
// registry deliberately answers only environment-scoped questions: enrollment, discovery, labels,
// viewer grants/revocation, offline semantics, and command authorization/idempotency keyed by
// commandId per the M4/1 idempotency schema.

public sealed class M4EnvironmentRegistry
{
    public const string StateFileName = "environments.json";
    private const string RawViewerTokenPrefix = "cv1.";
    private static readonly TimeSpan ApprovalCodeLifetime = TimeSpan.FromMinutes(10); // upstream: code valid 10 minutes
    private const string ApprovalCodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";    // unambiguous charset

    private static readonly JsonSerializerOptions PersistenceOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _gate = new();
    private readonly string _statePath;
    private M4RegistryState _state;

    public M4EnvironmentRegistry(string stateDirectory)
    {
        Directory.CreateDirectory(stateDirectory);
        _statePath = Path.Combine(stateDirectory, StateFileName);
        _state = Load();
    }

    // ---- persisted state -------------------------------------------------

    internal sealed record M4RegistryState(List<M4EnvironmentRecord> Environments);

    internal sealed record M4EnvironmentRecord(
        string EnvironmentId,
        string FriendlyName,
        string? Disambiguator,
        bool IsCurrentDevice,
        string OwnerAccountId,
        bool RequireDeviceApproval,
        string? LabelSource,
        string EnrollmentSecretHash,
        M4HostConnectionStatus ConnectionStatus,
        DateTimeOffset LastConfirmedAt,
        List<M4ViewerRecord> Viewers,
        List<M4CommandReceipt> SettledReceipts);

    /// <summary>Viewer grant row. The raw token is never stored — only its SHA-256 hash and the
    /// public token id (04_environment-auth.md: no recoverable secrets in read models).</summary>
    internal sealed record M4ViewerRecord(
        string ViewerTokenId,
        string ViewerTokenHash,
        string ClientId,
        string DeviceLabel,
        string Status,
        string? ApprovalCode,
        DateTimeOffset? ApprovalCodeExpiresAt,
        DateTimeOffset RegisteredAt,
        DateTimeOffset? ApprovedAt,
        DateTimeOffset? RevokedAt);

    private M4RegistryState Load()
    {
        if (!File.Exists(_statePath))
        {
            return new M4RegistryState([]);
        }
        var state = JsonSerializer.Deserialize<M4RegistryState>(File.ReadAllText(_statePath), PersistenceOptions);
        return state ?? new M4RegistryState([]);
    }

    private void Save()
    {
        AtomicJsonFile.WriteText(_statePath, JsonSerializer.Serialize(_state, PersistenceOptions));
    }

    // ---- identifiers / labels (exact M4/1 evaluator semantics) -----------

    /// <summary>The M4/1 disambiguator rule: an explicit disambiguator wins; otherwise the non-secret
    /// last 4 characters of the durable environmentId (K0 open-question default, kept here).</summary>
    public static string ResolveSuffix(string environmentId, string? disambiguator) =>
        string.IsNullOrWhiteSpace(disambiguator)
            ? environmentId[^Math.Min(4, environmentId.Length)..]
            : disambiguator;

    /// <summary>Display label projection over the owner's current host population: the suffix appears
    /// only while a friendly-name collision exists, and the suffix value itself is stable across
    /// renames because it derives from environmentId/disambiguator, never from list order.</summary>
    public static string ResolveDisplayLabel(string friendlyName, string environmentId, string? disambiguator, int sameNameCount)
    {
        if (sameNameCount <= 1)
        {
            return friendlyName;
        }
        return $"{friendlyName} ({ResolveSuffix(environmentId, disambiguator)})";
    }

    private M4EnvironmentHostListing Project(M4EnvironmentRecord record)
    {
        var sameName = _state.Environments.Count(entry =>
            string.Equals(entry.OwnerAccountId, record.OwnerAccountId, StringComparison.Ordinal) &&
            string.Equals(entry.FriendlyName, record.FriendlyName, StringComparison.Ordinal));
        var suffix = ResolveSuffix(record.EnvironmentId, record.Disambiguator);
        var suffixApplied = sameName > 1;
        return new M4EnvironmentHostListing(
            EnvironmentId: record.EnvironmentId,
            FriendlyName: record.FriendlyName,
            DisplayLabel: ResolveDisplayLabel(record.FriendlyName, record.EnvironmentId, record.Disambiguator, sameName),
            DisambiguatorUsed: suffixApplied ? suffix : null,
            SuffixApplied: suffixApplied,
            IsCurrentDevice: record.IsCurrentDevice,
            OwnerAccountId: record.OwnerAccountId,
            ConnectionStatus: record.ConnectionStatus,
            LastConfirmedAt: record.LastConfirmedAt,
            LastStateConfirmed: record.ConnectionStatus == M4HostConnectionStatus.Online,
            RequireDeviceApproval: record.RequireDeviceApproval,
            ActiveViewerCount: record.Viewers.Count(viewer => viewer.Status == "active"));
    }

    // ---- enrollment (idempotent on the durable environmentId) ------------

    public M4EnrollHostResult EnrollHost(M4EnrollHostRequest request)
    {
        ValidateIdentifier(request.EnvironmentId, nameof(request.EnvironmentId));
        ValidateIdentifier(request.OwnerAccountId, nameof(request.OwnerAccountId));
        var friendlyName = NormalizeLabel(request.FriendlyName)
            ?? throw new ArgumentException("FriendlyName must be a non-empty label.", nameof(request));
        var secretHash = HashSecret(request.EnrollmentSecret)
            ?? throw new ArgumentException("EnrollmentSecret must be provided.", nameof(request));

        lock (_gate)
        {
            var existing = _state.Environments.SingleOrDefault(entry => entry.EnvironmentId == request.EnvironmentId);
            if (existing != null)
            {
                // Idempotent re-enrollment: same durable ID, same host key. Upstream anti-hijack:
                // a different key may not claim an active environment ID.
                if (!string.Equals(existing.EnrollmentSecretHash, secretHash, StringComparison.Ordinal) ||
                    !string.Equals(existing.OwnerAccountId, request.OwnerAccountId, StringComparison.Ordinal))
                {
                    return new M4EnrollHostResult(false, false, "enrollment_conflict", null);
                }
                // A confirmed heartbeat from the host is the only liveness evidence accepted here;
                // re-enrollment never silently rewrites the owner-renamed label (use RenameHost).
                var refreshed = existing with
                {
                    ConnectionStatus = M4HostConnectionStatus.Online,
                    LastConfirmedAt = request.EnrolledAt
                };
                Replace(existing, refreshed);
                Save();
                return new M4EnrollHostResult(true, true, null, Project(refreshed));
            }

            var record = new M4EnvironmentRecord(
                EnvironmentId: request.EnvironmentId,
                FriendlyName: friendlyName,
                Disambiguator: NormalizeLabel(request.Disambiguator),
                IsCurrentDevice: request.IsCurrentDevice,
                OwnerAccountId: request.OwnerAccountId,
                RequireDeviceApproval: request.RequireDeviceApproval,
                LabelSource: NormalizeLabel(request.LabelSource),
                EnrollmentSecretHash: secretHash,
                ConnectionStatus: M4HostConnectionStatus.Online,
                LastConfirmedAt: request.EnrolledAt,
                Viewers: [],
                SettledReceipts: []);
            _state.Environments.Add(record);
            Save();
            return new M4EnrollHostResult(true, false, null, Project(record));
        }
    }

    // ---- discovery (account isolation) -----------------------------------

    /// <summary>Account-scoped discovery per MILESTONE-4 "signed-in devices": a signed-in account sees
    /// exactly the hosts enrolled under that account; a foreign account sees nothing at all.</summary>
    public IReadOnlyList<M4EnvironmentHostListing> ListHosts(string requestingAccountId)
    {
        ValidateIdentifier(requestingAccountId, nameof(requestingAccountId));
        lock (_gate)
        {
            return _state.Environments
                .Where(entry => string.Equals(entry.OwnerAccountId, requestingAccountId, StringComparison.Ordinal))
                .Select(Project)
                .ToArray();
        }
    }

    public M4OfflineStateResult GetOfflineState(string environmentId, string requestingAccountId)
    {
        ValidateIdentifier(environmentId, nameof(environmentId));
        lock (_gate)
        {
            var record = FindForAccount(environmentId, requestingAccountId, out var denial);
            if (record == null)
            {
                return new M4OfflineStateResult(false, denial, null);
            }
            var state = new M4HostOfflineState(
                EnvironmentId: record.EnvironmentId,
                ConnectionStatus: record.ConnectionStatus,
                LastConfirmedAt: record.LastConfirmedAt,
                RegistrationRetained: true,
                CachedProjectionsReadable: true);
            return new M4OfflineStateResult(true, null, state);
        }
    }

    // ---- rename (label only, never the binding) ---------------------------

    public M4RenameHostResult RenameHost(M4RenameHostRequest request)
    {
        ValidateIdentifier(request.EnvironmentId, nameof(request.EnvironmentId));
        var newName = NormalizeLabel(request.NewFriendlyName)
            ?? throw new ArgumentException("NewFriendlyName must be a non-empty label.", nameof(request));
        lock (_gate)
        {
            var record = FindForAccount(request.EnvironmentId, request.RequestedByAccountId, out var denial);
            if (record == null)
            {
                return new M4RenameHostResult(false, denial, null, null);
            }
            if (string.Equals(record.FriendlyName, newName, StringComparison.Ordinal))
            {
                return new M4RenameHostResult(true, null, null, Project(record));
            }
            var renamed = record with { FriendlyName = newName };
            Replace(record, renamed);
            Save();
            var renameEvent = new M4HostRenameEvent(
                EnvironmentId: record.EnvironmentId,
                PreviousFriendlyName: record.FriendlyName,
                NewFriendlyName: newName,
                RenamedAt: request.RenamedAt);
            return new M4RenameHostResult(true, null, renameEvent, Project(renamed));
        }
    }

    // ---- viewer registration / approval / revocation ----------------------

    public M4ViewerRegistrationResult RegisterViewer(M4ViewerRegistrationRequest request)
    {
        ValidateIdentifier(request.EnvironmentId, nameof(request.EnvironmentId));
        ValidateIdentifier(request.ClientId, nameof(request.ClientId));
        lock (_gate)
        {
            var record = FindForAccount(request.EnvironmentId, request.AccountId, out var denial);
            if (record == null)
            {
                return new M4ViewerRegistrationResult(false, false, false, denial, null, null, null, null);
            }

            // Idempotent re-registration for the same client: metadata only, the raw token is never
            // re-issued (creation-only credential). Revoked pairings always need a fresh grant.
            var existing = record.Viewers
                .Where(viewer => viewer.ClientId == request.ClientId && viewer.Status != "revoked")
                .OrderByDescending(viewer => viewer.RegisteredAt)
                .FirstOrDefault();
            if (existing != null)
            {
                if (existing.Status == "active")
                {
                    return new M4ViewerRegistrationResult(true, true, false, null, existing.ViewerTokenId, null, null, null);
                }
                return new M4ViewerRegistrationResult(true, true, true, null, null, null,
                    existing.ApprovalCode, existing.ApprovalCodeExpiresAt);
            }

            var code = record.RequireDeviceApproval ? NewApprovalCode() : null;
            var expires = record.RequireDeviceApproval ? (DateTimeOffset?)request.RequestedAt + ApprovalCodeLifetime : null;
            var pending = new M4ViewerRecord(
                ViewerTokenId: "pending-" + HashMaterial($"{request.EnvironmentId}|{request.ClientId}|{request.RequestedAt.UtcTicks}")[..16],
                ViewerTokenHash: string.Empty,
                ClientId: request.ClientId,
                DeviceLabel: NormalizeLabel(request.DeviceLabel) ?? request.ClientId,
                Status: record.RequireDeviceApproval ? "pending_approval" : "active",
                ApprovalCode: code,
                ApprovalCodeExpiresAt: expires,
                RegisteredAt: request.RequestedAt,
                ApprovedAt: record.RequireDeviceApproval ? null : (DateTimeOffset?)request.RequestedAt,
                RevokedAt: null);
            string? rawToken = null;
            string tokenId = pending.ViewerTokenId;
            if (!record.RequireDeviceApproval)
            {
                // Host-issued access: mint the raw token now; it appears exactly once, in this
                // creation response (04_environment-auth.md) and is never stored or returned again.
                var token = MintViewerToken(request.EnvironmentId, request.ClientId, request.RequestedAt);
                pending = pending with { ViewerTokenId = token.TokenId, ViewerTokenHash = token.TokenHash };
                tokenId = token.TokenId;
                rawToken = token.Raw;
            }
            record.Viewers.Add(pending);
            Save();
            return new M4ViewerRegistrationResult(
                true, false, record.RequireDeviceApproval, null,
                tokenId, rawToken, code, expires);
        }
    }

    public M4ViewerApprovalResult ApproveViewer(M4ViewerApprovalRequest request)
    {
        ValidateIdentifier(request.EnvironmentId, nameof(request.EnvironmentId));
        lock (_gate)
        {
            var record = FindForAccount(request.EnvironmentId, request.ApprovedByAccountId, out var denial);
            if (record == null)
            {
                return new M4ViewerApprovalResult(false, denial, null, null, null, null);
            }
            var pending = record.Viewers.FirstOrDefault(viewer =>
                viewer.Status == "pending_approval" &&
                viewer.ApprovalCode == request.ApprovalCode);
            if (pending == null ||
                pending.ApprovalCodeExpiresAt is not { } expires ||
                request.ApprovedAt > expires)
            {
                return new M4ViewerApprovalResult(false, "approval_code_invalid", null, null, null, null);
            }
            var token = MintViewerToken(record.EnvironmentId, pending.ClientId, request.ApprovedAt);
            var approved = pending with
            {
                ViewerTokenId = token.TokenId,
                ViewerTokenHash = token.TokenHash,
                Status = "active",
                ApprovedAt = request.ApprovedAt,
                ApprovalCode = null,
                ApprovalCodeExpiresAt = null
            };
            Replace(record, record with { Viewers = record.Viewers.Select(v => ReferenceEquals(v, pending) ? approved : v).ToList() });
            Save();
            return new M4ViewerApprovalResult(true, null, token.TokenId, token.Raw, approved.DeviceLabel, approved.ClientId);
        }
    }

    public M4ViewerRevocationResult RevokeViewer(M4ViewerRevocationRequest request)
    {
        ValidateIdentifier(request.EnvironmentId, nameof(request.EnvironmentId));
        lock (_gate)
        {
            var record = FindForAccount(request.EnvironmentId, request.RevokedByAccountId, out var denial);
            if (record == null)
            {
                return new M4ViewerRevocationResult(false, false, denial);
            }
            var viewer = record.Viewers.FirstOrDefault(entry => entry.ViewerTokenId == request.ViewerTokenId);
            if (viewer == null)
            {
                return new M4ViewerRevocationResult(false, false, "viewer_not_found");
            }
            if (viewer.Status == "revoked")
            {
                return new M4ViewerRevocationResult(true, true, null);
            }
            // Revocation is not capped by the caller's scopes and cuts event + command access at
            // once; other viewers keep their grants (04_environment-auth.md).
            Replace(record, record with
            {
                Viewers = record.Viewers.Select(v => ReferenceEquals(v, viewer)
                    ? v with { Status = "revoked", RevokedAt = request.RevokedAt, ApprovalCode = null, ApprovalCodeExpiresAt = null }
                    : v).ToList()
            });
            Save();
            return new M4ViewerRevocationResult(true, false, null);
        }
    }

    /// <summary>Metadata-only viewer listing (04_environment-auth.md: no recoverable secrets in read
    /// models — no hashes, no raw tokens).</summary>
    public IReadOnlyList<M4ViewerMetadata> ListViewers(string environmentId, string requestingAccountId)
    {
        ValidateIdentifier(environmentId, nameof(environmentId));
        lock (_gate)
        {
            var record = FindForAccount(environmentId, requestingAccountId, out _);
            if (record == null)
            {
                return [];
            }
            return record.Viewers.Select(viewer => new M4ViewerMetadata(
                viewer.ViewerTokenId, viewer.ClientId, viewer.DeviceLabel, viewer.Status,
                viewer.RegisteredAt, viewer.ApprovedAt, viewer.RevokedAt)).ToArray();
        }
    }

    // ---- connectivity ------------------------------------------------------

    /// <summary>Host heartbeat: the only operation that advances <see cref="M4HostDescriptor.LastSeenAt"/>
    /// (LastConfirmedAt). Confirmed evidence of liveness, never inferred from client traffic.</summary>
    public void MarkHostOnline(string environmentId, DateTimeOffset confirmedAt)
    {
        ValidateIdentifier(environmentId, nameof(environmentId));
        lock (_gate)
        {
            var record = _state.Environments.SingleOrDefault(entry => entry.EnvironmentId == environmentId)
                ?? throw new InvalidOperationException($"Environment '{environmentId}' is not enrolled.");
            Replace(record, record with { ConnectionStatus = M4HostConnectionStatus.Online, LastConfirmedAt = confirmedAt });
            Save();
        }
    }

    /// <summary>Involuntary disconnect keeps the registration and the last-confirmed timestamp; the
    /// row becomes the offline stale-while-revalidate projection (09_connection-runtime.md).</summary>
    public void MarkHostOffline(string environmentId, DateTimeOffset observedAt)
    {
        ValidateIdentifier(environmentId, nameof(environmentId));
        lock (_gate)
        {
            var record = _state.Environments.SingleOrDefault(entry => entry.EnvironmentId == environmentId)
                ?? throw new InvalidOperationException($"Environment '{environmentId}' is not enrolled.");
            if (record.ConnectionStatus == M4HostConnectionStatus.Offline)
            {
                return;
            }
            Replace(record, record with { ConnectionStatus = M4HostConnectionStatus.Offline });
            Save();
            _ = observedAt; // observation time does not advance the last-confirmed anchor
        }
    }

    // ---- authorization -----------------------------------------------------

    /// <summary>Resolve an actor against durable state. Reads stay allowed while offline (stale-while-
    /// revalidate); connectivity is enforced per command in <see cref="DispatchCommand"/>. A revoked
    /// or unknown raw token fails closed as viewer_revoked.</summary>
    public M4ActorAuthorization AuthorizeActor(
        string environmentId, string accountId, string clientId, string deviceLabel, string? rawViewerToken)
    {
        ValidateIdentifier(environmentId, nameof(environmentId));
        lock (_gate)
        {
            var record = FindForAccount(environmentId, accountId, out var denial);
            if (record == null)
            {
                return new M4ActorAuthorization(false, denial, null);
            }
            if (rawViewerToken == null)
            {
                // Host-local coordinator actor: runs on the host itself, so no viewer grant applies.
                return new M4ActorAuthorization(true, null,
                    new M4ActorContext(accountId, clientId, deviceLabel, ViewerTokenId: null, ViewerRevoked: false));
            }
            var tokenHash = HashSecret(rawViewerToken)!;
            var viewer = record.Viewers.FirstOrDefault(entry => entry.ViewerTokenHash == tokenHash);
            if (viewer is null || viewer.Status != "active")
            {
                return new M4ActorAuthorization(false, "viewer_revoked", null);
            }
            if (!string.Equals(viewer.ClientId, clientId, StringComparison.Ordinal))
            {
                return new M4ActorAuthorization(false, "client_mismatch", null);
            }
            return new M4ActorAuthorization(true, null,
                new M4ActorContext(accountId, clientId, viewer.DeviceLabel, viewer.ViewerTokenId, ViewerRevoked: false));
        }
    }

    // ---- environment-scoped command gate (M4/1 idempotency schema) ---------

    /// <summary>Environment-scoped authorization + commandId idempotency for an M4/1 command envelope.
    /// Applied receipts settle durably and dedupe retries (same receiptId, outcome replayed, no second
    /// effect); denial receipts are rejections and stay retryable — they are never settled, so
    /// refusing while offline does not consume the commandId. Dedupe runs before the connectivity
    /// gate: a retry of an already-settled command succeeds from the durable receipt without the
    /// host. Thread-level projections (group/cursor) belong to B1 and are intentionally null here.
    /// Offline hosts refuse live commands from remote viewers with a usable reason and retain the
    /// client draft; the host-local coordinator actor keeps executing (it is the machine recovery
    /// runs on).</summary>
    public M4EnvironmentCommandResult DispatchCommand(M4CommandEnvelope envelope, string nextReceiptId)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        lock (_gate)
        {
            var record = _state.Environments.SingleOrDefault(entry => entry.EnvironmentId == envelope.ThreadKey.EnvironmentId);
            var now = envelope.IssuedAt;
            if (record == null)
            {
                return new M4EnvironmentCommandResult(
                    Deny(envelope, nextReceiptId, "environment_not_found",
                        "No enrolled environment matches this thread key.", now),
                    RetainLocalDraft: false, HostLastConfirmedAt: null);
            }
            if (!string.Equals(envelope.ContractVersion, M4ContractVersion.Current, StringComparison.Ordinal))
            {
                return new M4EnvironmentCommandResult(
                    Deny(envelope, nextReceiptId, "contract_version_mismatch",
                        $"Command declares '{envelope.ContractVersion}' but this host commits to '{M4ContractVersion.Current}'.", now),
                    RetainLocalDraft: false, record.LastConfirmedAt);
            }
            if (!string.Equals(envelope.Actor.AccountId, record.OwnerAccountId, StringComparison.Ordinal))
            {
                return new M4EnvironmentCommandResult(
                    Deny(envelope, nextReceiptId, "account_mismatch",
                        "Caller account does not own this environment.", now),
                    RetainLocalDraft: false, HostLastConfirmedAt: null);
            }
            var hostLocal = envelope.Actor.ViewerTokenId == null;
            if (!hostLocal)
            {
                var viewer = record.Viewers.FirstOrDefault(entry => entry.ViewerTokenId == envelope.Actor.ViewerTokenId);
                if (viewer is null || viewer.Status != "active" || envelope.Actor.ViewerRevoked)
                {
                    return new M4EnvironmentCommandResult(
                        Deny(envelope, nextReceiptId, "viewer_revoked",
                            "Viewer access has been revoked.", now),
                        RetainLocalDraft: false, HostLastConfirmedAt: null);
                }
                if (!string.Equals(viewer.ClientId, envelope.Actor.ClientId, StringComparison.Ordinal))
                {
                    return new M4EnvironmentCommandResult(
                        Deny(envelope, nextReceiptId, "client_mismatch",
                            "Viewer token is bound to a different client.", now),
                        RetainLocalDraft: false, HostLastConfirmedAt: null);
                }
            }

            // Settled-receipt dedupe by commandId (+ thread key) per M4/1: identical receiptId,
            // outcome replayed, no second effect, cursor untouched.
            var existing = record.SettledReceipts.FirstOrDefault(receipt =>
                string.Equals(receipt.CommandId, envelope.CommandId, StringComparison.Ordinal) &&
                receipt.ThreadKey == envelope.ThreadKey);
            if (existing != null)
            {
                return new M4EnvironmentCommandResult(
                    existing with { Outcome = M4CommandOutcome.Replayed, Deduplicated = true, EffectApplied = false },
                    RetainLocalDraft: false,
                    HostLastConfirmedAt: record.LastConfirmedAt);
            }

            if (!hostLocal && record.ConnectionStatus != M4HostConnectionStatus.Online)
            {
                var reason = record.ConnectionStatus switch
                {
                    M4HostConnectionStatus.Offline => "host_offline",
                    M4HostConnectionStatus.Reconnecting => "host_reconnecting",
                    _ => "host_unauthorized"
                };
                var unavailable = reason != "host_unauthorized";
                var detail = reason switch
                {
                    "host_offline" => $"Host is offline; last confirmed state is {record.LastConfirmedAt:O}. Live commands are refused and the local draft is retained.",
                    "host_reconnecting" => "Host is reconnecting; live commands are refused and the local draft is retained.",
                    _ => "Host requires re-authorization before live commands are accepted."
                };
                var denial = Deny(envelope, nextReceiptId, reason, detail, now,
                    unavailable ? M4CommandOutcome.RejectedUnavailable : M4CommandOutcome.RejectedDenied);
                return new M4EnvironmentCommandResult(denial, RetainLocalDraft: unavailable, record.LastConfirmedAt);
            }

            var receipt = new M4CommandReceipt(
                CommandId: envelope.CommandId,
                ReceiptId: nextReceiptId,
                ThreadKey: envelope.ThreadKey,
                Outcome: M4CommandOutcome.Applied,
                Deduplicated: false,
                EffectApplied: true,
                OriginalCommandId: envelope.CommandId,
                AppliedAt: now,
                ResultingGroup: null,
                ResultingCursor: null);
            Replace(record, record with { SettledReceipts = [.. record.SettledReceipts, receipt] });
            Save();
            return new M4EnvironmentCommandResult(receipt, RetainLocalDraft: false, record.LastConfirmedAt);
        }
    }

    // ---- helpers -----------------------------------------------------------

    private M4EnvironmentRecord? FindForAccount(string environmentId, string accountId, out string? denial)
    {
        var record = _state.Environments.SingleOrDefault(entry => entry.EnvironmentId == environmentId);
        if (record == null)
        {
            denial = "environment_not_found";
            return null;
        }
        if (!string.Equals(record.OwnerAccountId, accountId, StringComparison.Ordinal))
        {
            // Account isolation: a different account cannot discover or act on this host.
            denial = "account_mismatch";
            return null;
        }
        denial = null;
        return record;
    }

    private void Replace(M4EnvironmentRecord existing, M4EnvironmentRecord updated)
    {
        _state.Environments[_state.Environments.FindIndex(entry => ReferenceEquals(entry, existing))] = updated;
    }

    private static M4CommandReceipt Deny(M4CommandEnvelope envelope, string receiptId, string reasonCode, string reasonDetail,
        DateTimeOffset at, M4CommandOutcome outcome = M4CommandOutcome.RejectedDenied) =>
        new(
            CommandId: envelope.CommandId,
            ReceiptId: receiptId,
            ThreadKey: envelope.ThreadKey,
            Outcome: outcome,
            Deduplicated: false,
            EffectApplied: false,
            OriginalCommandId: envelope.CommandId,
            AppliedAt: at,
            ResultingGroup: null,
            ResultingCursor: null,
            ReasonCode: reasonCode,
            ReasonDetail: reasonDetail);

    private static void ValidateIdentifier(string value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"'{paramName}' must be a non-empty identifier.", paramName);
        }
    }

    private static string? NormalizeLabel(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static string HashMaterial(string material) =>
        M4ContractHashing.ComputeSha256Hex(Encoding.UTF8.GetBytes(material));

    private static string? HashSecret(string secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return null;
        }
        return HashMaterial(secret);
    }

    private static (string TokenId, string TokenHash, string Raw) MintViewerToken(string environmentId, string clientId, DateTimeOffset at)
    {
        // Random raw credential; only the hash and its public id are ever stored.
        var raw = RawViewerTokenPrefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var hash = HashMaterial(raw);
        var tokenId = "vtok-" + HashMaterial($"{environmentId}|{clientId}|{at.UtcTicks}|{hash}")[..16];
        return (tokenId, hash, raw);
    }

    private static string NewApprovalCode()
    {
        return new string(Enumerable.Range(0, 8)
            .Select(_ => ApprovalCodeAlphabet[RandomNumberGenerator.GetInt32(ApprovalCodeAlphabet.Length)])
            .ToArray());
    }
}
