namespace Harness.Core;

/// <summary>
/// Durable decision provenance snapshot recorded at the exact moment a staffing change,
/// model fallback, or skill-driven plan change occurs (S08 / M3-08). Stores only observable
/// inputs, revisions, overrides, and precedence — never private model reasoning — so later
/// setting changes and restarts never alter the explanation for an earlier turn.
/// </summary>
public sealed record DecisionRecord(
    int Sequence,
    Guid Id,
    Guid RunId,
    string Kind,
    string Summary,
    string ResultingAction,
    string Precedence,
    DateTimeOffset RecordedAt,
    string? Target = null,
    DateTimeOffset? RecordedDeadline = null,
    bool? ManualOverride = null,
    int? WorkerLimit = null,
    int? RecommendedWorkers = null,
    ModelRoute? RequestedRoute = null,
    ModelRoute? SelectedRoute = null,
    string? FallbackReason = null,
    long? PolicyRevision = null,
    string? SkillName = null,
    string? SkillSha256 = null,
    int? PlanRevision = null,
    string? PolicyInstructions = null);

/// <summary>
/// Rendered explanation returned by /explain and desktop decision views.
/// Missing or legacy fields are marked explicitly as <see cref="Unknown"/>.
/// </summary>
public sealed record DecisionExplanation(
    int Sequence,
    Guid? DecisionId,
    Guid RunId,
    string Kind,
    string Summary,
    string ResultingAction,
    string Precedence,
    string DeadlineDisplay,
    string BindingDisplay,
    string PolicyOrSkillDisplay,
    string OverrideDisplay,
    bool LegacyProvenanceMissing,
    DateTimeOffset? RecordedAt)
{
    public const string Unknown = "unknown";

    public static DecisionExplanation FromRecord(DecisionRecord record)
    {
        var deadline = record.RecordedDeadline is { } d ? d.UtcDateTime.ToString("u") : Unknown;
        var binding = record.SelectedRoute != null
            ? record.RequestedRoute != null && record.RequestedRoute != record.SelectedRoute
                ? $"{record.RequestedRoute.ConnectionId}/{record.RequestedRoute.ModelId} -> {record.SelectedRoute.ConnectionId}/{record.SelectedRoute.ModelId}" +
                  (string.IsNullOrWhiteSpace(record.FallbackReason) ? "" : $" ({record.FallbackReason})")
                : $"{record.SelectedRoute.ConnectionId}/{record.SelectedRoute.ModelId}"
            : Unknown;

        var policyParts = new List<string>();
        if (record.PolicyRevision is { } rev) policyParts.Add($"policy r{rev}");
        if (!string.IsNullOrWhiteSpace(record.SkillName))
        {
            var shortHash = string.IsNullOrWhiteSpace(record.SkillSha256)
                ? Unknown
                : record.SkillSha256[..Math.Min(12, record.SkillSha256.Length)];
            policyParts.Add($"skill {record.SkillName} ({shortHash})");
        }
        if (record.PlanRevision is { } planRev) policyParts.Add($"plan r{planRev}");
        if (!string.IsNullOrWhiteSpace(record.PolicyInstructions)) policyParts.Add($"instructions \"{record.PolicyInstructions}\"");
        var policyDisplay = policyParts.Count == 0 ? Unknown : string.Join(" · ", policyParts);

        var overrideDisplay = record.ManualOverride is { } manual
            ? manual
                ? $"manual user override (limit {record.WorkerLimit?.ToString() ?? Unknown})"
                : $"automatic (limit {record.WorkerLimit?.ToString() ?? Unknown}, recommended {record.RecommendedWorkers?.ToString() ?? Unknown})"
            : Unknown;

        return new DecisionExplanation(
            record.Sequence,
            record.Id,
            record.RunId,
            record.Kind,
            record.Summary,
            record.ResultingAction,
            string.IsNullOrWhiteSpace(record.Precedence) ? Unknown : record.Precedence,
            deadline,
            binding,
            policyDisplay,
            overrideDisplay,
            LegacyProvenanceMissing: false,
            record.RecordedAt);
    }

    public static DecisionExplanation FromLegacyEvent(Guid runId, RunEvent item)
    {
        var kind = item.Kind switch
        {
            "Model fallback applied" => "model-fallback",
            "Planning policy" or "Plan accepted" => "skill-plan",
            _ => "staffing"
        };
        return new DecisionExplanation(
            item.Number,
            null,
            runId,
            kind,
            $"{item.Kind}: {item.Text}",
            item.Text,
            Unknown,
            Unknown,
            item.Kind == "Model fallback applied" ? item.Text : Unknown,
            item.Kind is "Planning policy" or "Plan accepted" ? item.Text : Unknown,
            Unknown,
            LegacyProvenanceMissing: true,
            item.RecordedAt);
    }

    public string FormatText() =>
        $"Decision #{Sequence} [{Kind}] · {Summary}\n" +
        $"  Action: {ResultingAction}\n" +
        $"  Precedence: {Precedence}\n" +
        $"  Deadline: {DeadlineDisplay}\n" +
        $"  Binding: {BindingDisplay}\n" +
        $"  Policy/Skill: {PolicyOrSkillDisplay}\n" +
        $"  Override: {OverrideDisplay}" +
        (LegacyProvenanceMissing ? "\n  Provenance: legacy record — missing fields marked unknown" : "");
}
