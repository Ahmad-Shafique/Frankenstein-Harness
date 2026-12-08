using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    public Artifact SaveArtifact(string name, string content, string? note = null)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("Artifacts require a coding run.");
            var bytes = Encoding.UTF8.GetBytes(content);
            var artifact = new Artifact(Guid.NewGuid(), run.Id, name, bytes.Length,
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), note);
            File.WriteAllBytes(ArtifactPath(artifact.Id), bytes);
            Save(state with
            {
                Run = Append(run, "Artifact saved", $"artifact {artifact.Id:D} {name} ({bytes.Length} bytes)"),
                Artifacts = [.. (state.Artifacts ?? []), artifact]
            });
            return artifact;
        }
    }

    /// <summary>Returns the complete stored content of one artifact, or null when it is unknown.</summary>
    public string? LoadArtifact(Guid id)
    {
        lock (gate)
        {
            if ((state.Artifacts ?? []).Any(artifact => artifact.Id == id) && File.Exists(ArtifactPath(id)))
                return File.ReadAllText(ArtifactPath(id));
            return null;
        }
    }

    private string ArtifactPath(Guid id) => path + ".artifact-" + id.ToString("N");

    /// <summary>
    /// Records one independent goal-review verdict. A complete verdict must cite evidence on the reviewed
    /// commit for every plan acceptance criterion; a refusal downgrades to continue and names the tasks to
    /// reopen. Unchanged reviews are bounded and hold the run as blocked.
    /// </summary>
    public GoalVerdict RecordGoalVerdict(string verdict, string reason, string nextAction, string reviewedCommit,
        GoalCitation[] citations)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (state.FinalIntegration is { } integration && reviewedCommit != integration.Candidate)
                throw new InvalidOperationException(
                    $"The judge must review the accepted integration commit {integration.Candidate}.");
            var criteria = (state.Plan ?? []).Select(task => task.Acceptance)
                .Where(acceptance => !string.IsNullOrWhiteSpace(acceptance)).ToArray();
            var (accepted, unmet, message) = GoalReview.Evaluate(criteria, verdict, citations, reviewedCommit);
            if (!accepted && verdict != "complete") throw new InvalidOperationException(message);
            var history = (state.Verdicts ?? []).Where(item => item.RunId == run.Id).ToArray();
            var prior = history.Length > 0 ? history[^1] : null;
            var repeat = prior != null && prior.Verdict == verdict && prior.Reason == reason &&
                prior.Citations.SequenceEqual(citations) ? prior.Repeat + 1 : 1;
            var reopenedTasks = Array.Empty<string>();
            if (!accepted)
            {
                verdict = "continue";
                reopenedTasks = (state.Plan ?? [])
                    .Where(task => unmet.Contains(task.Acceptance, StringComparer.Ordinal))
                    .Select(task => task.Id).ToArray();
                if (repeat > 1) reason = $"{reason} · unchanged review {repeat}";
            }
            if (repeat >= GoalReview.NoProgressLimit && verdict is "continue" or "wait" or "paused")
            {
                verdict = "blocked";
                reason = $"{reason} · held: no progress after {repeat} identical reviews";
                accepted = false;
            }
            var entry = new GoalVerdict(Guid.NewGuid(), run.Id, verdict, reason, nextAction, reviewedCommit,
                citations, unmet, reopenedTasks, accepted && verdict == "complete", repeat, DateTimeOffset.UtcNow);
            Save(state with
            {
                Run = Append(run, "Goal reviewed", $"{verdict}: {reason}"),
                Verdicts = [.. (state.Verdicts ?? []), entry]
            });
            return entry;
        }
    }

    /// <summary>
    /// Saves a versioned workflow definition: identical content is idempotent at its version, changed
    /// content bumps the version. Definitions persist independently of any run.
    /// </summary>
}
