using Harness.Core.M4.Contracts;
using Harness.Infrastructure.M4.Threads;

namespace Harness.Coordinator.M4.Threads;

/// <summary>Projected sidebar row for one durable thread.</summary>
public sealed record M4SidebarThreadEntry(
    M4ThreadIdentityRecord Identity,
    M4ThreadReviewProjection Projection,
    long CurrentCursor,
    DateTimeOffset UpdatedAt);

/// <summary>Three-section M4 sidebar projection derived strictly in priority order: Needs attention -> Working -> Settled.</summary>
public sealed record M4GroupedSidebarProjection(
    M4SidebarThreadEntry[] NeedsAttention,
    M4SidebarThreadEntry[] Working,
    M4SidebarThreadEntry[] Settled);

/// <summary>Authorized sidebar query result with explicit refusal when viewer is revoked or unauthorized.</summary>
public sealed record M4SidebarQueryResult(
    bool AccessAllowed,
    string? DenialReasonCode,
    M4GroupedSidebarProjection? Sidebar);

/// <summary>
/// Decision for whether upstream T3 `ThreadSettlementService` auto-settlement (PR merge / inactivity)
/// is allowed. Our durable pending-review hold always overrides upstream auto-settlement.
/// </summary>
public sealed record M4UpstreamAutoSettleDecision(
    bool Allowed,
    string? RefusalReasonCode,
    M4ThreadReviewProjection CurrentProjection);

/// <summary>
/// C# mirror of U1's accessible announcement string table
/// (integrations/t3/accessibility/core/strings.ts). C1 (desktop) and N1 (Android) MUST render
/// announcements and row labels through these helpers; they must never compose announcement
/// strings at call sites. Child progress never announces.
/// </summary>
public static class M4AnnouncementStrings
{
    /// <summary>Renders the exact U1 reference string for a thread's projected state.</summary>
    public static string RenderThreadAnnouncement(
        M4ThreadReviewProjection projection,
        string threadTitle,
        string? hostName = null,
        bool preferHostContext = false)
    {
        var title = string.IsNullOrWhiteSpace(threadTitle) ? "A thread" : threadTitle.Trim();
        var withHost = preferHostContext && !string.IsNullOrWhiteSpace(hostName);

        // Child progress (parent still working) announces nothing (references-u1.md section 2).
        if (projection.Group == M4ThreadGroup.Working)
            return $"{title} is working.";

        return (projection.Group, projection.AttentionReason) switch
        {
            (M4ThreadGroup.NeedsAttention, M4AttentionReason.ApprovalNeeded) => $"{title} needs your approval.",
            (M4ThreadGroup.NeedsAttention, M4AttentionReason.Question) => $"{title} asks a question.",
            (M4ThreadGroup.NeedsAttention, M4AttentionReason.RecoveryDecision) => $"{title} needs a decision.",
            (M4ThreadGroup.NeedsAttention, M4AttentionReason.ReadyForReview) => withHost
                ? $"{title} on {hostName} is ready for review."
                : $"{title} is ready for review.",
            (M4ThreadGroup.Settled, _) => $"{title} was settled.",
            _ => $"{title} is working."
        };
    }

    /// <summary>Delivery priority mirroring U1: decisions (3) outrank review results (2) outrank status (1).</summary>
    public static int AnnouncementPriority(M4ThreadReviewProjection projection) =>
        projection.Group == M4ThreadGroup.NeedsAttention && projection.AttentionReason is M4AttentionReason.ApprovalNeeded
            or M4AttentionReason.Question
            or M4AttentionReason.RecoveryDecision
            ? 3
            : projection.Group == M4ThreadGroup.NeedsAttention ? 2 : 1;

    /// <summary>Dedupe key mirroring U1: same kind on the same thread never repeats inside the window.</summary>
    public static string DedupeKeyFor(M4ThreadReviewProjection projection, string threadTitle)
    {
        var title = string.IsNullOrWhiteSpace(threadTitle) ? "A thread" : threadTitle.Trim();
        var kind = (projection.Group, projection.AttentionReason) switch
        {
            (M4ThreadGroup.NeedsAttention, M4AttentionReason.ApprovalNeeded) => "approval_needed",
            (M4ThreadGroup.NeedsAttention, M4AttentionReason.Question) => "question",
            (M4ThreadGroup.NeedsAttention, M4AttentionReason.RecoveryDecision) => "recovery_decision",
            (M4ThreadGroup.NeedsAttention, _) => "ready_for_review",
            (M4ThreadGroup.Settled, _) => "settled",
            _ => "working"
        };
        return $"{kind}:{title}";
    }

