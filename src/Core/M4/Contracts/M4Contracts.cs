using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Harness.Core.M4.Contracts;

/// <summary>Version identifier for the Milestone 4 shared cross-client/host contract suite.</summary>
public static class M4ContractVersion
{
    public const string Current = "M4/1";
}

#region Shared Enums

public enum M4ContractArea
{
    [JsonStringEnumMemberName("identifiers")] Identifiers,
    [JsonStringEnumMemberName("capabilities")] Capabilities,
    [JsonStringEnumMemberName("cursor")] Cursor,
    [JsonStringEnumMemberName("idempotency")] Idempotency,
    [JsonStringEnumMemberName("review")] Review,
    [JsonStringEnumMemberName("notifications")] Notifications
}

public enum M4CaseClass
{
    [JsonStringEnumMemberName("active")] Active,
    [JsonStringEnumMemberName("completion")] Completion,
    [JsonStringEnumMemberName("stale")] Stale,
    [JsonStringEnumMemberName("duplicate")] Duplicate,
    [JsonStringEnumMemberName("denied")] Denied
}

public enum M4HarnessKind
{
    [JsonStringEnumMemberName("codex")] Codex,
    [JsonStringEnumMemberName("claude_code")] ClaudeCode,
    [JsonStringEnumMemberName("deepseek_harness")] DeepSeekHarness,
    [JsonStringEnumMemberName("kimi_desktop")] KimiDesktop,
    [JsonStringEnumMemberName("zcode")] ZCode,
    [JsonStringEnumMemberName("unavailable")] Unavailable,
    [JsonStringEnumMemberName("local_stub")] LocalStub
}

public enum M4SessionOwnership
{
    [JsonStringEnumMemberName("managed")] Managed,
    [JsonStringEnumMemberName("attached_desktop")] AttachedDesktop
}

public enum M4HostConnectionStatus
{
    [JsonStringEnumMemberName("online")] Online,
    [JsonStringEnumMemberName("offline")] Offline,
    [JsonStringEnumMemberName("reconnecting")] Reconnecting,
    [JsonStringEnumMemberName("unauthorized")] Unauthorized
}

public enum M4CapabilityStatus
{
    [JsonStringEnumMemberName("available")] Available,
    [JsonStringEnumMemberName("unavailable")] Unavailable
}

public enum M4HarnessCapability
{
    [JsonStringEnumMemberName("start_session")] StartSession,
    [JsonStringEnumMemberName("attach_desktop_session")] AttachDesktopSession,
    [JsonStringEnumMemberName("submit_turn")] SubmitTurn,
    [JsonStringEnumMemberName("stream_events")] StreamEvents,
    [JsonStringEnumMemberName("approval_decision")] ApprovalDecision,
    [JsonStringEnumMemberName("interrupt")] Interrupt,
    [JsonStringEnumMemberName("resume_session")] ResumeSession,
    [JsonStringEnumMemberName("model_switch_next_turn")] ModelSwitchNextTurn,
    [JsonStringEnumMemberName("cross_harness_handoff")] CrossHarnessHandoff
}

public enum M4BridgeStatus
{
    [JsonStringEnumMemberName("ready")] Ready,
    [JsonStringEnumMemberName("starting")] Starting,
    [JsonStringEnumMemberName("stopped")] Stopped,
    [JsonStringEnumMemberName("degraded")] Degraded
}

public enum M4ThreadGroup
{
    [JsonStringEnumMemberName("needs_attention")] NeedsAttention,
    [JsonStringEnumMemberName("working")] Working,
    [JsonStringEnumMemberName("settled")] Settled
}

public enum M4AttentionReason
{
    [JsonStringEnumMemberName("approval_needed")] ApprovalNeeded,
    [JsonStringEnumMemberName("question")] Question,
    [JsonStringEnumMemberName("recovery_decision")] RecoveryDecision,
    [JsonStringEnumMemberName("ready_for_review")] ReadyForReview
}

public enum M4TerminalStatus
{
    [JsonStringEnumMemberName("completed")] Completed,
    [JsonStringEnumMemberName("stopped")] Stopped,
    [JsonStringEnumMemberName("denied")] Denied,
    [JsonStringEnumMemberName("failed")] Failed
}

public enum M4ReplayStatus
{
    [JsonStringEnumMemberName("ok")] Ok,
    [JsonStringEnumMemberName("up_to_date")] UpToDate,
    [JsonStringEnumMemberName("gap_detected")] GapDetected,
    [JsonStringEnumMemberName("resync_required")] ResyncRequired,
    [JsonStringEnumMemberName("denied")] Denied
}

public enum M4ReconcileStatus
{
    [JsonStringEnumMemberName("none")] None,
    [JsonStringEnumMemberName("reconciliation_required")] ReconciliationRequired,
    [JsonStringEnumMemberName("resync_required")] ResyncRequired,
    [JsonStringEnumMemberName("reconciled")] Reconciled
}

public enum M4CommandKind
{
    [JsonStringEnumMemberName("submit_turn")] SubmitTurn,
    [JsonStringEnumMemberName("approve_decision")] ApproveDecision,
    [JsonStringEnumMemberName("deny_decision")] DenyDecision,
    [JsonStringEnumMemberName("interrupt")] Interrupt,
    [JsonStringEnumMemberName("switch_model")] SwitchModel,
    [JsonStringEnumMemberName("mark_reviewed_and_settle")] MarkReviewedAndSettle,
    [JsonStringEnumMemberName("request_changes")] RequestChanges,
    [JsonStringEnumMemberName("undo_settlement")] UndoSettlement,
    [JsonStringEnumMemberName("update_read_position")] UpdateReadPosition,
    [JsonStringEnumMemberName("resync_thread")] ResyncThread
}

public enum M4CommandOutcome
{
    [JsonStringEnumMemberName("applied")] Applied,
    [JsonStringEnumMemberName("replayed")] Replayed,
    [JsonStringEnumMemberName("rejected_stale")] RejectedStale,
    [JsonStringEnumMemberName("rejected_denied")] RejectedDenied,
    [JsonStringEnumMemberName("rejected_unavailable")] RejectedUnavailable,
    [JsonStringEnumMemberName("reconciliation_pending")] ReconciliationPending
}

public enum M4NotificationCategory
{
    [JsonStringEnumMemberName("question")] Question,
    [JsonStringEnumMemberName("approval")] Approval,
    [JsonStringEnumMemberName("completed_work")] CompletedWork
}

public enum M4NotificationAction
{
    [JsonStringEnumMemberName("deliver")] Deliver,
    [JsonStringEnumMemberName("suppress_disabled")] SuppressDisabled,
    [JsonStringEnumMemberName("suppress_duplicate")] SuppressDuplicate,
    [JsonStringEnumMemberName("suppress_stale")] SuppressStale,
    [JsonStringEnumMemberName("suppress_revoked")] SuppressRevoked,
    [JsonStringEnumMemberName("open_thread_current_state")] OpenThreadCurrentState,
    [JsonStringEnumMemberName("require_reauth")] RequireReauth,
    [JsonStringEnumMemberName("refuse_denied")] RefuseDenied
}

#endregion

#region Common Primitives

/// <summary>Composite durable thread key scoped to its owning execution host.</summary>
public sealed record M4ThreadKey(string EnvironmentId, string LocalThreadId)
{
    public string ToCompositeKey() => $"{EnvironmentId}/{LocalThreadId}";
}

/// <summary>Caller identity and revocation status for host authorization checks.</summary>
public sealed record M4ActorContext(
    string AccountId,
    string ClientId,
    string DeviceLabel,
    string? ViewerTokenId = null,
    bool ViewerRevoked = false);

/// <summary>Lightweight header shared by all M4 contract fixture JSON files.</summary>
public sealed record M4ContractFixtureHeader(
    string ContractVersion,
    M4ContractArea Area,
    M4CaseClass CaseClass,
    string FixtureId,
    string Description);

/// <summary>Typed fixture envelope pairing deterministic scenario input with expected outcomes.</summary>
public sealed record M4ContractFixture<TInput, TExpectation>(
    string ContractVersion,
    M4ContractArea Area,
    M4CaseClass CaseClass,
    string FixtureId,
    string Description,
    TInput Input,
    TExpectation Expectation);

