using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    public void AttachQueue(WorkQueue? queue)
    {
        lock (gate)
        {
            queue?.SetLimit(state.WorkerLimit);
            workQueue = queue;
        }
    }

    public Task WorkerLimitChanged()
    {
        lock (gate) return limitChanged.Task;
    }

    private Reply DecideApproval(Guid commandId, string text, FixtureRun? run)
    {
        if (run == null || run.Steps == 20) return new("No active run.", run);
        var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (!Guid.TryParse(parts[1], out var id)) return new("Use /approve <action-id> or /deny <action-id>.", run);

        var actions = (state.Actions ?? []).ToArray();
        var index = Array.FindIndex(actions, action => action.Id == id && action.RunId == run.Id);
        if (index < 0) return new("No matching approval.", run);
        var action = actions[index];
        if (action.Approval != ApprovalDecision.Pending ||
            action.Generation != (state.Bindings?.GetValueOrDefault(action.BindingTarget ?? action.Target)?.Generation ?? 0))
            return new("Approval is no longer pending for that generation.", run);

        var decision = parts[0] == "/approve" ? ApprovalDecision.Allowed : ApprovalDecision.Denied;
        actions[index] = action with { Approval = decision };
        run = Append(run, "Approval " + decision, action.Operation, action.BindingTarget ?? action.Target, actionId: id);
        var reply = new Reply($"Approval {decision.ToString().ToLowerInvariant()} for {id:D}.", run);
        SaveWithStaffing(state with { Run = run, Actions = actions, Receipts = new(state.Receipts) { [commandId] = reply } });
        workQueue?.NotifyChanged();
        return reply;
    }

    public async Task WaitForApprovalAsync(Guid id, CancellationToken cancellationToken)
    {
        while (true)
        {
            await WaitUntilRunningAsync(cancellationToken);
            ApprovalDecision decision;
            lock (gate) decision = (state.Actions ?? []).Single(action => action.Id == id).Approval;
            if (decision == ApprovalDecision.Denied) throw new ToolApprovalDeniedException();
            if (decision != ApprovalDecision.Pending) return;
            await Task.Delay(50, cancellationToken);
        }
    }

    private Reply ChangeLifecycle(Guid id, string command, FixtureRun? run)
    {
        if (run == null || run.Steps == 20) return new("No active run.", run);
        if (command == "/cancel") return new($"Confirm cancellation with /cancel {run.Id:D}", run);
        if (state.FinalIntegration != null) return new("Final integration publication is already in progress.", run);

        RunLifecycle next;
        if (command.StartsWith("/cancel ", StringComparison.Ordinal))
        {
            if (!Guid.TryParse(command[8..], out var target) || target != run.Id)
                return new("The cancellation target does not match the active run.", run);
            next = RunLifecycle.Cancelled;
        }
        else
        {
            next = command == "/pause" ? RunLifecycle.Paused : RunLifecycle.Running;
        }

        run = Append(run with { Lifecycle = next, Steps = next == RunLifecycle.Cancelled ? 20 : run.Steps },
            "Lifecycle", next.ToString());
        var reply = new Reply(next.ToString(), run);
        Save(state with { Run = run, Receipts = new(state.Receipts) { [id] = reply } });
        return reply;
    }

    public CancellationTokenSource? StartProjectExecution(Guid runId, CancellationToken serverToken)
    {
        lock (gate)
        {
            if (state.Run is not { Steps: < 20 } run || run.Id != runId ||
                (!run.ProjectCsv && run.TextEdit == null && !run.ProjectPlanning))
                return null;
            if (activeProjectCancellation != null) throw new InvalidOperationException("A project run is already executing.");
            activeProjectCancellation = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
            return activeProjectCancellation;
        }
    }

    public Task NotifyProjectCancellation(Guid runId)
    {
        lock (gate)
        {
            return state.Run is { Lifecycle: RunLifecycle.Cancelled } run && run.Id == runId &&
                activeProjectCancellation != null ? activeProjectCancellation.CancelAsync() : Task.CompletedTask;
        }
    }

    public void FinishProjectExecution(CancellationTokenSource execution)
    {
        lock (gate)
        {
            if (ReferenceEquals(activeProjectCancellation, execution)) activeProjectCancellation = null;
        }
    }

    public async Task WaitUntilRunningAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var lifecycle = Snapshot()?.Lifecycle;
            if (lifecycle == RunLifecycle.Cancelled) throw new RunCancelledException();
            if (lifecycle != RunLifecycle.Paused) return;
            await Task.Delay(50, cancellationToken);
        }
    }

    private Reply RecordDirection(Guid id, FixtureRun? run, string target, string text)
    {
        if (run is null || run.Steps == 20) return new("No active run.", run);
        run = Append(run, "Direction recorded", text, target, id);
        var reply = new Reply($"Direction recorded for {target}.", run);
        Save(state with { Run = run, Receipts = new(state.Receipts) { [id] = reply } });
        workQueue?.NotifyChanged();
        return reply;
    }

    /// <summary>Records anchored plan comments — one anchor or a comma-separated recipient list — and delivers
    /// each to its anchor task once as a durable direction event; the stored receipt replays after restart.</summary>
    private Reply CommentAction(Guid id, string text, FixtureRun? run)
    {
        var parts = text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && parts[1] == "resolve")
            return ResolveComment(id, run, parts.Length > 2 ? parts[2] : "");
        var anchors = parts.Length >= 2
            ? parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToArray()
            : [];
        if (parts.Length < 3 || anchors.Length == 0 || anchors.Any(anchor => !IsBindingTarget(anchor)))
            return new("Use /comment <task:id|role>[,task:<id>] <direction>, /comments, or /comment resolve <comment-id> <evidence>.", run);
        if (run is null || run.Steps == 20) return new("No active run.", run);
        var recorded = new List<PlanComment>();
        var delivered = run;
        foreach (var anchor in anchors)
        {
            var comment = new PlanComment(Guid.NewGuid(), run.Id, state.PlanRevision, anchor, parts[2]);
            delivered = Append(delivered, "Comment delivered",
                $"comment {comment.Id:D} {comment.Anchor}@{comment.PlanRevision}: {comment.Direction}",
                comment.Anchor, messageId: id);
            recorded.Add(comment with { DeliveredEvent = delivered.Events.Length });
        }
        var reply = anchors.Length == 1
            ? new Reply(
                $"Comment {recorded[0].Id:D} recorded for {anchors[0]} at plan revision {state.PlanRevision} and delivered as event {recorded[0].DeliveredEvent}.",
                delivered, Comments: [.. (state.Comments ?? []), .. recorded])
            : new Reply(
                $"Comments recorded for {string.Join(", ", anchors)} at plan revision {state.PlanRevision} and delivered to each anchor once.",
                delivered, Comments: [.. (state.Comments ?? []), .. recorded]);
        Save(state with
        {
            Run = delivered,
            Comments = [.. (state.Comments ?? []), .. recorded],
            Receipts = new(state.Receipts) { [id] = reply }
        });
        workQueue?.NotifyChanged();
        return reply;
    }

    private Reply ResolveComment(Guid id, FixtureRun? run, string payload)
    {
        if (run is null || run.Steps == 20) return new("No active run.", run);
        var arguments = payload.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (arguments.Length < 2 || !Guid.TryParse(arguments[0], out var commentId))
            return new("Use /comment resolve <comment-id> <evidence>.", run);
        var comments = (state.Comments ?? []).ToArray();
        var index = Array.FindIndex(comments, item => item.Id == commentId && item.RunId == run.Id);
        if (index < 0) return new("No matching comment for the selected run.", run);
        if (comments[index].ResolutionEvidence != null)
            return new("The comment is already resolved.", run);
        comments[index] = comments[index] with { ResolutionEvidence = arguments[1] };
        run = Append(run, "Comment resolved", $"comment {commentId:D} resolved with {arguments[1]}",
            comments[index].Anchor, messageId: id);
        var reply = new Reply($"Comment {commentId:D} resolved with evidence {arguments[1]}.", run);
        Save(state with { Run = run, Comments = comments, Receipts = new(state.Receipts) { [id] = reply } });
        return reply;
    }

    private Reply InspectComments(FixtureRun? run)
    {
        var comments = (state.Comments ?? []).Where(item => item.RunId == run?.Id).ToArray();
        if (comments.Length == 0) return new(run == null ? "No active run." : "No comments recorded.", run);
        var walkthrough = string.Join(Environment.NewLine, comments.Select(item =>
            $"{item.Id:D} {item.Anchor}@{item.PlanRevision} · {item.Direction}" +
            (item.DeliveredEvent is { } number ? $" · delivered event {number}" : " · not delivered") +
            (RemovedAnchor(item) is { } removed ? $" · anchor removed at revision {removed}; resolve or re-anchor" : "") +
            (item.ResolutionEvidence == null ? " · unresolved" : $" · resolved with {item.ResolutionEvidence}")));
        var unresolved = comments.Count(item => item.ResolutionEvidence == null);
        return new($"{walkthrough}{Environment.NewLine}{unresolved} unresolved of {comments.Length}.", run, Comments: comments);
    }

    /// <summary>Returns the plan revision that removed a comment's task anchor, or null while the anchor
    /// is still planned: an ambiguous or removed anchor stays visible for resolution instead of relinking.</summary>
    private int? RemovedAnchor(PlanComment item)
    {
        if (state.Plan == null || !item.Anchor.StartsWith("task:", StringComparison.Ordinal)) return null;
        return state.Plan.Any(task => $"task:{task.Id}" == item.Anchor) ? null : state.PlanRevision;
    }

    private Reply InspectArtifacts(FixtureRun? run)
    {
        var artifacts = (state.Artifacts ?? []).Where(item => item.RunId == run?.Id).ToArray();
        if (artifacts.Length == 0) return new(run == null ? "No active run." : "No artifacts recorded.", run);
        var walkthrough = string.Join(Environment.NewLine, artifacts.Select(item =>
            $"{item.Id:D} {item.Name} · {item.Bytes} bytes · SHA-256 {item.Sha256}" +
            (item.Note == null ? "" : $" · {item.Note}")));
        return new(walkthrough, run, Artifacts: artifacts);
    }

    internal static bool TryParseProjectCheck(string command, out ProjectCheck? check)
    {
        check = null;
        var source = command["/execute-plan".Length..].Trim();
        if (source.Length == 0) return false;
        var values = new List<string>();
        var token = new System.Text.StringBuilder();
        var quoted = false;
        var started = false;
        foreach (var character in source)
        {
            if (character == '"')
            {
                quoted = !quoted;
                started = true;
            }
            else if (char.IsWhiteSpace(character) && !quoted)
            {
                if (started)
                {
                    values.Add(token.ToString());
                    token.Clear();
                    started = false;
                }
            }
            else
            {
                token.Append(character);
                started = true;
            }
        }
        if (quoted) return false;
        if (started) values.Add(token.ToString());
        if (values.Count >= 3 && values[0] == "--sandbox" &&
            DockerSandboxBackend.ValidImageReference(values[1]) &&
            !string.IsNullOrWhiteSpace(values[2]) && !values[2].Any(char.IsControl))
        {
            check = new(values[2], values.Skip(3).ToArray(), values[1]);
            return true;
        }
        if (values.Count == 0 || values[0].Contains('"') || !IsHostExecutable(values[0])) return false;
        check = new(values[0], values.Skip(1).ToArray());
        return true;
    }

    private static bool IsHostExecutable(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path)) return false;
        if (OperatingSystem.IsWindows())
            return string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase);
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return false;
        try
        {
            return (File.GetUnixFileMode(path) &
                (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    public void Advance()
    {
        lock (gate)
        {
            if (state.Run is not { Steps: < 20, Lifecycle: RunLifecycle.Running, ProjectCsv: false, TextEdit: null, ProjectPlanning: false } run) return;
            run = run with { Steps = run.Steps + 1, Lifecycle = run.Steps == 19 ? RunLifecycle.Completed : RunLifecycle.Running };
            Save(state with { Run = Append(run, "Checkpoint", $"{run.Steps}/20") });
        }
    }

    private static FixtureRun Append(FixtureRun run, string kind, string text,
        string? target = null, Guid? messageId = null, string? requestId = null, Guid? actionId = null,
        DateTimeOffset? recordedAt = null) =>
        run with { Events = [.. run.Events, new(run.Events.Length + 1, kind, text, target, messageId, requestId, actionId,
            recordedAt ?? DateTimeOffset.UtcNow)] };
}