    /// <summary>references-u1.md section 6: a thread row announces as ONE element.</summary>
    public static string RenderThreadRowLabel(string title, string reason, string host, string section) =>
        string.Join(", ", new[] { title, reason, host, section }.Select(part => part.Trim()).Where(part => part.Length > 0));
}

/// <summary>
/// Pure host-side review projector and pending-review hold enforcer.
/// Implements MILESTONE-4.md "When a thread moves" priority rules and A0's upstream auto-settle hold.
/// </summary>
public static class M4ReviewProjector
{
    public static M4ThreadReviewProjection Project(M4StoredThread thread, string? accountId = null) =>
        M4ContractRules.ProjectReviewState(thread.ToReviewState(accountId));

    public static M4GroupedSidebarProjection GroupForSidebar(
        IEnumerable<M4StoredThread> threads,
        string? accountId = null)
    {
        var needsAttention = new List<M4SidebarThreadEntry>();
        var working = new List<M4SidebarThreadEntry>();
        var settled = new List<M4SidebarThreadEntry>();

        foreach (var thread in threads)
        {
            var projection = Project(thread, accountId);
            var entry = new M4SidebarThreadEntry(thread.Identity, projection, thread.CurrentCursor, thread.UpdatedAt);
            switch (projection.Group)
            {
                case M4ThreadGroup.NeedsAttention:
                    needsAttention.Add(entry);
                    break;
                case M4ThreadGroup.Working:
                    working.Add(entry);
                    break;
                case M4ThreadGroup.Settled:
                    settled.Add(entry);
                    break;
            }
        }

        needsAttention.Sort((a, b) =>
        {
            var prioCompare = AttentionPriority(a.Projection.AttentionReason)
                .CompareTo(AttentionPriority(b.Projection.AttentionReason));
            if (prioCompare != 0) return prioCompare;
            var timeCompare = b.UpdatedAt.CompareTo(a.UpdatedAt);
            return timeCompare != 0
                ? timeCompare
                : string.CompareOrdinal(a.Identity.ThreadKey.ToCompositeKey(), b.Identity.ThreadKey.ToCompositeKey());
        });

        working.Sort((a, b) =>
        {
            var timeCompare = b.UpdatedAt.CompareTo(a.UpdatedAt);
            return timeCompare != 0
                ? timeCompare
                : string.CompareOrdinal(a.Identity.ThreadKey.ToCompositeKey(), b.Identity.ThreadKey.ToCompositeKey());
        });

        settled.Sort((a, b) =>
        {
            var timeCompare = b.UpdatedAt.CompareTo(a.UpdatedAt);
            return timeCompare != 0
                ? timeCompare
                : string.CompareOrdinal(a.Identity.ThreadKey.ToCompositeKey(), b.Identity.ThreadKey.ToCompositeKey());
        });

        return new M4GroupedSidebarProjection(
            NeedsAttention: needsAttention.ToArray(),
            Working: working.ToArray(),
            Settled: settled.ToArray());
    }

    /// <summary>
    /// Enforces our host-side pending-review hold on top of upstream T3 `ThreadSettlementService`.
    /// Reading, elapsed time, reconnect, PR merge, or inactivity signals can never auto-settle a
    /// thread that has an unreviewed root completion, an outstanding decision, or active work.
    /// </summary>
    public static M4UpstreamAutoSettleDecision EvaluateUpstreamAutoSettle(M4StoredThread thread)
    {
        var projection = Project(thread);
        if (thread.PendingApprovalIds.Length > 0 ||
            thread.PendingQuestionIds.Length > 0 ||
            thread.PendingRecoveryDecisionIds.Length > 0)
        {
            return new M4UpstreamAutoSettleDecision(false, "pending_decision_hold", projection);
        }

        if (projection.PendingReview)
        {
            return new M4UpstreamAutoSettleDecision(false, "pending_review_hold", projection);
        }

        if (thread.ActiveWorkRunning)
        {
            return new M4UpstreamAutoSettleDecision(false, "active_work_running", projection);
        }

        return new M4UpstreamAutoSettleDecision(true, null, projection);
    }

    private static int AttentionPriority(M4AttentionReason? reason) => reason switch
    {
        M4AttentionReason.ApprovalNeeded => 0,
        M4AttentionReason.Question => 1,
        M4AttentionReason.RecoveryDecision => 2,
        M4AttentionReason.ReadyForReview => 3,
        _ => 4
    };
}