#endregion

#region Area 1: Thread / Host / Native Identifiers

public sealed record M4HostDescriptor(
    string EnvironmentId,
    string FriendlyName,
    string? Disambiguator,
    string DisplayLabel,
    bool IsCurrentDevice,
    string OwnerAccountId,
    M4HostConnectionStatus ConnectionStatus,
    DateTimeOffset? LastSeenAt = null);

public sealed record M4ExecutionSegmentBinding(
    string SegmentId,
    string HarnessInstanceId,
    M4HarnessKind HarnessKind,
    string AccountRef,
    M4SessionOwnership SessionOwnership,
    string NativeSessionId,
    string? NativeTurnId,
    string? EffectiveModelId,
    long SegmentStartSequence,
    long SegmentCursor);

public sealed record M4ThreadIdentityRecord(
    M4ThreadKey ThreadKey,
    string WorkspacePath,
    string Title,
    string OwnerAccountId,
    M4ExecutionSegmentBinding ActiveSegment,
    M4ExecutionSegmentBinding[]? PriorSegments = null,
    bool LegacyReadOnly = false,
    string? LegacyRunId = null);

public sealed record M4HostRenameEvent(
    string EnvironmentId,
    string PreviousFriendlyName,
    string NewFriendlyName,
    DateTimeOffset RenamedAt);

public sealed record M4IdentifiersScenarioInput(
    M4HostDescriptor[] Hosts,
    M4ThreadIdentityRecord[] Threads,
    M4ActorContext RequestingActor,
    M4ThreadKey TargetThreadKey,
    M4HostRenameEvent? RenameEvent = null);

public sealed record M4IdentifiersExpectation(
    bool AccessAllowed,
    string? DenialReasonCode,
    string[] ExpectedDisplayLabels,
    bool ThreadKeysDistinct,
    bool RenamePreservesIds,
    bool LegacyArchiveIsReadOnly,
    M4ThreadKey? ResolvedThreadKey = null,
    string? ResolvedNativeSessionId = null,
    string? ResolvedNativeTurnId = null);

#endregion

#region Area 2: Route Capabilities + Per-Instance Model Catalog

public sealed record M4CapabilityEntry(
    M4HarnessCapability Capability,
    M4CapabilityStatus Status,
    string? Reason = null);

public sealed record M4ModelDescriptor(
    string ModelId,
    string DisplayName,
    M4CapabilityStatus Availability,
    string? UnavailableReason = null,
    bool IsDefault = false,
    bool SupportsNextTurnSwitch = true,
    bool RequiresFreshSession = false);

public sealed record M4HarnessInstanceDescriptor(
    string HarnessInstanceId,
    string EnvironmentId,
    M4HarnessKind HarnessKind,
    string DisplayName,
    string AccountAlias,
    M4SessionOwnership SessionOwnership,
    M4BridgeStatus BridgeStatus,
    M4CapabilityEntry[] Capabilities,
    M4ModelDescriptor[] Models,
    DateTimeOffset RefreshedAt);

public sealed record M4RouteSelectionRequest(
    M4ThreadKey ThreadKey,
    M4ActorContext Actor,
    string TargetHarnessInstanceId,
    string TargetModelId,
    M4HarnessCapability RequiredCapability,
    bool HasInFlightTurn = false,
    string? InFlightHarnessInstanceId = null,
    string? InFlightModelId = null,
    bool UserCancelledSwitch = false);

public sealed record M4HandoffPreview(
    bool Required,
    string TargetHarnessInstanceId,
    string TargetModelId,
    string ContextSummary,
    bool PreservesLocalThreadHistory);

public sealed record M4CapabilitiesScenarioInput(
    string HostOwnerAccountId,
    M4HarnessInstanceDescriptor[] Instances,
    M4RouteSelectionRequest SelectionRequest);

public sealed record M4CapabilitiesExpectation(
    bool SelectionAccepted,
    string? RejectionReasonCode,
    bool SilentSubstitutionAllowed,
    bool DraftPreserved,
    bool InFlightRecipientUnchanged,
    bool SingleModelStillDisplayed,
    bool AllUnavailableEntriesHaveReason,
    M4HandoffPreview? HandoffPreview = null);

#endregion

#region Area 3: Cursor and Gap Recovery

public sealed record M4ThreadEvent(
    M4ThreadKey ThreadKey,
    long Sequence,
    string SegmentId,
    string EventKind,
    string Summary,
    DateTimeOffset RecordedAt,
    string? NativeTurnId = null,
    string? CompletionId = null,
    string? DecisionId = null);

public sealed record M4ReadPosition(
    string AccountId,
    M4ThreadKey ThreadKey,
    long LastReadEventSequence,
    DateTimeOffset UpdatedAt,
    long? UnseenAnchorSequence = null);

public sealed record M4CursorReplayRequest(
    M4ThreadKey ThreadKey,
    M4ActorContext Actor,
    long ClientLastSequence,
    long[]? ClientAppliedSequences = null,
    int MaxEvents = 100,
    bool HasUnsentLocalDraft = false);

public sealed record M4ResyncRequest(
    M4ThreadKey ThreadKey,
    string Reason,
    long ClientLastSequence,
    long RequestedSnapshotFromSequence,
    bool PreserveLocalDraft);

public sealed record M4CursorReplayResponse(
    M4ThreadKey ThreadKey,
    M4ReplayStatus Status,
    long EarliestAvailableSequence,
    long LatestSequence,
    long NextCursor,
    bool GapDetected,
    bool HasMore,
    M4ReconcileStatus ReconcileStatus,
    M4ThreadEvent[] Events,
    M4ResyncRequest? ResyncRequest = null,
    string? DenialReasonCode = null);

public sealed record M4CursorScenarioInput(
    string HostOwnerAccountId,
    long EarliestAvailableSequence,
    long LatestSequence,
    M4ThreadEvent[] HostEvents,
    M4CursorReplayRequest Request,
    M4ReadPosition? ReadPosition = null);

public sealed record M4CursorExpectation(
    M4ReplayStatus Status,
    bool GapDetected,
    bool ResyncRequested,
    bool PreserveLocalDraft,
    int FreshEventsAppliedCount,
    long[] ExpectedFreshSequences,
    long ExpectedNextCursor,
    long? ExpectedUnchangedReadPosition = null,
    string? DenialReasonCode = null);

#endregion

#region Area 4: Command Idempotency

public sealed record M4CommandEnvelope(
    string ContractVersion,
    string CommandId,
    M4ThreadKey ThreadKey,
    M4ActorContext Actor,
    M4CommandKind Kind,
    DateTimeOffset IssuedAt,
    string? ExpectedCompletionId = null,
    string? ExpectedDecisionId = null,
    long? ExpectedSequence = null,
    JsonElement? Payload = null);

public sealed record M4CommandReceipt(
    string CommandId,
    string ReceiptId,
    M4ThreadKey ThreadKey,
    M4CommandOutcome Outcome,
    bool Deduplicated,
    bool EffectApplied,
    string OriginalCommandId,
    DateTimeOffset AppliedAt,
    M4ThreadGroup? ResultingGroup = null,
    long? ResultingCursor = null,
    string? ReasonCode = null,
    string? ReasonDetail = null);

public sealed record M4IdempotencyScenarioInput(
    string HostOwnerAccountId,
    M4ThreadGroup CurrentGroup,
    long CurrentCursor,
    M4CommandReceipt[] SettledReceipts,
    M4CommandEnvelope IncomingCommand,
    string NextGeneratedReceiptId,
    string? CurrentPendingDecisionId = null,
    string? CurrentLatestCompletionId = null);

public sealed record M4IdempotencyExpectation(
    M4CommandOutcome Outcome,
    string ExpectedReceiptId,
    bool Deduplicated,
    bool EffectApplied,
    M4ThreadGroup ResultingGroup,
    long ResultingCursor,
    string? ReasonCode = null);

#endregion

#region Area 5: Review / Read / Undo

public sealed record M4CompletionRecord(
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
    long EventSequence);

