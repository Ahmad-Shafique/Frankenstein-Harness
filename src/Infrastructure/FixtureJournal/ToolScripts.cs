using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    public ToolScriptRun StartToolScript(string name, IReadOnlyList<ToolScriptStep> steps)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A tool script needs a name.", nameof(name));
        if (steps.Count is < 1 or > ModelToolProtocol.MaximumCalls)
            throw new ArgumentException($"A tool script carries 1 through {ModelToolProtocol.MaximumCalls} steps.", nameof(steps));
        foreach (var step in steps)
        {
            if (!ModelToolProtocol.IsValidName(step.ToolName))
                throw new ArgumentException("Every script step names a valid registered tool.", nameof(steps));
            try
            {
                using var arguments = JsonDocument.Parse(step.ArgumentsJson, new JsonDocumentOptions { MaxDepth = 32 });
                if (arguments.RootElement.ValueKind != JsonValueKind.Object)
                    throw new ArgumentException($"Script step '{step.ToolName}' arguments must be a JSON object.", nameof(steps));
            }
            catch (JsonException)
            {
                throw new ArgumentException($"Script step '{step.ToolName}' arguments are not valid JSON.", nameof(steps));
            }
            if (Encoding.UTF8.GetByteCount(step.ArgumentsJson) > ModelToolProtocol.MaximumArgumentBytes)
                throw new ArgumentException($"Script step '{step.ToolName}' arguments exceed the argument limit.", nameof(steps));
        }
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (run.Steps >= 20 || run.Lifecycle is not (RunLifecycle.Running or RunLifecycle.Paused))
                throw new InvalidOperationException("Tool scripts require an active run.");
            var script = new ToolScriptRun(Guid.NewGuid(), run.Id, name.Trim(), "running", [.. steps], 0, DateTimeOffset.UtcNow);
            Save(state with
            {
                ToolScripts = [.. (state.ToolScripts ?? []), script],
                Run = Append(run, "Tool script started", $"{script.Name} · {script.Steps.Length} steps")
            });
            return script;
        }
    }

    /// <summary>Stages the script's next step as a pending extension tool intent through the same durable
    /// enabled/pinned/schema boundaries as model-intent staging. A replayed step must match its record.</summary>
    public ToolAction StageToolScriptStep(Guid scriptId, ExtensionToolIntentBinding binding)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var scripts = (state.ToolScripts ?? []).ToArray();
            var scriptIndex = Array.FindIndex(scripts, item => item.Id == scriptId && item.RunId == run.Id);
            if (scriptIndex < 0) throw new InvalidOperationException("Unknown tool script.");
            var script = scripts[scriptIndex];
            if (script.Status != "running")
                throw new InvalidOperationException($"The tool script is {script.Status}; only a running script stages steps.");
            var stepIndex = script.CompletedSteps;
            if (stepIndex >= script.Steps.Length || script.Steps[stepIndex].ToolName != binding.ToolName ||
                script.Steps[stepIndex].ArgumentsJson != binding.Call.ArgumentsJson)
                throw new InvalidOperationException("A staged script step does not match the script's next step.");
            ModelToolProtocol.ValidateCalls([binding.Call]);
            if (binding.Call.Id != ToolScriptCallId(scriptId, stepIndex))
                throw new InvalidOperationException("A staged script step does not carry its durable call identifier.");
            var record = (state.Extensions ?? []).SingleOrDefault(item => item.Manifest.Id == binding.ExtensionId)
                ?? throw new InvalidOperationException($"Tool extension '{binding.ExtensionId}' is not registered.");
            if (record is not { Enabled: true } || record.Manifest.Version != binding.ExtensionVersion)
                throw new InvalidOperationException($"Tool extension '{binding.ExtensionId}' is disabled or changed version.");
            var pins = PinnedExtensions(run.Id);
            if (!pins.TryGetValue(binding.ExtensionId, out var pinned) ||
                pinned != Version.Parse(binding.ExtensionVersion))
                throw new InvalidOperationException($"Tool extension '{binding.ExtensionId}' was not pinned to this run version.");
            var contribution = record.Manifest.Contributions.SingleOrDefault(item =>
                item.Id == binding.ContributionId && item.Kind == ExtensionContributionKind.Tool && item.ToolName == binding.ToolName);
            if (contribution == null)
                throw new InvalidOperationException($"Tool '{binding.ToolName}' is not owned by the registered contribution.");
            var actions = (state.Actions ?? []).ToArray();
            var callId = ToolScriptCallId(scriptId, stepIndex);
            var existing = actions.SingleOrDefault(item => item.AttemptId == scriptId && item.ToolCallId == callId);
            if (existing != null)
            {
                if (existing.Target != $"script:{scriptId:D}" || existing.ExtensionId != binding.ExtensionId ||
                    existing.ExtensionVersion != binding.ExtensionVersion || existing.ContributionId != binding.ContributionId ||
                    existing.ToolName != binding.ToolName || existing.ArgumentsJson != binding.Call.ArgumentsJson)
                    throw new InvalidDataException("A replayed script step changed its registered target or arguments.");
                return existing;
            }
            var action = new ToolAction(Guid.NewGuid(), run.Id, $"script:{scriptId:D}", 0, scriptId,
                $"script step {stepIndex + 1} ({binding.ToolName})", "", Approval: ApprovalDecision.Pending,
                ExtensionId: binding.ExtensionId, ExtensionVersion: binding.ExtensionVersion,
                ContributionId: binding.ContributionId, ToolCallId: callId,
                ToolName: binding.ToolName, ArgumentsJson: binding.Call.ArgumentsJson);
            Save(state with
            {
                Actions = [.. actions, action],
                Run = Append(run, "Script tool intent", $"{binding.ToolName} · step {stepIndex + 1}",
                    $"script:{scriptId:D}", actionId: action.Id)
            });
            return action;
        }
    }

    /// <summary>Advances a script one completed step; completing the last step records completion once.</summary>
    public ToolScriptRun AdvanceToolScript(Guid scriptId)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var scripts = (state.ToolScripts ?? []).ToArray();
            var index = Array.FindIndex(scripts, item => item.Id == scriptId && item.RunId == run.Id);
            if (index < 0) throw new InvalidOperationException("Unknown tool script.");
            var script = scripts[index];
            if (script.Status != "running") return script;
            var stepAction = (state.Actions ?? []).SingleOrDefault(item => item.AttemptId == scriptId &&
                item.ToolCallId == ToolScriptCallId(scriptId, script.CompletedSteps));
            if (stepAction == null || (stepAction.ToolResultJson == null && stepAction.ToolError == null))
                throw new InvalidOperationException("The script's next step has no recorded result yet.");
            scripts[index] = script with { CompletedSteps = script.CompletedSteps + 1 };
            if (scripts[index].CompletedSteps == scripts[index].Steps.Length)
            {
                scripts[index] = scripts[index] with { Status = "completed", FinishedAt = DateTimeOffset.UtcNow };
                Save(state with
                {
                    ToolScripts = scripts,
                    Run = Append(run, "Tool script completed", $"{script.Name} · {script.Steps.Length} steps")
                });
            }
            else
            {
                Save(state with { ToolScripts = scripts });
            }
            return scripts[index];
        }
    }

    /// <summary>Ends a running script as refused or cancelled; its terminal state records once and replays.</summary>
    public ToolScriptRun FinishToolScript(Guid scriptId, string status, string detail)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var scripts = (state.ToolScripts ?? []).ToArray();
            var index = Array.FindIndex(scripts, item => item.Id == scriptId && item.RunId == run.Id);
            if (index < 0) throw new InvalidOperationException("Unknown tool script.");
            var script = scripts[index];
            if (script.Status != "running") return script;
            scripts[index] = script with { Status = status, FinishedAt = DateTimeOffset.UtcNow, Detail = detail };
            Save(state with
            {
                ToolScripts = scripts,
                Run = Append(run, status == "refused" ? "Tool script refused" : "Tool script cancelled",
                    $"{script.Name} · {detail}", $"script:{scriptId:D}")
            });
            return scripts[index];
        }
    }

    public ToolScriptRun[] ToolScripts()
    {
        lock (gate) return (state.ToolScripts ?? []).ToArray();
    }

    /// <summary>Exports opt-in redacted telemetry: counts only, never event or model text.</summary>
    public TelemetryExport ExportTelemetry(string directory)
    {
        lock (gate)
        {
            if (!state.TelemetryOptIn)
                throw new InvalidOperationException("Telemetry export is opt-in; enable it first.");
            var summary = new
            {
                protocol = FixtureProtocol.ClientProtocol,
                events = state.Run?.Events.Length ?? 0,
                attempts = (state.Attempts ?? []).Length,
                actions = (state.Actions ?? []).Length,
                comments = (state.Comments ?? []).Length,
                verdicts = (state.Verdicts ?? []).Length,
                completedJobs = (state.BackgroundJobs ?? []).Count(job => job.Status == "completed")
            };
            var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(summary));
            Directory.CreateDirectory(directory);
            var exportPath = Path.Combine(directory, $"telemetry-{Guid.NewGuid():N}.json");
            File.WriteAllBytes(exportPath, bytes);
            return new TelemetryExport(exportPath, bytes.Length, summary.events, summary.attempts,
                summary.actions, summary.comments, summary.verdicts, summary.completedJobs);
        }
    }

    /// <summary>
    /// A file action is unresolved until its verified effect; an extension tool intent is unresolved while
    /// pending, or approved without a recorded result or error. A denied intent never blocks.
    /// </summary>
}
