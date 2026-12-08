using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    public WorkflowSchedule[] SchedulesSnapshot()
    {
        lock (gate) return (state.Schedules ?? []).ToArray();
    }

    /// <summary>Records one answered side question. The caller drives the read-only tracked turn; this
    /// boundary stores the question and answer without touching the plan, directions, or task state.</summary>
    public SideQuestion RecordSideQuestion(string question, string answer, string requestId)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (string.IsNullOrWhiteSpace(question) || string.IsNullOrWhiteSpace(answer))
                throw new InvalidOperationException("A side question needs the question and its answer.");
            var entry = new SideQuestion(Guid.NewGuid(), run.Id, question.Trim(), answer.Trim(), requestId,
                DateTimeOffset.UtcNow);
            Save(state with { SideQuestions = [.. (state.SideQuestions ?? []), entry] });
            return entry;
        }
    }

    private Reply InspectQuestions(FixtureRun? run)
    {
        var questions = (state.SideQuestions ?? []).Where(item => item.RunId == run?.Id).ToArray();
        if (questions.Length == 0) return new(run == null ? "No active run." : "No side questions recorded.", run);
        var walkthrough = string.Join(Environment.NewLine, questions.Select(item =>
            $"{item.Id:D} · {item.Question}{Environment.NewLine}  {item.Answer}"));
        return new(walkthrough, run, SideQuestions: questions);
    }

    /// <summary>Stages a proposal inferred from a document. It is durable and searchable as pending review,
    /// but it is not a user instruction until it is approved.</summary>
    public InstructionProposal ProposeInstruction(string proposal, string source)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (string.IsNullOrWhiteSpace(proposal) || string.IsNullOrWhiteSpace(source))
                throw new InvalidOperationException("A proposal needs its text and the document it was inferred from.");
            var entry = new InstructionProposal(Guid.NewGuid(), run.Id, proposal.Trim(), source.Trim(), "pending");
            Save(state with { Proposals = [.. (state.Proposals ?? []), entry] });
            return entry;
        }
    }

    private Reply InspectProposals(FixtureRun? run)
    {
        var proposals = (state.Proposals ?? []).Where(item => item.RunId == run?.Id).ToArray();
        if (proposals.Length == 0) return new(run == null ? "No active run." : "No proposals recorded.", run);
        var walkthrough = string.Join(Environment.NewLine, proposals.Select(item =>
            $"{item.Id:D} · {item.Proposal} · inferred from {item.Source}" +
            (item.Note == null ? "" : $" · {item.Note}") +
            (item.InstructionEvent is { } number ? $" · instruction event {number}" : "")));
        return new(walkthrough, run, Proposals: proposals);
    }

    /// <summary>Reviews one pending proposal: approve makes it a durable user instruction event; remove
    /// or a corrected edit update the durable record, and the search index follows the current text.</summary>
    private Reply ReviewProposal(Guid id, string text, FixtureRun? run)
    {
        if (run is null || run.Steps == 20) return new("No active run.", run);
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var action = parts.Skip(1).FirstOrDefault();
        if (action is not ("approve" or "remove" or "edit") ||
            !Guid.TryParse(parts.Skip(2).FirstOrDefault(), out var proposalId))
            return new("Use /proposal approve <id>, /proposal remove <id>, or /proposal edit <id> <corrected text>.", run);
        var proposals = (state.Proposals ?? []).ToArray();
        var index = Array.FindIndex(proposals, item => item.Id == proposalId && item.RunId == run.Id);
        if (index < 0) return new("No matching proposal for the selected run.", run);
        if (action == "edit")
        {
            var corrected = string.Join(' ', parts.Skip(3));
            if (corrected.Length == 0) return new("Provide the corrected proposal text.", run);
            proposals[index] = proposals[index] with { Proposal = corrected, Note = "corrected before review" };
            var editReply = new Reply($"Proposal {proposalId:D} corrected.", run);
            Save(state with { Proposals = proposals, Receipts = new(state.Receipts) { [id] = editReply } });
            return editReply;
        }
        if (proposals[index].Status != "pending")
            return new("Only a pending proposal can be reviewed.", run);
        Reply reply;
        if (action == "approve")
        {
            run = Append(run, "Instruction accepted", proposals[index].Proposal, "planner", messageId: id);
            proposals[index] = proposals[index] with
            {
                Status = "approved",
                Note = string.Join(' ', parts.Skip(3)),
                ReviewedAt = DateTimeOffset.UtcNow,
                InstructionEvent = run.Events.Length
            };
            reply = new Reply($"Proposal {proposalId:D} approved as a durable user instruction.", run);
        }
        else
        {
            proposals[index] = proposals[index] with
            {
                Status = "removed",
                Note = string.Join(' ', parts.Skip(3)) is { Length: > 0 } note ? note : "removed without review",
                ReviewedAt = DateTimeOffset.UtcNow
            };
            reply = new Reply($"Proposal {proposalId:D} removed; it never became an instruction.", run);
        }
        Save(state with { Run = run, Proposals = proposals, Receipts = new(state.Receipts) { [id] = reply } });
        return reply;
    }

    private Reply InspectWorkflows()
    {
        var workflows = (state.Workflows ?? []).ToArray();
        if (workflows.Length == 0) return new("No saved workflows.", state.Run);
        var walkthrough = string.Join(Environment.NewLine, workflows.Select(definition =>
            $"{definition.Name} v{definition.Version} · {definition.Tasks.Length} tasks · budget {definition.Budget.Limit}/{definition.Budget.ReservePerAttempt}" +
            (definition.Planner == null ? "" : $" · planner {definition.Planner.ConnectionId}/{definition.Planner.ModelId}") +
            (definition.Worker == null ? "" : $" · worker {definition.Worker.ConnectionId}/{definition.Worker.ModelId}") +
            (definition.Reviewer == null ? "" : $" · reviewer {definition.Reviewer.ConnectionId}/{definition.Reviewer.ModelId}")));
        return new(walkthrough, state.Run, Workflows: workflows);
    }

    /// <summary>
    /// Searches this project's durable history — run events, comments, goal-review verdicts, and tool
    /// actions — for a case-insensitive query, returning every match with its provenance.
    /// </summary>
    private Reply SearchHistory(string text, FixtureRun? run)
    {
        var query = text.Length > 8 ? text[8..].Trim() : "";
        if (query.Length < 3) return new("Use /search <text> with at least 3 characters.", run);
        var matches = new List<string>();
        foreach (var item in run?.Events ?? [])
            if (item.Text.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (item.Target?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
                matches.Add($"event {item.Number} at {item.RecordedAt:HH:mm:ss} ({item.Kind}): {item.Text}" +
                    (item.Target == null ? "" : $" · {item.Target}"));
        foreach (var comment in (state.Comments ?? []).Where(item => item.RunId == run?.Id))
            if (comment.Direction.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                comment.Anchor.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (comment.ResolutionEvidence?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
                matches.Add($"comment {comment.Id:D} · {comment.Anchor}@{comment.PlanRevision} · {comment.Direction}" +
                    (comment.ResolutionEvidence == null ? " · unresolved" : $" · resolved with {comment.ResolutionEvidence}"));
        foreach (var verdictItem in (state.Verdicts ?? []).Where(item => item.RunId == run?.Id))
            if (verdictItem.Reason.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                verdictItem.NextAction.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                verdictItem.Citations.Any(citation =>
                    citation.Criterion.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    citation.Evidence.Contains(query, StringComparison.OrdinalIgnoreCase)))
                matches.Add($"verdict {verdictItem.RecordedAt:HH:mm:ss} · {verdictItem.Verdict} · {verdictItem.Reason}" +
                    (verdictItem.Citations.Length == 0 ? "" :
                    $" · evidence {string.Join("; ", verdictItem.Citations.Select(c => $"{c.Criterion}: {c.Evidence} on {c.Commit[..12]}"))}"));
        foreach (var action in (state.Actions ?? []).Where(item => item.RunId == run?.Id))
            if (action.Operation.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                action.Target.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (action.WorkspacePath?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
                matches.Add($"action {action.Id:D} · {action.Operation} · {action.Target}" +
                    (action.ExpectedSha256 == null ? "" : $" · SHA-256 {action.ExpectedSha256[..12]}"));
        foreach (var question in (state.SideQuestions ?? []).Where(item => item.RunId == run?.Id))
            if (question.Question.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                question.Answer.Contains(query, StringComparison.OrdinalIgnoreCase))
                matches.Add($"side question {question.Id:D} · {question.Question} · {question.Answer}");
        foreach (var proposal in (state.Proposals ?? []).Where(item => item.RunId == run?.Id && item.Status != "removed"))
            if (proposal.Proposal.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                proposal.Source.Contains(query, StringComparison.OrdinalIgnoreCase))
                matches.Add($"proposal {proposal.Id:D} · {proposal.Proposal} · inferred from {proposal.Source}" +
                    (proposal.Status == "pending" ? " · pending review" : " · approved as instruction"));
        if (matches.Count == 0) return new($"No matches for '{query}' in this project.", run);
        return new(string.Join(Environment.NewLine, matches) +
            $"{Environment.NewLine}{matches.Count} provenance-tagged matches for '{query}'.", run);
    }

    private Reply InspectVerdicts(FixtureRun? run)
    {
        var verdicts = (state.Verdicts ?? []).Where(item => item.RunId == run?.Id).ToArray();
        if (verdicts.Length == 0) return new(run == null ? "No active run." : "No goal reviews recorded.", run);
        var walkthrough = string.Join(Environment.NewLine, verdicts.Select(item =>
            $"{item.RecordedAt:HH:mm:ss} {item.Verdict} · {item.Reason} · next {item.NextAction}" +
            (item.UnmetCriteria.Length == 0 ? "" : $" · unmet: {string.Join(", ", item.UnmetCriteria)}") +
            (item.ReopenedTasks.Length == 0 ? "" : $" · reopened: {string.Join(", ", item.ReopenedTasks)}") +
            (item.Accepted ? " · accepted" : "")));
        return new(walkthrough, run, Verdicts: verdicts);
    }

    private static Reply HandoffAction(Guid id, string text, FixtureRun? run) =>
        throw new InvalidOperationException("/handoff must run through FixtureJournal.ExecuteAsync.");

    private static string DescribeHandoff(HandoffReport report)
    {
        var lines = new List<string>
        {
            $"Handoff run {report.RunId:D} ({report.Lifecycle}, exported {report.ExportedAt:yyyy-MM-dd HH:mm} UTC): {report.Goal}",
            $"Integration: {report.IntegrationRef ?? "none recorded"} — tested {report.TestedCommit ?? "unknown"}, integrated {report.IntegratedCommit ?? "unknown"}",
            $"Criteria: {report.Criteria.Length} ({report.Criteria.Count(entry => entry.Verdict != null)} cited by review)",
            "Worker outcomes: " + (report.WorkerOutcomes.Length == 0 ? "none recorded" :
                string.Join("; ", report.WorkerOutcomes.Select(entry =>
                    $"{entry.Task} {(entry.Published ? "published" : "unpublished")}" +
                    (entry.ReviewableChanges.Length > 0 ? $" with uncommitted {string.Join(", ", entry.ReviewableChanges)}" : "")))),
            "Blockers: " + (report.Blockers.Length == 0 ? "none" : string.Join("; ", report.Blockers)),
            $"Resume: {report.ResumeStep}",
            "Evidence: " + (report.HashesVerified
                ? $"{report.Artifacts.Length} artifacts, all hashes verified"
                : $"{report.Artifacts.Length} artifacts, damaged: {string.Join("; ", report.Damage)}"),
        };
        return string.Join('\n', lines);
    }

    private string ResolveLocalPath(string candidate) => Path.IsPathRooted(candidate)
        ? candidate
        : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, candidate));

    /// <summary>
    /// Doctor (S06): probes each planned task's prerequisites under the coordinator's identity with
    /// harmless operations only. A failed required-isolation probe records the backend as
    /// unavailable and holds just that task with a retry condition; independent tasks stay
    /// runnable. The reply is the redacted receipt, saved for idempotent replay. Contracts inject
    /// <see cref="DoctorDockerRunner"/> to make the Docker probe deterministic.
    /// </summary>
    public IDockerCommandRunner? DoctorDockerRunner { get; set; }

    public DecisionExplanation[] ExplainDecisions(string? selector = null, Guid? runId = null)
    {
        lock (gate) return ExplainDecisionsLocked(selector, runId);
    }

    private DecisionExplanation[] ExplainDecisionsLocked(string? selector, Guid? runId)
    {
        var targetRunId = runId ?? state.Run?.Id;
        var records = (state.Decisions ?? [])
            .Where(item => targetRunId == null || item.RunId == targetRunId.Value)
            .Select(DecisionExplanation.FromRecord)
            .ToList();

        if (records.Count == 0 && targetRunId is { } id && FindSessionLocked(id) is { } found)
        {
            foreach (var item in found.Run.Events)
            {
                if (item.Kind is "Model fallback applied" or "Planning policy" or "Plan accepted"
                    or "Worker limit" or "Worker ownership" or "Delivery target" or "Automatic worker limit")
                    records.Add(DecisionExplanation.FromLegacyEvent(id, item));
            }
        }

        if (string.IsNullOrWhiteSpace(selector))
            return records.ToArray();

        var token = selector.Trim();
        if (int.TryParse(token, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var number))
            return records.Where(item => item.Sequence == number).ToArray();

        if (Guid.TryParse(token, out var decisionId))
            return records.Where(item => item.DecisionId == decisionId).ToArray();

        var normalized = token.ToLowerInvariant() switch
        {
            "fallback" => "model-fallback",
            "skill" or "plan" => "skill-plan",
            _ => token.ToLowerInvariant()
        };

        return records.Where(item =>
            item.Kind.Equals(normalized, StringComparison.OrdinalIgnoreCase) ||
            item.Summary.Contains(token, StringComparison.OrdinalIgnoreCase) ||
            item.ResultingAction.Contains(token, StringComparison.OrdinalIgnoreCase) ||
            item.BindingDisplay.Contains(token, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    private Reply InspectDecisions(string text, FixtureRun? run)
    {
        var selector = text.Length > "/explain".Length ? text["/explain".Length..].Trim() : null;
        var explanations = ExplainDecisionsLocked(selector, run?.Id);
        if (explanations.Length == 0)
            return new(selector == null ? "No recorded decisions for this run." : $"No recorded decision matching '{selector}'.",
                run, Explanations: []);
        var formatted = string.Join(Environment.NewLine + Environment.NewLine, explanations.Select(item => item.FormatText()));
        return new(formatted, run, Explanations: explanations);
    }

    public DesktopActivityEntry[] DesktopActivities()
    {
        lock (gate) return (state.DesktopActivities ?? []).Where(item => state.Run == null || item.RunId == state.Run.Id).ToArray();
    }

    public DesktopActivityEntry AnnounceDesktopActivity(string worker, string requirement, string app, string reason,
        string authorityScope, bool playbackEnabled = false)
    {
        if (string.IsNullOrWhiteSpace(worker) || string.IsNullOrWhiteSpace(requirement) ||
            string.IsNullOrWhiteSpace(app) || string.IsNullOrWhiteSpace(reason) || string.IsNullOrWhiteSpace(authorityScope))
            throw new ArgumentException("Desktop activity requires worker, requirement, app, reason, and authority scope.");
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No active run.");
            var entry = new DesktopActivityEntry(
                Guid.NewGuid(), run.Id, worker.Trim(), requirement.Trim(), app.Trim(), reason.Trim(),
                Phase: "announced", ControlOwner: "run", AuthorityScope: authorityScope.Trim(),
                PlaybackEnabled: playbackEnabled, AnnouncedAt: DateTimeOffset.UtcNow);
            run = Append(run, "Desktop activity announced",
                $"{entry.Worker} · {entry.Requirement} · app {entry.App} · reason {entry.Reason} · owner {entry.ControlOwner} · scope {entry.AuthorityScope}",
                entry.Worker);
            Save(state with { Run = run, DesktopActivities = [.. state.DesktopActivities ?? [], entry] });
            return entry;
        }
    }

    public DesktopActivityEntry BeginDesktopFeatureTesting(Guid activityId, OwnedProcessIdentity ownedProcess)
    {
        lock (gate)
        {
            var (items, index, run) = LocateDesktopActivityLocked(activityId);
            var updated = items[index] with { Phase = "feature-testing", OwnedProcess = ownedProcess };
            items[index] = updated;
            run = Append(run, "Desktop activity testing",
                $"{updated.Worker} · phase feature-testing · app {updated.App} · pid {ownedProcess.ProcessId} · owner {updated.ControlOwner}",
                updated.Worker);
            Save(state with { Run = run, DesktopActivities = items });
            return updated;
        }
    }

    public DesktopActivityEntry SetDesktopActivityOwner(Guid activityId, string owner)
    {
        if (owner is not ("run" or "user" or "screen-lock"))
            throw new ArgumentException("Control owner must be run, user, or screen-lock.", nameof(owner));
        lock (gate)
        {
            var (items, index, run) = LocateDesktopActivityLocked(activityId);
            var updated = items[index] with { ControlOwner = owner };
            items[index] = updated;
            run = Append(run, "Desktop activity control",
                $"{updated.Worker} · app {updated.App} · control owner -> {owner}", updated.Worker);
            Save(state with { Run = run, DesktopActivities = items });
            return updated;
        }
    }

    public Artifact RecordDesktopPlayback(Guid activityId, string rawTranscript)
    {
        lock (gate)
        {
            var (items, index, _) = LocateDesktopActivityLocked(activityId);
            if (!items[index].PlaybackEnabled)
                throw new InvalidOperationException("Optional desktop playback is not enabled for this activity.");
            var redacted = OwnedProcessGuard.RedactPlayback(rawTranscript);
            var artifact = SaveArtifact($"desktop-playback-{items[index].App}.txt", redacted,
                "Redacted desktop activity playback (credentials and host paths masked).");
            items = (state.DesktopActivities ?? []).ToArray();
            index = Array.FindIndex(items, item => item.Id == activityId);
            items[index] = items[index] with { RedactedPlaybackArtifactId = artifact.Id };
            Save(state with { DesktopActivities = items });
            return artifact;
        }
    }

    public DesktopActivityEntry CompleteDesktopActivityCleanup(Guid activityId, string cleanupOutcome, bool interrupted = false)
    {
        lock (gate)
        {
            var (items, index, run) = LocateDesktopActivityLocked(activityId);
            var phase = interrupted ? "cleanup-interrupted" : "cleanup";
            var updated = items[index] with
            {
                Phase = "closed",
                CleanupOutcome = $"{phase}: {cleanupOutcome}",
                ClosedAt = DateTimeOffset.UtcNow
            };
            items[index] = updated;
            run = Append(run, "Desktop activity cleanup",
                $"{updated.Worker} · {updated.CleanupOutcome}", updated.Worker);
            Save(state with { Run = run, DesktopActivities = items });
            return updated;
        }
    }

    private (DesktopActivityEntry[] Items, int Index, FixtureRun Run) LocateDesktopActivityLocked(Guid activityId)
    {
        var run = state.Run ?? throw new InvalidOperationException("No active run.");
        var items = (state.DesktopActivities ?? []).ToArray();
        var index = Array.FindIndex(items, item => item.Id == activityId && item.RunId == run.Id);
        if (index < 0) throw new InvalidOperationException("Unknown desktop activity.");
        return (items, index, run);
    }

    private Reply InspectDesktopActivity(FixtureRun? run)
    {
        var items = (state.DesktopActivities ?? []).Where(item => run == null || item.RunId == run.Id).ToArray();
        if (items.Length == 0)
            return new("No visible desktop activity recorded.", run, DesktopActivities: []);
        var lines = items.Select(item =>
            $"{item.Worker} · {item.Phase} · app {item.App} · req {item.Requirement} · reason {item.Reason} · " +
            $"owner {item.ControlOwner} · scope {item.AuthorityScope}" +
            (item.OwnedProcess is { } proc ? $" · pid {proc.ProcessId} ({proc.StartedAtUtc:O})" : "") +
            (item.CleanupOutcome == null ? "" : $" · {item.CleanupOutcome}"));
        return new(string.Join(Environment.NewLine, lines), run, DesktopActivities: items);
    }

}
