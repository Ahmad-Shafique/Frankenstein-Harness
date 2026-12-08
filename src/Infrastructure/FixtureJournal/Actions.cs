using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    public ToolAction BeginAction(string target, string requestId, string operation, string expectedSha256,
        string? workspacePath = null, bool requireApproval = false, string? proposedText = null,
        string? originalSha256 = null, string? originalText = null, string? readSha256 = null)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (DecidePermission(target, operation) is { } decision)
            {
                if (decision == PermissionDecision.Block)
                    throw new InvalidOperationException($"Permission blocked: {operation} is not allowed for {target} by the run policy.");
                requireApproval = decision == PermissionDecision.Ask;
            }
            else if (state.PermissionCoverageRequired)
                throw new InvalidOperationException(
                    $"Permission unknown: {operation} is not covered by the run policy for {target}; add a permission rule before requesting it.");
            if (readSha256 != null && workspacePath != null && !MatchesFileSha256(workspacePath, readSha256))
                throw new InvalidOperationException("The file changed after the model read it; read it again before writing.");
            var generation = state.Bindings?.GetValueOrDefault(target)?.Generation;
            var attempt = (state.Attempts ?? []).SingleOrDefault(candidate => candidate.RunId == run.Id &&
                candidate.BindingTarget == target && candidate.BindingGeneration == generation &&
                candidate.Outcome == AttemptOutcome.Succeeded && candidate.RequestId == requestId)
                ?? throw new InvalidOperationException("Action requires the current completed model turn.");
            var actions = state.Actions ?? [];
            if (actions.Any(action => action.AttemptId == attempt.Id && action.Operation == operation))
                throw new InvalidOperationException("Tool action was already recorded.");
            var entry = new ToolAction(Guid.NewGuid(), run.Id, target, attempt.BindingGeneration,
                attempt.Id, operation, expectedSha256, Approval: requireApproval ? ApprovalDecision.Pending : ApprovalDecision.NotRequired,
                WorkspacePath: workspacePath, ProposedText: proposedText, OriginalSha256: originalSha256, OriginalText: originalText,
                ReadSha256: readSha256);
            SaveWithStaffing(state with
            {
                Run = Append(run, "Tool intent", operation, target, requestId: requestId, actionId: entry.Id),
                Actions = [.. actions, entry]
            });
            return entry;
        }
    }

    private static bool MatchesFileSha256(string path, string expected) =>
        SameHash(FileSha256(path), expected);

    private static string? FileSha256(string? path) =>
        path != null && File.Exists(path)
            ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)))
            : null;

    private static bool SameHash(string? left, string? right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    /// <summary>Classifies a settled file action for an auditable scoped restore; it never changes the file.</summary>
    public UndoPreview PreviewUndo(Guid actionId)
    {
        lock (gate) return PreviewUndoCore(actionId);
    }

    private UndoPreview PreviewUndoCore(Guid actionId)
    {
        var action = (state.Actions ?? []).SingleOrDefault(item => item.Id == actionId && item.RunId == state.Run?.Id);
        if (action == null) return new(null, "Unknown", "No matching action for the selected run.");
        if (action.ToolCallId != null)
            return new(action, "NotUndoable", "Extension tool intents have no file effect to restore.");
        if (action.VerifiedSha256 == null)
            return new(action, "NotUndoable", "The write has not settled; deny a pending approval instead.");
        if (action.WorkspacePath == null || action.OriginalText == null || action.OriginalSha256 == null)
            return new(action, "NotUndoable", "The action does not record the original content to restore.");
        var settledAt = (state.Run?.Events ?? []).LastOrDefault(item => item.ActionId == actionId && item.Kind == "Tool settled")?.Number ?? 0;
        var outside = CollectOutsideEffects(action, settledAt);
        var suffix = outside.Length > 0
            ? " Outside the restore (not undone): " + string.Join("; ", outside.Select(item => item.Detail))
            : "";
        var current = FileSha256(action.WorkspacePath);
        if (SameHash(current, action.OriginalSha256))
            return new(action, "AlreadyOriginal", "The file already matches the recorded original; nothing to undo.", outside);
        if (SameHash(current, action.ExpectedSha256))
            return new(action, "Restorable", $"/undo apply {action.Id:D} restores {action.WorkspacePath} to SHA-256 {action.OriginalSha256}.{suffix}", outside);
        return new(action, "Conflict", (current == null
            ? $"The workspace file {action.WorkspacePath} is missing; restore it externally before undoing."
            : $"The file changed after the write (SHA-256 {current} matches neither the recorded write nor the original); resolve the external edit before undoing.") + suffix, outside);
    }

    /// <summary>Identifies later settled writes on the same file and directions recorded for the same target
    /// after this write: effects the restore does not touch.</summary>
    private UndoEffect[] CollectOutsideEffects(ToolAction action, int settledAt)
    {
        if (settledAt <= 0) return [];
        var events = state.Run?.Events ?? [];
        var effects = new List<UndoEffect>();
        foreach (var other in state.Actions ?? [])
        {
            if (other.Id == action.Id || other.WorkspacePath != action.WorkspacePath || other.VerifiedSha256 == null) continue;
            if (events.LastOrDefault(item => item.ActionId == other.Id && item.Kind == "Tool settled") is not { } settlement ||
                settlement.Number <= settledAt) continue;
            effects.Add(new("Action",
                $"{other.Operation} (action {other.Id:D}) settled on the same file after this write.", settlement.Number));
        }
        var target = action.BindingTarget ?? action.Target;
        foreach (var item in events)
        {
            if (item.Number <= settledAt || item.Kind != "Direction recorded" || item.Target != target) continue;
            var quoted = item.Text.Length > 60 ? item.Text[..60] + "…" : item.Text;
            effects.Add(new("Direction", $"direction \"{quoted}\" recorded for {target} after this write.", item.Number));
        }
        return [.. effects.OrderBy(item => item.EventNumber)];
    }

    /// <summary>
    /// Undoes one settled file action through a user-initiated journal path: a fresh read-hash check, a durable
    /// reversal action, the restored content, and its settlement. BeginAction cannot be reused because a reversal
    /// is not model-originated.
    /// </summary>
    private Reply UndoAction(Guid commandId, string text, FixtureRun? run)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 2 or > 3 || (parts.Length == 3 && parts[1] != "apply"))
            return new("Use /undo <action-id> to preview, or /undo apply <action-id> to restore.", run);
        var apply = parts.Length == 3;
        if (!Guid.TryParse(parts[apply ? 2 : 1], out var id))
            return new("Use /undo <action-id> to preview, or /undo apply <action-id> to restore.", run);
        var preview = PreviewUndoCore(id);
        if (preview.Action == null) return new(preview.Message, run);
        if (!apply || preview.Status != "Restorable") return new(preview.Message, run);
        if (run == null || run.Steps == 20 || run.Lifecycle is not (RunLifecycle.Running or RunLifecycle.Paused))
            return new("Undo needs the selected active run.", run);
        var undone = preview.Action;
        if (undone.WorkspacePath == null || undone.OriginalText == null || undone.OriginalSha256 == null)
            return new("The action does not record the original content to restore.", run);
        var restoredBytes = Encoding.UTF8.GetBytes(undone.OriginalText);
        var restoredHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(restoredBytes));
        if (!SameHash(restoredHash, undone.OriginalSha256))
            return new("The recorded original content does not match its hash; restore the file externally.", run);

        var actions = (state.Actions ?? []).ToArray();
        var generation = state.Bindings?.GetValueOrDefault(undone.BindingTarget ?? undone.Target)?.Generation
            ?? undone.Generation;
        var reversal = new ToolAction(Guid.NewGuid(), run.Id, undone.Target, generation, undone.AttemptId,
            $"undo {undone.Id:D}", undone.OriginalSha256, Approval: ApprovalDecision.NotRequired,
            WorkspacePath: undone.WorkspacePath, ProposedText: undone.OriginalText,
            OriginalSha256: undone.ExpectedSha256, ReadSha256: undone.ExpectedSha256);
        run = Append(run, "Undo reversal", undone.Operation, undone.BindingTarget ?? undone.Target, actionId: reversal.Id);
        SaveWithStaffing(state with { Run = run, Actions = [.. actions, reversal] });
        File.WriteAllBytes(undone.WorkspacePath, restoredBytes);
        var observed = FileSha256(undone.WorkspacePath);
        if (!SameHash(observed, undone.OriginalSha256))
            throw new InvalidDataException("The restored file does not match its recorded original hash.");
        reversal = reversal with { VerifiedSha256 = observed };
        actions = (state.Actions ?? []).ToArray();
        var settled = Array.FindIndex(actions, item => item.Id == reversal.Id);
        if (settled < 0) throw new InvalidOperationException("The reversal action disappeared before settlement.");
        actions[settled] = reversal;
        run = Append(run, "Tool settled", undone.Operation, undone.BindingTarget ?? undone.Target, actionId: reversal.Id);
        var reply = new Reply($"Restored {undone.WorkspacePath} to SHA-256 {undone.OriginalSha256} as {reversal.Id:D}.", run);
        SaveWithStaffing(state with
        {
            Run = run,
            Actions = actions,
            Receipts = new(state.Receipts) { [commandId] = reply }
        });
        return reply;
    }

    /// <summary>Atomically records model tool calls as approval-gated extension actions; it never invokes an extension.</summary>
    public ToolAction[] StageExtensionToolCalls(Guid attemptId, IReadOnlyList<ExtensionToolIntentBinding> bindings)
    {
        if (bindings.Count is < 1 or > ModelToolProtocol.MaximumCalls)
            throw new ArgumentException("A staged tool intent needs a bounded nonempty call list.", nameof(bindings));
        ModelToolProtocol.ValidateCalls(bindings.Select(binding => binding.Call).ToArray());
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No active run.");
            if (run.Steps >= 20 || run.Lifecycle is not (RunLifecycle.Running or RunLifecycle.Paused))
                throw new InvalidOperationException("Tool intents require an active run.");
            var attempt = (state.Attempts ?? []).SingleOrDefault(item => item.Id == attemptId && item.RunId == run.Id)
                ?? throw new InvalidOperationException("Tool intents require a model attempt from the active run.");
            if (attempt.Outcome != AttemptOutcome.Succeeded || string.IsNullOrWhiteSpace(attempt.RequestId) ||
                attempt.BindingTarget == null ||
                state.Bindings?.GetValueOrDefault(attempt.BindingTarget)?.Generation != attempt.BindingGeneration)
                throw new InvalidOperationException("Tool intents require the current successful model attempt.");

            var calls = attempt.ToolCalls ?? [];
            var definitions = attempt.ToolDefinitions ?? [];
            if (calls.Length != bindings.Count || bindings.Select(item => item.Call.Id).Distinct(StringComparer.Ordinal).Count() != bindings.Count)
                throw new InvalidOperationException("Staged tool intents must cover the model attempt's exact call set.");
            foreach (var binding in bindings)
            {
                var call = calls.SingleOrDefault(item => item.Id == binding.Call.Id);
                if (call != binding.Call || binding.ToolName != call.Name)
                    throw new InvalidOperationException("A staged tool intent does not match the successful model response.");
                var definition = definitions.SingleOrDefault(item => item.Name == binding.ToolName);
                if (definition == null)
                    throw new InvalidOperationException($"Model returned unoffered tool '{binding.ToolName}'.");
                var record = (state.Extensions ?? []).SingleOrDefault(item => item.Manifest.Id == binding.ExtensionId);
                if (record is not { Enabled: true } || record.Manifest.Version != binding.ExtensionVersion)
                    throw new InvalidOperationException($"Tool extension '{binding.ExtensionId}' is disabled or changed version.");
                var pins = PinnedExtensions(run.Id);
                if (!pins.TryGetValue(binding.ExtensionId, out var pinned) ||
                    pinned != Version.Parse(binding.ExtensionVersion))
                    throw new InvalidOperationException($"Tool extension '{binding.ExtensionId}' was not pinned to this run version.");
                var contribution = record.Manifest.Contributions.SingleOrDefault(item =>
                    item.Id == binding.ContributionId && item.Kind == ExtensionContributionKind.Tool && item.ToolName == binding.ToolName);
                if (contribution?.ToolSchema is not { ValueKind: System.Text.Json.JsonValueKind.Object } schema ||
                    contribution.Description != definition.Description || schema.GetRawText() != definition.Parameters.GetRawText())
                    throw new InvalidOperationException($"Tool '{binding.ToolName}' no longer matches its registered contribution schema.");
            }

            var actions = (state.Actions ?? []).ToArray();
            var result = new ToolAction[bindings.Count];
            var added = new List<ToolAction>();
            for (var index = 0; index < bindings.Count; index++)
            {
                var binding = bindings[index];
                var target = $"extension:{binding.ContributionId}";
                var existing = actions.SingleOrDefault(item => item.AttemptId == attempt.Id && item.ToolCallId == binding.Call.Id);
                if (existing != null)
                {
                    if (existing.Target != target || existing.BindingTarget != attempt.BindingTarget ||
                        existing.ExtensionId != binding.ExtensionId || existing.ExtensionVersion != binding.ExtensionVersion ||
                        existing.ContributionId != binding.ContributionId || existing.ToolName != binding.ToolName ||
                        existing.ArgumentsJson != binding.Call.ArgumentsJson)
                        throw new InvalidDataException("A replayed tool intent changed its registered target or arguments.");
                    result[index] = existing;
                    continue;
                }

                var action = new ToolAction(Guid.NewGuid(), run.Id, target, attempt.BindingGeneration, attempt.Id,
                    $"call {binding.ToolName}", "", Approval: ApprovalDecision.Pending,
                    BindingTarget: attempt.BindingTarget, ExtensionId: binding.ExtensionId,
                    ExtensionVersion: binding.ExtensionVersion, ContributionId: binding.ContributionId,
                    ToolCallId: binding.Call.Id, ToolName: binding.ToolName, ArgumentsJson: binding.Call.ArgumentsJson);
                actions = [.. actions, action];
                added.Add(action);
                result[index] = action;
                run = Append(run, "Tool intent", $"{binding.ToolName} · call {binding.Call.Id}",
                    attempt.BindingTarget, requestId: attempt.RequestId, actionId: action.Id);
            }
            if (added.Count > 0) SaveWithStaffing(state with { Run = run, Actions = actions });
            return result;
        }
    }

    public void SettleAction(Guid id, string verifiedSha256)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var actions = (state.Actions ?? []).ToArray();
            var index = Array.FindIndex(actions, action => action.Id == id && action.RunId == run.Id);
            if (index < 0) throw new InvalidOperationException("Unknown tool action.");
            var action = actions[index];
            if (action.ToolCallId != null)
                throw new InvalidOperationException("Extension tool intents cannot be settled as file-hash actions.");
            if (action.Generation != state.Bindings?.GetValueOrDefault(action.BindingTarget ?? action.Target)?.Generation)
                throw new InvalidOperationException("Stale tool action.");
            if (action.Approval is ApprovalDecision.Pending or ApprovalDecision.Denied)
                throw new InvalidOperationException("Tool action was not approved.");
            if (verifiedSha256 != action.ExpectedSha256)
                throw new InvalidDataException("Tool effect does not match its recorded intent.");
            if (action.VerifiedSha256 == verifiedSha256) return;
            actions[index] = action with { VerifiedSha256 = verifiedSha256 };
            Save(state with
            {
                Run = Append(run, "Tool settled", action.Operation, action.Target, actionId: id),
                Actions = actions
            });
        }
    }

    public ToolAction[] ActionsFor(string target)
    {
        lock (gate)
            return (state.Actions ?? []).Where(action => action.RunId == state.Run?.Id && action.Target == target).ToArray();
    }

    /// <summary>Returns one action of the active run, or null when it is unknown.</summary>
    public ToolAction? FindAction(Guid id)
    {
        lock (gate)
            return (state.Actions ?? []).SingleOrDefault(action => action.Id == id && action.RunId == state.Run?.Id);
    }

    /// <summary>Records one approved extension tool intent's durable result or error; an identical replay is a no-op.</summary>
    public ToolAction RecordToolActionResult(Guid actionId, string? resultJson, string? toolError)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var actions = (state.Actions ?? []).ToArray();
            var index = Array.FindIndex(actions, action => action.Id == actionId && action.RunId == run.Id);
            if (index < 0) throw new InvalidOperationException("Unknown tool action.");
            var action = actions[index];
            if (action.ToolCallId == null)
                throw new InvalidOperationException("Only extension tool intents record tool results.");
            if (action.Approval != ApprovalDecision.Allowed)
                throw new InvalidOperationException("Tool action was not approved.");
            if (action.ToolResultJson != null || action.ToolError != null)
            {
                if (action.ToolResultJson == resultJson && action.ToolError == toolError) return action;
                throw new InvalidOperationException("The tool action already recorded a different result.");
            }
            actions[index] = action with { ToolResultJson = resultJson, ToolError = toolError };
            Save(state with
            {
                Run = Append(run, "Tool resolved", $"{action.ToolName} · call {action.ToolCallId}",
                    action.BindingTarget ?? action.Target, actionId: action.Id),
                Actions = actions
            });
            return actions[index];
        }
    }

    /// <summary>Returns the resolved extension tool results recorded for one binding target, in action order.</summary>
    public ToolAction[] ToolResultsFor(string target)
    {
        lock (gate)
            return (state.Actions ?? []).Where(action => action.RunId == state.Run?.Id &&
                (action.BindingTarget ?? action.Target) == target && action.ToolCallId != null &&
                (action.ToolResultJson != null || action.ToolError != null)).ToArray();
    }

    /// <summary>Returns resolved tool results for one target that no model turn has received yet.</summary>
    public ToolAction[] PendingToolResults(string target)
    {
        lock (gate)
            return (state.Actions ?? []).Where(action => action.RunId == state.Run?.Id &&
                (action.BindingTarget ?? action.Target) == target && action.ToolCallId != null &&
                (action.ToolResultJson != null || action.ToolError != null) && action.DeliveredTo == null).ToArray();
    }

    /// <summary>Marks every resolved tool result for one target as delivered to a model attempt.</summary>
    public void MarkToolResultsDelivered(string target, Guid attemptId)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var actions = (state.Actions ?? []).ToArray();
            var changed = false;
            for (var index = 0; index < actions.Length; index++)
            {
                var action = actions[index];
                if (action.RunId != run.Id || (action.BindingTarget ?? action.Target) != target ||
                    action.ToolCallId == null || action.DeliveredTo != null ||
                    (action.ToolResultJson == null && action.ToolError == null)) continue;
                actions[index] = action with { DeliveredTo = attemptId };
                changed = true;
            }
            if (!changed) return;
            Save(state with
            {
                Run = Append(run, "Tool results delivered", $"{target} · attempt {attemptId:D}", target),
                Actions = actions
            });
        }
    }

    /// <summary>Sets one target's sandbox-isolation requirement; Required holds dispatch until a backend is available.</summary>
}
