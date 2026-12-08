using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    public WorkerCandidate[] WorkerCandidates()
    {
        lock (gate) return (state.WorkerCandidates ?? []).ToArray();
    }

    public void RecordWorkerCandidate(WorkerCandidate candidate)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var candidates = state.WorkerCandidates ?? [];
            var existing = Array.FindLastIndex(candidates, entry => entry.Task == candidate.Task);
            if (existing >= 0 && candidates[existing] == candidate) return;
            var updated = candidates.ToArray();
            if (existing >= 0) updated[existing] = candidate;
            else updated = [.. updated, candidate];
            SaveWithStaffing(state with
            {
                WorkerCandidates = updated,
                Run = Append(run, "Worker candidate ready", candidate.Commit, candidate.Task)
            });
        }
    }

    public TaskPublication[] TaskPublications()
    {
        lock (gate) return (state.TaskPublications ?? []).ToArray();
    }

    public void RecordTaskPublication(string task, VerifiedIntegration intent)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (run.Lifecycle == RunLifecycle.Cancelled) throw new RunCancelledException();
            var publications = state.TaskPublications ?? [];
            if (publications.Any(entry => entry.Task == task || !entry.Published))
                throw new InvalidOperationException("An intermediate publication is already recorded.");
            Save(state with
            {
                TaskPublications = [.. publications, new(task, intent)],
                Run = Append(run, "Task integration intent", intent.Candidate, task)
            });
        }
    }

    public void MarkTaskPublished(string task, string revision)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var publications = (state.TaskPublications ?? []).ToArray();
            var index = Array.FindIndex(publications, entry => entry.Task == task && entry.Intent.Candidate == revision);
            if (index < 0) throw new InvalidOperationException("Publication does not match task intent.");
            if (publications[index].Published) return;
            publications[index] = publications[index] with { Published = true };
            SaveWithStaffing(state with
            {
                TaskPublications = publications,
                Run = Append(run, "Task integration published", revision, task)
            });
        }
    }

    public (VerifiedIntegration? Intent, bool Published) FormatCheckpoint()
    {
        lock (gate) return (state.FormatIntegration, state.FormatPublished);
    }

    public void RecordFormatIntent(VerifiedIntegration intent)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (run.Lifecycle == RunLifecycle.Cancelled) throw new RunCancelledException();
            if (state.FormatIntegration != null) throw new InvalidOperationException("Format integration already prepared.");
            Save(state with
            {
                FormatIntegration = intent,
                Run = Append(run, "Format integration intent", intent.Candidate)
            });
        }
    }

    public void MarkFormatPublished(string revision)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (state.FormatIntegration?.Candidate != revision)
                throw new InvalidOperationException("Publication does not match format intent.");
            if (state.FormatPublished) return;
            SaveWithStaffing(state with { FormatPublished = true, Run = Append(run, "Format integration published", revision) });
        }
    }

    public (VerifiedIntegration? Intent, bool Published) IntegrationCheckpoint()
    {
        lock (gate) return (state.FinalIntegration, state.FinalPublished);
    }

    public void RecordIntegrationIntent(VerifiedIntegration intent)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (run.Lifecycle == RunLifecycle.Cancelled) throw new RunCancelledException();
            if (state.FinalIntegration != null) throw new InvalidOperationException("Final integration already prepared.");
            Save(state with
            {
                FinalIntegration = intent,
                Run = Append(run, "Integration intent", intent.Candidate)
            });
        }
    }

    /// <summary>Arms the goal-review requirement: final publication then needs an accepted judge verdict.</summary>
    public void ArmGoalReview()
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (state.GoalReviewRequired) return;
            Save(state with { GoalReviewRequired = true, Run = Append(run, "Goal review armed", "final publication needs an accepted verdict") });
        }
    }

    public void MarkIntegrationPublished(string revision)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (state.FinalIntegration?.Candidate != revision)
                throw new InvalidOperationException("Publication does not match integration intent.");
            if (state.FinalPublished) return;
            if (state.GoalReviewRequired && !(state.Verdicts ?? []).Any(item =>
                item.RunId == run.Id && item.Accepted && item.ReviewedCommit == revision))
                throw new InvalidOperationException(
                    "Publication requires an accepted goal review citing every acceptance criterion on " +
                    revision + "; run the judge until it accepts.");
            SaveWithStaffing(state with { FinalPublished = true, Run = Append(run, "Integration published", revision) });
        }
    }

}
