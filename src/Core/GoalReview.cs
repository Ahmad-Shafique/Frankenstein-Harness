namespace Harness.Core;

public sealed record GoalCitation(string Criterion, string Evidence, string Commit);

public sealed record GoalVerdict(Guid Id, Guid RunId, string Verdict, string Reason, string NextAction,
    string ReviewedCommit, GoalCitation[] Citations, string[] UnmetCriteria, string[] ReopenedTasks, bool Accepted,
    int Repeat, DateTimeOffset RecordedAt);

/// <summary>
/// Independent goal-review policy: a complete verdict needs evidence for every plan acceptance criterion
/// on the reviewed commit; unchanged reviews are bounded so a stuck judge holds the run instead of looping.
/// </summary>
public static class GoalReview
{
    public static readonly string[] Verdicts = ["complete", "continue", "blocked", "paused", "wait"];
    public const int NoProgressLimit = 3;

    public static (bool Accepted, string[] UnmetCriteria, string Message) Evaluate(
        string[] criteria, string verdict, GoalCitation[] citations, string reviewedCommit)
    {
        if (!Verdicts.Contains(verdict))
            return (false, criteria, "Unknown verdict; use complete, continue, blocked, paused, or wait.");
        var covered = criteria.Where(criterion => citations.Any(citation =>
            citation.Criterion == criterion &&
            !string.IsNullOrWhiteSpace(citation.Evidence) &&
            citation.Commit == reviewedCommit)).ToArray();
        if (verdict == "complete" && covered.Length < criteria.Length)
        {
            var unmet = criteria.Except(covered).ToArray();
            return (false, unmet,
                $"complete requires evidence on {reviewedCommit} for every acceptance criterion; unmet: {string.Join(", ", unmet)}.");
        }
        return (true, [], "verdict recorded");
    }
}