public sealed record M4SettlementRecord(
    string SettlementId,
    string ReviewedCompletionId,
    string SettledByAccountId,
    string SettledByClientId,
    DateTimeOffset SettledAt,
    bool Undoable,
    DateTimeOffset? UndoExpiresAt = null,
    DateTimeOffset? UndoneAt = null);

public sealed record M4ThreadReviewState(
    M4ThreadKey ThreadKey,
    string HostOwnerAccountId,
    bool ActiveWorkRunning,
    string[] PendingApprovalIds,
    string[] PendingQuestionIds,
    string[] PendingRecoveryDecisionIds,
    M4CompletionRecord[] RecordedCompletions,
    long CurrentCursor,
    M4CommandReceipt[] SettledReceipts,
    string? LatestRootCompletionId = null,
    string? ReviewedCompletionId = null,
    M4SettlementRecord? ActiveSettlement = null,
    M4ReadPosition? ReadPosition = null);

public sealed record M4ThreadReviewProjection(
    M4ThreadKey ThreadKey,
    M4ThreadGroup Group,
    M4AttentionReason? AttentionReason,
    bool ActiveWorkRunning,
    bool PendingReview,
    int PendingReviewCount,
    string? LatestRootCompletionId,
    string? ReviewedCompletionId,
    M4SettlementRecord? ActiveSettlement,
    M4ReadPosition? ReadPosition);

public sealed record M4ReviewActionStep(
    string StepId,
    string ActionType,
    M4ActorContext Actor,
    string CommandId,
    DateTimeOffset Timestamp,
    M4CompletionRecord? Completion = null,
    long? NewReadSequence = null,
    string? TargetCompletionId = null,
    string? TargetSettlementId = null,
    string? FollowUpPrompt = null,
    string? GeneratedReceiptId = null,
    string? GeneratedSettlementId = null);

public sealed record M4ReviewStepExpectation(
    string StepId,
    M4CommandOutcome Outcome,
    bool Deduplicated,
    bool EffectApplied,
    M4ThreadGroup ResultingGroup,
    M4AttentionReason? ResultingAttentionReason,
    bool ResultingPendingReview,
    int ResultingPendingReviewCount,
    string? ResultingReviewedCompletionId,
    bool RestartsNativeWork,
    string? ExpectedReceiptId = null,
    string? ReasonCode = null);

public sealed record M4ReviewScenarioInput(
    M4ThreadReviewState InitialState,
    M4ReviewActionStep[] Steps);

public sealed record M4ReviewExpectation(
    M4ReviewStepExpectation[] StepExpectations);

#endregion

#region Area 6: Notification Actions

public sealed record M4NotificationPreferences(
    bool QuestionsEnabled,
    bool ApprovalsEnabled,
    bool CompletedWorkEnabled,
    bool GenericLockScreenPreview);

public sealed record M4NotificationPayload(
    string NotificationId,
    string DedupeKey,
    M4NotificationCategory Category,
    M4ThreadKey ThreadKey,
    string AccountId,
    long EventSequence,
    string LockScreenTitle,
    string LockScreenBody,
    string UnlockedTitle,
    string UnlockedBody,
    bool ContainsProjectDetailsInLockScreen,
    string DeepLinkUri,
    DateTimeOffset IssuedAt,
    string? TargetCompletionId = null,
    string? TargetDecisionId = null);

public sealed record M4NotificationDispatchContext(
    string HostOwnerAccountId,
    M4ActorContext RecipientActor,
    M4NotificationPreferences Preferences,
    string[] DeliveredDedupeKeys,
    M4ThreadGroup CurrentThreadGroup,
    string[] CurrentPendingDecisionIds,
    long CurrentThreadSequence,
    string? CurrentLatestCompletionId = null,
    string? CurrentReviewedCompletionId = null,
    bool IsTapResolution = false);

public sealed record M4NotificationResolution(
    M4NotificationAction Action,
    M4ThreadKey? ResolvedThreadKey,
    M4ThreadGroup? ResolvedGroup,
    long? ResolvedSequence,
    bool LockScreenPrivacyPreserved,
    bool PreservesUnreadAnchor,
    bool CreatesDuplicateAction,
    bool RequiresAuthCheck,
    string? SuppressReason = null);

public sealed record M4NotificationCase(
    string CaseId,
    M4NotificationDispatchContext Context,
    M4NotificationPayload Payload);

public sealed record M4NotificationCaseExpectation(
    string CaseId,
    M4NotificationResolution Resolution);

public sealed record M4NotificationsScenarioInput(
    M4NotificationCase[] Cases);

public sealed record M4NotificationsExpectation(
    M4NotificationCaseExpectation[] CaseExpectations);

#endregion

#region Canonical JSON Serialization and Hashing

/// <summary>Shared strict System.Text.Json configuration for M4 contracts.</summary>
public static class M4ContractJson
{
    public static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false));
        return options;
    }

    public static T Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, Options)
        ?? throw new InvalidDataException($"Failed to deserialize {typeof(T).Name} from JSON.");

    public static string Serialize<T>(T value) =>
        JsonSerializer.Serialize(value, Options);
}

/// <summary>
/// Deterministic key-sorted UTF-8 JSON canonicalizer (pure, no I/O).
/// Produces byte-identical JSON across platforms for hashing and signature verification.
/// </summary>
public static class M4CanonicalJson
{
    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Serialize<T>(T value)
    {
        var node = JsonSerializer.SerializeToNode(value, M4ContractJson.Options);
        return WriteCanonicalNode(node);
    }

    public static string Canonicalize(string json)
    {
        var node = JsonNode.Parse(json);
        return WriteCanonicalNode(node);
    }

    public static string ComputeCanonicalJsonSha256(string json)
    {
        var canonical = Canonicalize(json);
        return M4ContractHashing.ComputeSha256Hex(Encoding.UTF8.GetBytes(canonical));
    }

    private static string WriteCanonicalNode(JsonNode? node)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            WriteNodeSorted(writer, node);
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void WriteNodeSorted(Utf8JsonWriter writer, JsonNode? node)
    {
        switch (node)
        {
            case null:
                writer.WriteNullValue();
                break;
            case JsonObject obj:
                writer.WriteStartObject();
                foreach (var property in obj.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Key);
                    WriteNodeSorted(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonArray array:
                writer.WriteStartArray();
                foreach (var item in array)
                {
                    WriteNodeSorted(writer, item);
                }
                writer.WriteEndArray();
                break;
            default:
                node.WriteTo(writer, M4ContractJson.Options);
                break;
        }
    }
}

/// <summary>
/// OS-independent canonical SHA-256 helpers (UTF-8 without BOM, LF line endings).
/// Guarantees identical digests regardless of Git core.autocrlf checkout behavior.
/// </summary>
public static class M4ContractHashing
{
    public static byte[] NormalizeUtf8Lf(ReadOnlySpan<byte> rawBytes)
    {
        if (rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF)
        {
            rawBytes = rawBytes[3..];
        }

        var normalized = new List<byte>(rawBytes.Length);
        for (var i = 0; i < rawBytes.Length; i++)
        {
            if (rawBytes[i] == (byte)'\r' && i + 1 < rawBytes.Length && rawBytes[i + 1] == (byte)'\n')
            {
                continue;
            }
            normalized.Add(rawBytes[i]);
        }

        return normalized.ToArray();
    }

    public static string ComputeCanonicalFileSha256(ReadOnlySpan<byte> rawBytes) =>
        ComputeSha256Hex(NormalizeUtf8Lf(rawBytes));

    public static string ComputeCanonicalTextSha256(string text)
    {
        var lfText = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        return ComputeSha256Hex(Encoding.UTF8.GetBytes(lfText));
    }

    public static string ComputeSha256Hex(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(bytes));
}

#endregion

#region Pure Reference Contract Evaluators (No I/O)

/// <summary>
/// Pure, deterministic reference evaluators implementing M4/1 contract invariants.
/// Consumers (B1, H1, R1, P1, D1-D5, C1, N1, U1) can compare their runtime behavior against these rules.
/// </summary>
public static class M4ContractRules
{
    public static M4IdentifiersExpectation EvaluateIdentifiers(M4IdentifiersScenarioInput input)
    {
        var hostsAfterRename = input.Hosts.Select(host =>
        {
            if (input.RenameEvent is { } rename && host.EnvironmentId == rename.EnvironmentId)
            {
                return host with { FriendlyName = rename.NewFriendlyName };
            }
            return host;
        }).ToArray();

        var nameCounts = hostsAfterRename
            .GroupBy(h => h.FriendlyName, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        var expectedLabels = hostsAfterRename.Select(host =>
        {
            var needsSuffix = nameCounts[host.FriendlyName] > 1;
            if (!needsSuffix)
            {
                return host.FriendlyName;
            }
            var suffix = string.IsNullOrWhiteSpace(host.Disambiguator)
                ? host.EnvironmentId[^Math.Min(4, host.EnvironmentId.Length)..]
                : host.Disambiguator;
            return $"{host.FriendlyName} ({suffix})";
        }).ToArray();

        var distinctThreadKeys = input.Threads.Select(t => t.ThreadKey).Distinct().Count() == input.Threads.Length;
        var targetThread = input.Threads.SingleOrDefault(t => t.ThreadKey == input.TargetThreadKey);
        var targetHost = targetThread != null
            ? input.Hosts.SingleOrDefault(h => h.EnvironmentId == targetThread.ThreadKey.EnvironmentId)
            : null;

        if (targetThread == null || targetHost == null)
        {
            return new M4IdentifiersExpectation(
                AccessAllowed: false,
                DenialReasonCode: "thread_not_found",
                ExpectedDisplayLabels: expectedLabels,
                ThreadKeysDistinct: distinctThreadKeys,
                RenamePreservesIds: true,
                LegacyArchiveIsReadOnly: false);
        }

        if (input.RequestingActor.ViewerRevoked)
        {
            return new M4IdentifiersExpectation(
                AccessAllowed: false,
                DenialReasonCode: "viewer_revoked",
                ExpectedDisplayLabels: expectedLabels,
                ThreadKeysDistinct: distinctThreadKeys,
                RenamePreservesIds: true,
                LegacyArchiveIsReadOnly: targetThread.LegacyReadOnly);
        }

        if (!string.Equals(input.RequestingActor.AccountId, targetHost.OwnerAccountId, StringComparison.Ordinal) ||
            !string.Equals(input.RequestingActor.AccountId, targetThread.OwnerAccountId, StringComparison.Ordinal))
        {
            return new M4IdentifiersExpectation(
                AccessAllowed: false,
                DenialReasonCode: "account_mismatch",
                ExpectedDisplayLabels: expectedLabels,
                ThreadKeysDistinct: distinctThreadKeys,
                RenamePreservesIds: true,
                LegacyArchiveIsReadOnly: targetThread.LegacyReadOnly);
        }

        // Rename modifies host label only; environmentId, localThreadId, and native IDs never change.
        var renamePreservesIds = input.RenameEvent == null ||
            (hostsAfterRename.Any(h => h.EnvironmentId == targetThread.ThreadKey.EnvironmentId) &&
             targetThread.ThreadKey == input.TargetThreadKey);

        return new M4IdentifiersExpectation(
            AccessAllowed: true,
            DenialReasonCode: null,
            ExpectedDisplayLabels: expectedLabels,
            ThreadKeysDistinct: distinctThreadKeys,
            RenamePreservesIds: renamePreservesIds,
            LegacyArchiveIsReadOnly: targetThread.LegacyReadOnly,
            ResolvedThreadKey: targetThread.ThreadKey,
            ResolvedNativeSessionId: targetThread.ActiveSegment.NativeSessionId,
            ResolvedNativeTurnId: targetThread.ActiveSegment.NativeTurnId);
    }

    public static M4CapabilitiesExpectation EvaluateCapabilities(M4CapabilitiesScenarioInput input)
    {
        var req = input.SelectionRequest;
        var allUnavailableHaveReason = input.Instances.All(inst =>
            inst.Capabilities.All(c => c.Status == M4CapabilityStatus.Available || !string.IsNullOrWhiteSpace(c.Reason)) &&
            inst.Models.All(m => m.Availability == M4CapabilityStatus.Available || !string.IsNullOrWhiteSpace(m.UnavailableReason)));

        var singleModelStillDisplayed = input.Instances
            .Where(i => i.Models.Length == 1)
            .All(i => !string.IsNullOrWhiteSpace(i.Models[0].ModelId) && !string.IsNullOrWhiteSpace(i.Models[0].DisplayName));

        if (req.Actor.ViewerRevoked)
        {
            return new M4CapabilitiesExpectation(
                SelectionAccepted: false,
                RejectionReasonCode: "viewer_revoked",
                SilentSubstitutionAllowed: false,
                DraftPreserved: true,
                InFlightRecipientUnchanged: true,
                SingleModelStillDisplayed: singleModelStillDisplayed,
                AllUnavailableEntriesHaveReason: allUnavailableHaveReason);
        }

        if (!string.Equals(req.Actor.AccountId, input.HostOwnerAccountId, StringComparison.Ordinal))
        {
            return new M4CapabilitiesExpectation(
                SelectionAccepted: false,
                RejectionReasonCode: "account_mismatch",
                SilentSubstitutionAllowed: false,
                DraftPreserved: true,
                InFlightRecipientUnchanged: true,
                SingleModelStillDisplayed: singleModelStillDisplayed,
                AllUnavailableEntriesHaveReason: allUnavailableHaveReason);
        }

        var instance = input.Instances.SingleOrDefault(i => i.HarnessInstanceId == req.TargetHarnessInstanceId);
        if (instance == null)
        {
            return new M4CapabilitiesExpectation(
                SelectionAccepted: false,
                RejectionReasonCode: "instance_not_found",
                SilentSubstitutionAllowed: false,
                DraftPreserved: true,
                InFlightRecipientUnchanged: true,
                SingleModelStillDisplayed: singleModelStillDisplayed,
                AllUnavailableEntriesHaveReason: allUnavailableHaveReason);
        }

        if (instance.BridgeStatus == M4BridgeStatus.Stopped)
        {
            return new M4CapabilitiesExpectation(
                SelectionAccepted: false,
                RejectionReasonCode: "bridge_stopped",
                SilentSubstitutionAllowed: false,
                DraftPreserved: true,
                InFlightRecipientUnchanged: true,
                SingleModelStillDisplayed: singleModelStillDisplayed,
                AllUnavailableEntriesHaveReason: allUnavailableHaveReason);
        }

        if (req.UserCancelledSwitch)
        {
            return new M4CapabilitiesExpectation(
                SelectionAccepted: false,
                RejectionReasonCode: "switch_cancelled",
                SilentSubstitutionAllowed: false,
                DraftPreserved: true,
                InFlightRecipientUnchanged: true,
                SingleModelStillDisplayed: singleModelStillDisplayed,
                AllUnavailableEntriesHaveReason: allUnavailableHaveReason);
        }

        var cap = instance.Capabilities.SingleOrDefault(c => c.Capability == req.RequiredCapability);
        if (cap == null || cap.Status == M4CapabilityStatus.Unavailable)
        {
            return new M4CapabilitiesExpectation(
                SelectionAccepted: false,
                RejectionReasonCode: cap?.Reason ?? "capability_unavailable",
                SilentSubstitutionAllowed: false,
                DraftPreserved: true,
                InFlightRecipientUnchanged: true,
                SingleModelStillDisplayed: singleModelStillDisplayed,
                AllUnavailableEntriesHaveReason: allUnavailableHaveReason);
        }

        var model = instance.Models.SingleOrDefault(m => m.ModelId == req.TargetModelId);
        if (model == null || model.Availability == M4CapabilityStatus.Unavailable)
        {
            return new M4CapabilitiesExpectation(
                SelectionAccepted: false,
                RejectionReasonCode: model?.UnavailableReason ?? "model_unavailable",
                SilentSubstitutionAllowed: false,
                DraftPreserved: true,
                InFlightRecipientUnchanged: true,
                SingleModelStillDisplayed: singleModelStillDisplayed,
                AllUnavailableEntriesHaveReason: allUnavailableHaveReason);
        }

        M4HandoffPreview? handoff = model.RequiresFreshSession
            ? new M4HandoffPreview(
                Required: true,
                TargetHarnessInstanceId: instance.HarnessInstanceId,
                TargetModelId: model.ModelId,
                ContextSummary: $"Continue thread {req.ThreadKey.ToCompositeKey()} on {instance.DisplayName} / {model.DisplayName} with transferred context.",
                PreservesLocalThreadHistory: true)
            : null;

        return new M4CapabilitiesExpectation(
            SelectionAccepted: true,
            RejectionReasonCode: null,
            SilentSubstitutionAllowed: false,
            DraftPreserved: true,
            InFlightRecipientUnchanged: true,
            SingleModelStillDisplayed: singleModelStillDisplayed,
            AllUnavailableEntriesHaveReason: allUnavailableHaveReason,
            HandoffPreview: handoff);
    }

    public static M4CursorReplayResponse EvaluateCursorReplay(M4CursorScenarioInput input)
    {
        var req = input.Request;
        if (req.Actor.ViewerRevoked)
        {
            return new M4CursorReplayResponse(
                ThreadKey: req.ThreadKey,
                Status: M4ReplayStatus.Denied,
                EarliestAvailableSequence: input.EarliestAvailableSequence,
                LatestSequence: input.LatestSequence,
                NextCursor: req.ClientLastSequence,
                GapDetected: false,
                HasMore: false,
                ReconcileStatus: M4ReconcileStatus.None,
                Events: [],
                DenialReasonCode: "viewer_revoked");
        }

        if (!string.Equals(req.Actor.AccountId, input.HostOwnerAccountId, StringComparison.Ordinal))
        {
            return new M4CursorReplayResponse(
                ThreadKey: req.ThreadKey,
                Status: M4ReplayStatus.Denied,
                EarliestAvailableSequence: input.EarliestAvailableSequence,
                LatestSequence: input.LatestSequence,
                NextCursor: req.ClientLastSequence,
                GapDetected: false,
                HasMore: false,
                ReconcileStatus: M4ReconcileStatus.None,
                Events: [],
                DenialReasonCode: "account_mismatch");
        }

        // Gap detection: client's next expected sequence (ClientLastSequence + 1) is older than earliest retained event.
        if (input.EarliestAvailableSequence > 1 && req.ClientLastSequence + 1 < input.EarliestAvailableSequence)
        {
            return new M4CursorReplayResponse(
                ThreadKey: req.ThreadKey,
                Status: M4ReplayStatus.GapDetected,
                EarliestAvailableSequence: input.EarliestAvailableSequence,
                LatestSequence: input.LatestSequence,
                NextCursor: req.ClientLastSequence,
                GapDetected: true,
                HasMore: true,
                ReconcileStatus: M4ReconcileStatus.ResyncRequired,
                Events: [],
                ResyncRequest: new M4ResyncRequest(
                    ThreadKey: req.ThreadKey,
                    Reason: "cursor_behind_earliest_available",
                    ClientLastSequence: req.ClientLastSequence,
                    RequestedSnapshotFromSequence: input.EarliestAvailableSequence,
                    PreserveLocalDraft: req.HasUnsentLocalDraft));
        }

        // Filter strictly to matching (environmentId, localThreadId) and strictly after ClientLastSequence, deduplicating already applied sequences.
        var applied = new HashSet<long>(req.ClientAppliedSequences ?? []);
        var threadEvents = input.HostEvents
            .Where(e => e.ThreadKey == req.ThreadKey)
            .OrderBy(e => e.Sequence)
            .ToArray();

        var fresh = new List<M4ThreadEvent>();
        var expectedNext = req.ClientLastSequence + 1;
        foreach (var ev in threadEvents)
        {
            if (ev.Sequence <= req.ClientLastSequence || applied.Contains(ev.Sequence))
            {
                continue;
            }
            if (ev.Sequence > expectedNext)
            {
                // Sequence discontinuity in retained stream -> gap detected!
                return new M4CursorReplayResponse(
                    ThreadKey: req.ThreadKey,
                    Status: M4ReplayStatus.GapDetected,
                    EarliestAvailableSequence: input.EarliestAvailableSequence,
                    LatestSequence: input.LatestSequence,
                    NextCursor: req.ClientLastSequence,
                    GapDetected: true,
                    HasMore: true,
                    ReconcileStatus: M4ReconcileStatus.ResyncRequired,
                    Events: [],
                    ResyncRequest: new M4ResyncRequest(
                        ThreadKey: req.ThreadKey,
                        Reason: "sequence_discontinuity",
                        ClientLastSequence: req.ClientLastSequence,
                        RequestedSnapshotFromSequence: ev.Sequence,
                        PreserveLocalDraft: req.HasUnsentLocalDraft));
            }
            fresh.Add(ev);
            expectedNext = ev.Sequence + 1;
            if (fresh.Count >= req.MaxEvents)
            {
                break;
            }
        }

        var nextCursor = fresh.Count > 0 ? fresh[^1].Sequence : req.ClientLastSequence;
        var hasMore = nextCursor < input.LatestSequence;
        var status = fresh.Count == 0 ? M4ReplayStatus.UpToDate : M4ReplayStatus.Ok;

        return new M4CursorReplayResponse(
            ThreadKey: req.ThreadKey,
            Status: status,
            EarliestAvailableSequence: input.EarliestAvailableSequence,
            LatestSequence: input.LatestSequence,
            NextCursor: nextCursor,
            GapDetected: false,
            HasMore: hasMore,
            ReconcileStatus: M4ReconcileStatus.None,
            Events: fresh.ToArray());
    }

    public static M4CommandReceipt EvaluateCommandIdempotency(M4IdempotencyScenarioInput input)
    {
        var cmd = input.IncomingCommand;

        if (cmd.Actor.ViewerRevoked)
        {
            return new M4CommandReceipt(
                CommandId: cmd.CommandId,
                ReceiptId: input.NextGeneratedReceiptId,
                ThreadKey: cmd.ThreadKey,
                Outcome: M4CommandOutcome.RejectedDenied,
                Deduplicated: false,
                EffectApplied: false,
                OriginalCommandId: cmd.CommandId,
                AppliedAt: cmd.IssuedAt,
                ResultingGroup: input.CurrentGroup,
                ResultingCursor: input.CurrentCursor,
                ReasonCode: "viewer_revoked",
                ReasonDetail: "Viewer access has been revoked.");
        }

        if (!string.Equals(cmd.Actor.AccountId, input.HostOwnerAccountId, StringComparison.Ordinal))
        {
            return new M4CommandReceipt(
                CommandId: cmd.CommandId,
                ReceiptId: input.NextGeneratedReceiptId,
                ThreadKey: cmd.ThreadKey,
                Outcome: M4CommandOutcome.RejectedDenied,
                Deduplicated: false,
                EffectApplied: false,
                OriginalCommandId: cmd.CommandId,
                AppliedAt: cmd.IssuedAt,
                ResultingGroup: input.CurrentGroup,
                ResultingCursor: input.CurrentCursor,
                ReasonCode: "account_mismatch",
                ReasonDetail: "Caller account does not own this environment.");
        }

        // Exact commandId deduplication: replay the exact original receipt with zero second effect.
        var existing = input.SettledReceipts.FirstOrDefault(r =>
            string.Equals(r.CommandId, cmd.CommandId, StringComparison.Ordinal) &&
            r.ThreadKey == cmd.ThreadKey);
        if (existing != null)
        {
            return existing with
            {
                Outcome = M4CommandOutcome.Replayed,
                Deduplicated = true,
                EffectApplied = false
            };
        }

        // Fence checks for concurrent racing commands with distinct commandIds.
        if (cmd.ExpectedDecisionId != null &&
            !string.Equals(cmd.ExpectedDecisionId, input.CurrentPendingDecisionId, StringComparison.Ordinal))
        {
            return new M4CommandReceipt(
                CommandId: cmd.CommandId,
                ReceiptId: input.NextGeneratedReceiptId,
                ThreadKey: cmd.ThreadKey,
                Outcome: M4CommandOutcome.RejectedStale,
                Deduplicated: false,
                EffectApplied: false,
                OriginalCommandId: cmd.CommandId,
                AppliedAt: cmd.IssuedAt,
                ResultingGroup: input.CurrentGroup,
                ResultingCursor: input.CurrentCursor,
                ReasonCode: "stale_fence",
                ReasonDetail: "Expected pending decision is no longer active.");
        }

        if (cmd.ExpectedCompletionId != null &&
            !string.Equals(cmd.ExpectedCompletionId, input.CurrentLatestCompletionId, StringComparison.Ordinal))
        {
            return new M4CommandReceipt(
                CommandId: cmd.CommandId,
                ReceiptId: input.NextGeneratedReceiptId,
                ThreadKey: cmd.ThreadKey,
                Outcome: M4CommandOutcome.RejectedStale,
                Deduplicated: false,
                EffectApplied: false,
                OriginalCommandId: cmd.CommandId,
                AppliedAt: cmd.IssuedAt,
                ResultingGroup: input.CurrentGroup,
                ResultingCursor: input.CurrentCursor,
                ReasonCode: "stale_completion_id",
                ReasonDetail: "Expected completion ID does not match latest root completion.");
        }

        var nextGroup = cmd.Kind switch
        {
            M4CommandKind.SubmitTurn or M4CommandKind.RequestChanges or M4CommandKind.ApproveDecision => M4ThreadGroup.Working,
            M4CommandKind.MarkReviewedAndSettle => M4ThreadGroup.Settled,
            M4CommandKind.DenyDecision or M4CommandKind.UndoSettlement => M4ThreadGroup.NeedsAttention,
            _ => input.CurrentGroup
        };

        return new M4CommandReceipt(
            CommandId: cmd.CommandId,
            ReceiptId: input.NextGeneratedReceiptId,
            ThreadKey: cmd.ThreadKey,
            Outcome: M4CommandOutcome.Applied,
            Deduplicated: false,
            EffectApplied: true,
            OriginalCommandId: cmd.CommandId,
            AppliedAt: cmd.IssuedAt,
            ResultingGroup: nextGroup,
            ResultingCursor: input.CurrentCursor + 1);
    }

    public static M4ThreadReviewProjection ProjectReviewState(M4ThreadReviewState state)
    {
        var hasPendingReview = !string.IsNullOrWhiteSpace(state.LatestRootCompletionId) &&
            !string.Equals(state.ReviewedCompletionId, state.LatestRootCompletionId, StringComparison.Ordinal);
        var pendingReviewCount = hasPendingReview ? 1 : 0;

        // Priority order:
        // 1. Outstanding user decision (approval > question > recovery) -> NeedsAttention
        // 2. Unreviewed root completion -> NeedsAttention (ReadyForReview)
        // 3. Active work running -> Working
        // 4. Otherwise -> Settled
        if (state.PendingApprovalIds.Length > 0)
        {
            return new M4ThreadReviewProjection(
                state.ThreadKey, M4ThreadGroup.NeedsAttention, M4AttentionReason.ApprovalNeeded,
                state.ActiveWorkRunning, hasPendingReview, pendingReviewCount,
                state.LatestRootCompletionId, state.ReviewedCompletionId, state.ActiveSettlement, state.ReadPosition);
        }

        if (state.PendingQuestionIds.Length > 0)
        {
            return new M4ThreadReviewProjection(
                state.ThreadKey, M4ThreadGroup.NeedsAttention, M4AttentionReason.Question,
                state.ActiveWorkRunning, hasPendingReview, pendingReviewCount,
                state.LatestRootCompletionId, state.ReviewedCompletionId, state.ActiveSettlement, state.ReadPosition);
        }

        if (state.PendingRecoveryDecisionIds.Length > 0)
        {
            return new M4ThreadReviewProjection(
                state.ThreadKey, M4ThreadGroup.NeedsAttention, M4AttentionReason.RecoveryDecision,
                state.ActiveWorkRunning, hasPendingReview, pendingReviewCount,
                state.LatestRootCompletionId, state.ReviewedCompletionId, state.ActiveSettlement, state.ReadPosition);
        }

        if (hasPendingReview)
        {
            return new M4ThreadReviewProjection(
                state.ThreadKey, M4ThreadGroup.NeedsAttention, M4AttentionReason.ReadyForReview,
                state.ActiveWorkRunning, true, 1,
                state.LatestRootCompletionId, state.ReviewedCompletionId, state.ActiveSettlement, state.ReadPosition);
        }

        if (state.ActiveWorkRunning)
        {
            return new M4ThreadReviewProjection(
                state.ThreadKey, M4ThreadGroup.Working, null,
                true, false, 0,
                state.LatestRootCompletionId, state.ReviewedCompletionId, state.ActiveSettlement, state.ReadPosition);
        }

        return new M4ThreadReviewProjection(
            state.ThreadKey, M4ThreadGroup.Settled, null,
            false, false, 0,
            state.LatestRootCompletionId, state.ReviewedCompletionId, state.ActiveSettlement, state.ReadPosition);
    }

    public static M4ReviewStepExpectation[] EvaluateReviewSteps(M4ReviewScenarioInput input)
    {
        var state = input.InitialState;
        var receipts = new List<M4CommandReceipt>(state.SettledReceipts);
        var completions = new List<M4CompletionRecord>(state.RecordedCompletions);
        var results = new List<M4ReviewStepExpectation>(input.Steps.Length);

        foreach (var step in input.Steps)
        {
            // Authorization gate first
            if (step.Actor.ViewerRevoked)
            {
                var proj = ProjectReviewState(state);
                results.Add(new M4ReviewStepExpectation(
                    step.StepId, M4CommandOutcome.RejectedDenied, false, false,
                    proj.Group, proj.AttentionReason, proj.PendingReview, proj.PendingReviewCount,
                    proj.ReviewedCompletionId, RestartsNativeWork: false,
                    ExpectedReceiptId: step.GeneratedReceiptId, ReasonCode: "viewer_revoked"));
                continue;
            }

            if (!string.Equals(step.Actor.AccountId, state.HostOwnerAccountId, StringComparison.Ordinal))
            {
                var proj = ProjectReviewState(state);
                results.Add(new M4ReviewStepExpectation(
                    step.StepId, M4CommandOutcome.RejectedDenied, false, false,
                    proj.Group, proj.AttentionReason, proj.PendingReview, proj.PendingReviewCount,
                    proj.ReviewedCompletionId, RestartsNativeWork: false,
                    ExpectedReceiptId: step.GeneratedReceiptId, ReasonCode: "account_mismatch"));
                continue;
            }

            // Command ID deduplication gate
            var priorReceipt = receipts.FirstOrDefault(r =>
                string.Equals(r.CommandId, step.CommandId, StringComparison.Ordinal));
            if (priorReceipt != null)
            {
                var proj = ProjectReviewState(state);
                results.Add(new M4ReviewStepExpectation(
                    step.StepId, M4CommandOutcome.Replayed, Deduplicated: true, EffectApplied: false,
                    proj.Group, proj.AttentionReason, proj.PendingReview, proj.PendingReviewCount,
                    proj.ReviewedCompletionId, RestartsNativeWork: false,
                    ExpectedReceiptId: priorReceipt.ReceiptId, ReasonCode: null));
                continue;
            }

            var receiptId = step.GeneratedReceiptId ?? $"rcpt-{step.StepId}";

            switch (step.ActionType)
            {
                case "record_completion":
                {
                    var completion = step.Completion ?? throw new InvalidDataException("record_completion requires completion payload.");
                    var alreadyRecorded = completions.Any(c => string.Equals(c.CompletionId, completion.CompletionId, StringComparison.Ordinal));
                    if (alreadyRecorded)
                    {
                        var proj = ProjectReviewState(state);
                        var dupReceipt = new M4CommandReceipt(step.CommandId, receiptId, state.ThreadKey,
                            M4CommandOutcome.Replayed, true, false, step.CommandId, step.Timestamp,
                            proj.Group, state.CurrentCursor, "duplicate_completion");
                        receipts.Add(dupReceipt);
                        results.Add(new M4ReviewStepExpectation(
                            step.StepId, M4CommandOutcome.Replayed, true, false,
                            proj.Group, proj.AttentionReason, proj.PendingReview, proj.PendingReviewCount,
                            proj.ReviewedCompletionId, RestartsNativeWork: false,
                            ExpectedReceiptId: receiptId, ReasonCode: "duplicate_completion"));
                        break;
                    }

                    completions.Add(completion);
                    if (completion.IsRootCompletion)
                    {
                        state = state with
                        {
                            ActiveWorkRunning = false,
                            RecordedCompletions = completions.ToArray(),
                            LatestRootCompletionId = completion.CompletionId,
                            CurrentCursor = Math.Max(state.CurrentCursor, completion.EventSequence),
                            SettledReceipts = receipts.ToArray()
                        };
                    }
                    else
                    {
                        // Child completion while parent continues: parent stays Working, does NOT create root review item!
                        state = state with
                        {
                            RecordedCompletions = completions.ToArray(),
                            CurrentCursor = Math.Max(state.CurrentCursor, completion.EventSequence),
                            SettledReceipts = receipts.ToArray()
                        };
                    }

                    var projAfter = ProjectReviewState(state);
                    receipts.Add(new M4CommandReceipt(step.CommandId, receiptId, state.ThreadKey,
                        M4CommandOutcome.Applied, false, true, step.CommandId, step.Timestamp,
                        projAfter.Group, state.CurrentCursor));
                    state = state with { SettledReceipts = receipts.ToArray() };
                    results.Add(new M4ReviewStepExpectation(
                        step.StepId, M4CommandOutcome.Applied, false, true,
                        projAfter.Group, projAfter.AttentionReason, projAfter.PendingReview, projAfter.PendingReviewCount,
                        projAfter.ReviewedCompletionId, RestartsNativeWork: false,
                        ExpectedReceiptId: receiptId));
                    break;
                }

                case "update_read_position":
                {
                    // Reading updates readPosition ONLY and NEVER clears pendingReview or ReviewedCompletionId!
                    var nextReadSeq = step.NewReadSequence ?? state.CurrentCursor;
                    var updatedRead = new M4ReadPosition(
                        step.Actor.AccountId,
                        state.ThreadKey,
                        Math.Max(state.ReadPosition?.LastReadEventSequence ?? 0, nextReadSeq),
                        step.Timestamp,
                        state.ReadPosition?.UnseenAnchorSequence);
                    state = state with { ReadPosition = updatedRead };
                    var projAfter = ProjectReviewState(state);
                    receipts.Add(new M4CommandReceipt(step.CommandId, receiptId, state.ThreadKey,
                        M4CommandOutcome.Applied, false, true, step.CommandId, step.Timestamp,
                        projAfter.Group, state.CurrentCursor));
                    state = state with { SettledReceipts = receipts.ToArray() };
                    results.Add(new M4ReviewStepExpectation(
                        step.StepId, M4CommandOutcome.Applied, false, true,
                        projAfter.Group, projAfter.AttentionReason, projAfter.PendingReview, projAfter.PendingReviewCount,
                        projAfter.ReviewedCompletionId, RestartsNativeWork: false,
                        ExpectedReceiptId: receiptId));
                    break;
                }

                case "mark_reviewed_and_settle":
                {
                    if (string.IsNullOrWhiteSpace(state.LatestRootCompletionId) ||
                        !string.Equals(step.TargetCompletionId, state.LatestRootCompletionId, StringComparison.Ordinal))
                    {
                        var projStale = ProjectReviewState(state);
                        results.Add(new M4ReviewStepExpectation(
                            step.StepId, M4CommandOutcome.RejectedStale, false, false,
                            projStale.Group, projStale.AttentionReason, projStale.PendingReview, projStale.PendingReviewCount,
                            projStale.ReviewedCompletionId, RestartsNativeWork: false,
                            ExpectedReceiptId: receiptId, ReasonCode: "stale_completion_id"));
                        break;
                    }

                    var settlement = new M4SettlementRecord(
                        SettlementId: step.GeneratedSettlementId ?? $"stl-{step.StepId}",
                        ReviewedCompletionId: step.TargetCompletionId!,
                        SettledByAccountId: step.Actor.AccountId,
                        SettledByClientId: step.Actor.ClientId,
                        SettledAt: step.Timestamp,
                        Undoable: true,
                        UndoExpiresAt: step.Timestamp.AddSeconds(15));

                    state = state with
                    {
                        ReviewedCompletionId = step.TargetCompletionId,
                        ActiveSettlement = settlement,
                        CurrentCursor = state.CurrentCursor + 1
                    };
                    var projAfter = ProjectReviewState(state);
                    receipts.Add(new M4CommandReceipt(step.CommandId, receiptId, state.ThreadKey,
                        M4CommandOutcome.Applied, false, true, step.CommandId, step.Timestamp,
                        projAfter.Group, state.CurrentCursor));
                    state = state with { SettledReceipts = receipts.ToArray() };
                    results.Add(new M4ReviewStepExpectation(
                        step.StepId, M4CommandOutcome.Applied, false, true,
                        projAfter.Group, projAfter.AttentionReason, projAfter.PendingReview, projAfter.PendingReviewCount,
                        projAfter.ReviewedCompletionId, RestartsNativeWork: false,
                        ExpectedReceiptId: receiptId));
                    break;
                }

                case "undo_settlement":
                {
                    // Undo must match exact active settlementId + reviewedCompletionId AND cannot mask newer completion or pending decisions.
                    var hasOutstandingDecisions = state.PendingApprovalIds.Length > 0 ||
                        state.PendingQuestionIds.Length > 0 ||
                        state.PendingRecoveryDecisionIds.Length > 0;
                    var matchesActiveSettlement = state.ActiveSettlement != null &&
                        state.ActiveSettlement.UndoneAt == null &&
                        string.Equals(state.ActiveSettlement.SettlementId, step.TargetSettlementId, StringComparison.Ordinal) &&
                        string.Equals(state.ActiveSettlement.ReviewedCompletionId, state.LatestRootCompletionId, StringComparison.Ordinal) &&
                        (step.TargetCompletionId == null || string.Equals(step.TargetCompletionId, state.ActiveSettlement.ReviewedCompletionId, StringComparison.Ordinal));

                    if (!matchesActiveSettlement || state.ActiveWorkRunning || hasOutstandingDecisions)
                    {
                        var projStale = ProjectReviewState(state);
                        var reason = hasOutstandingDecisions
                            ? "newer_decision_present"
                            : state.ActiveWorkRunning
                                ? "newer_work_running"
                                : "stale_settlement_id";
                        results.Add(new M4ReviewStepExpectation(
                            step.StepId, M4CommandOutcome.RejectedStale, false, false,
                            projStale.Group, projStale.AttentionReason, projStale.PendingReview, projStale.PendingReviewCount,
                            projStale.ReviewedCompletionId, RestartsNativeWork: false,
                            ExpectedReceiptId: receiptId, ReasonCode: reason));
                        break;
                    }

                    state = state with
                    {
                        ReviewedCompletionId = null,
                        ActiveSettlement = state.ActiveSettlement! with { Undoable = false, UndoneAt = step.Timestamp },
                        CurrentCursor = state.CurrentCursor + 1
                    };
                    var projAfter = ProjectReviewState(state);
                    receipts.Add(new M4CommandReceipt(step.CommandId, receiptId, state.ThreadKey,
                        M4CommandOutcome.Applied, false, true, step.CommandId, step.Timestamp,
                        projAfter.Group, state.CurrentCursor));
                    state = state with { SettledReceipts = receipts.ToArray() };
                    results.Add(new M4ReviewStepExpectation(
                        step.StepId, M4CommandOutcome.Applied, false, true,
                        projAfter.Group, projAfter.AttentionReason, projAfter.PendingReview, projAfter.PendingReviewCount,
                        projAfter.ReviewedCompletionId, RestartsNativeWork: false,
                        ExpectedReceiptId: receiptId));
                    break;
                }

                case "request_changes":
                {
                    // Reuse the same thread; clear pending review for the old completion only if explicitly moving into new accepted work.
                    state = state with
                    {
                        ActiveWorkRunning = true,
                        ReviewedCompletionId = state.LatestRootCompletionId,
                        CurrentCursor = state.CurrentCursor + 1
                    };
                    var projAfter = ProjectReviewState(state);
                    receipts.Add(new M4CommandReceipt(step.CommandId, receiptId, state.ThreadKey,
                        M4CommandOutcome.Applied, false, true, step.CommandId, step.Timestamp,
                        projAfter.Group, state.CurrentCursor));
                    state = state with { SettledReceipts = receipts.ToArray() };
                    results.Add(new M4ReviewStepExpectation(
                        step.StepId, M4CommandOutcome.Applied, false, true,
                        projAfter.Group, projAfter.AttentionReason, projAfter.PendingReview, projAfter.PendingReviewCount,
                        projAfter.ReviewedCompletionId, RestartsNativeWork: true,
                        ExpectedReceiptId: receiptId));
                    break;
                }

                default:
                    throw new InvalidDataException($"Unsupported review step actionType: {step.ActionType}");
            }
        }

        return results.ToArray();
    }

    public static M4NotificationResolution EvaluateNotification(M4NotificationCase item)
    {
        var ctx = item.Context;
        var payload = item.Payload;

        // Verify lock-screen privacy rule: when GenericLockScreenPreview is enabled, lock screen must NOT contain project details.
        var lockScreenPrivacyPreserved = !ctx.Preferences.GenericLockScreenPreview ||
            !payload.ContainsProjectDetailsInLockScreen;

        // Parse and validate deep-link target matches payload.ThreadKey: customharness://thread/<envId>/<threadId>...
        var parsedDeepLinkKey = TryParseDeepLinkThreadKey(payload.DeepLinkUri);

        // 1. Authorization & revocation checks
        if (ctx.RecipientActor.ViewerRevoked)
        {
            return new M4NotificationResolution(
                Action: ctx.IsTapResolution ? M4NotificationAction.RefuseDenied : M4NotificationAction.SuppressRevoked,
                ResolvedThreadKey: null,
                ResolvedGroup: null,
                ResolvedSequence: null,
                LockScreenPrivacyPreserved: lockScreenPrivacyPreserved,
                PreservesUnreadAnchor: true,
                CreatesDuplicateAction: false,
                RequiresAuthCheck: true,
                SuppressReason: "viewer_revoked");
        }

        if (!string.Equals(ctx.RecipientActor.AccountId, ctx.HostOwnerAccountId, StringComparison.Ordinal) ||
            !string.Equals(ctx.RecipientActor.AccountId, payload.AccountId, StringComparison.Ordinal))
        {
            return new M4NotificationResolution(
                Action: ctx.IsTapResolution ? M4NotificationAction.RefuseDenied : M4NotificationAction.SuppressRevoked,
                ResolvedThreadKey: null,
                ResolvedGroup: null,
                ResolvedSequence: null,
                LockScreenPrivacyPreserved: lockScreenPrivacyPreserved,
                PreservesUnreadAnchor: true,
                CreatesDuplicateAction: false,
                RequiresAuthCheck: true,
                SuppressReason: "account_mismatch");
        }

        // 2. Tap resolution navigates to current authorized thread state (even if stale/settled) without duplicate action or jumping read anchor.
        if (ctx.IsTapResolution)
        {
            var targetKey = parsedDeepLinkKey ?? payload.ThreadKey;
            var isStaleTarget = IsTargetStale(ctx, payload);
            return new M4NotificationResolution(
                Action: M4NotificationAction.OpenThreadCurrentState,
                ResolvedThreadKey: targetKey,
                ResolvedGroup: ctx.CurrentThreadGroup,
                ResolvedSequence: ctx.CurrentThreadSequence,
                LockScreenPrivacyPreserved: lockScreenPrivacyPreserved,
                PreservesUnreadAnchor: true,
                CreatesDuplicateAction: false,
                RequiresAuthCheck: true,
                SuppressReason: isStaleTarget ? "target_already_settled" : null);
        }

        // 3. Independent preference checks for delivery
        var categoryEnabled = payload.Category switch
        {
            M4NotificationCategory.Question => ctx.Preferences.QuestionsEnabled,
            M4NotificationCategory.Approval => ctx.Preferences.ApprovalsEnabled,
            M4NotificationCategory.CompletedWork => ctx.Preferences.CompletedWorkEnabled,
            _ => false
        };
        if (!categoryEnabled)
        {
            return new M4NotificationResolution(
                Action: M4NotificationAction.SuppressDisabled,
                ResolvedThreadKey: payload.ThreadKey,
                ResolvedGroup: ctx.CurrentThreadGroup,
                ResolvedSequence: ctx.CurrentThreadSequence,
                LockScreenPrivacyPreserved: lockScreenPrivacyPreserved,
                PreservesUnreadAnchor: true,
                CreatesDuplicateAction: false,
                RequiresAuthCheck: false,
                SuppressReason: "preference_disabled");
        }

        // 4. Duplicate suppression by dedupeKey
        if (ctx.DeliveredDedupeKeys.Contains(payload.DedupeKey, StringComparer.Ordinal))
        {
            return new M4NotificationResolution(
                Action: M4NotificationAction.SuppressDuplicate,
                ResolvedThreadKey: payload.ThreadKey,
                ResolvedGroup: ctx.CurrentThreadGroup,
                ResolvedSequence: ctx.CurrentThreadSequence,
                LockScreenPrivacyPreserved: lockScreenPrivacyPreserved,
                PreservesUnreadAnchor: true,
                CreatesDuplicateAction: false,
                RequiresAuthCheck: false,
                SuppressReason: "duplicate_dedupe_key");
        }

        // 5. Stale target suppression (e.g., completion already settled on desktop or decision already answered)
        if (IsTargetStale(ctx, payload))
        {
            return new M4NotificationResolution(
                Action: M4NotificationAction.SuppressStale,
                ResolvedThreadKey: payload.ThreadKey,
                ResolvedGroup: ctx.CurrentThreadGroup,
                ResolvedSequence: ctx.CurrentThreadSequence,
                LockScreenPrivacyPreserved: lockScreenPrivacyPreserved,
                PreservesUnreadAnchor: true,
                CreatesDuplicateAction: false,
                RequiresAuthCheck: false,
                SuppressReason: "target_already_settled");
        }

        // 6. Deliver notification with resolved deep-link target
        return new M4NotificationResolution(
            Action: M4NotificationAction.Deliver,
            ResolvedThreadKey: parsedDeepLinkKey ?? payload.ThreadKey,
            ResolvedGroup: ctx.CurrentThreadGroup,
            ResolvedSequence: payload.EventSequence,
            LockScreenPrivacyPreserved: lockScreenPrivacyPreserved,
            PreservesUnreadAnchor: true,
            CreatesDuplicateAction: false,
            RequiresAuthCheck: true,
            SuppressReason: null);
    }

    public static M4ThreadKey? TryParseDeepLinkThreadKey(string deepLinkUri)
    {
        if (!Uri.TryCreate(deepLinkUri, UriKind.Absolute, out var uri))
        {
            return null;
        }
        if (!string.Equals(uri.Scheme, "customharness", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.Host, "thread", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return null;
        }
        return new M4ThreadKey(Uri.UnescapeDataString(segments[0]), Uri.UnescapeDataString(segments[1]));
    }

    private static bool IsTargetStale(M4NotificationDispatchContext ctx, M4NotificationPayload payload)
    {
        if (payload.Category == M4NotificationCategory.CompletedWork && payload.TargetCompletionId != null)
        {
            if (string.Equals(ctx.CurrentReviewedCompletionId, payload.TargetCompletionId, StringComparison.Ordinal))
            {
                return true;
            }
            if (ctx.CurrentLatestCompletionId != null &&
                !string.Equals(ctx.CurrentLatestCompletionId, payload.TargetCompletionId, StringComparison.Ordinal))
            {
                return true;
            }
        }

        if ((payload.Category == M4NotificationCategory.Approval || payload.Category == M4NotificationCategory.Question) &&
            payload.TargetDecisionId != null)
        {
            if (!ctx.CurrentPendingDecisionIds.Contains(payload.TargetDecisionId, StringComparer.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

#endregion
