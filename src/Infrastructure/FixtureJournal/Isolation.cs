using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    public void SetTaskIsolation(string target, IsolationRequirement requirement)
    {
        if (!Enum.IsDefined(requirement)) throw new ArgumentOutOfRangeException(nameof(requirement));
        lock (gate)
        {
            var requirements = new Dictionary<string, IsolationRequirement>(
                state.IsolationRequirements ?? [], StringComparer.Ordinal);
            if (requirement == IsolationRequirement.None) requirements.Remove(target);
            else requirements[target] = requirement;
            Save(state with { IsolationRequirements = requirements });
        }
    }

    /// <summary>Records one explicitly discovered sandbox backend and its missing prerequisites; a
    /// transition from available to unavailable is a durable event because required-isolation targets
    /// are held again from that point.</summary>
    public void RecordSandboxBackend(SandboxBackend backend)
    {
        lock (gate)
        {
            var backends = (state.SandboxBackends ?? []).ToList();
            var previous = backends.FirstOrDefault(item => item.Id == backend.Id);
            backends.RemoveAll(item => item.Id == backend.Id);
            backends.Add(backend);
            var run = state.Run;
            if (previous is { Available: true } && !backend.Available && run != null)
                run = Append(run, "Sandbox backend unavailable",
                    $"{backend.Id} is no longer available (missing: {string.Join(", ", backend.MissingPrerequisites)}); required-isolation targets are held.", null);
            if (run != null)
                run = Append(run, "Sandbox backend discovered",
                    backend.Available
                        ? $"{backend.Id} available for {backend.Configuration ?? "the selected image"}."
                        : $"{backend.Id} unavailable (missing: {string.Join(", ", backend.MissingPrerequisites)}).",
                    null);
            Save(state with { SandboxBackends = [.. backends], Run = run });
        }
    }

    public Reply RecordSandboxDiscovery(Guid commandId, SandboxBackend backend)
    {
        lock (gate)
        {
            if (state.Receipts.TryGetValue(commandId, out var saved)) return saved;
            var backends = (state.SandboxBackends ?? []).ToList();
            var previous = backends.FirstOrDefault(item => item.Id == backend.Id);
            backends.RemoveAll(item => item.Id == backend.Id);
            backends.Add(backend);
            var run = state.Run;
            if (run != null && previous is { Available: true } && !backend.Available)
                run = Append(run, "Sandbox backend unavailable",
                    $"{backend.Id} is no longer available (missing: {string.Join(", ", backend.MissingPrerequisites)}); required-isolation targets are held.", null);
            if (run != null)
                run = Append(run, "Sandbox backend discovered",
                    backend.Available
                        ? $"{backend.Id} available for {backend.Configuration ?? "the selected image"}."
                        : $"{backend.Id} unavailable (missing: {string.Join(", ", backend.MissingPrerequisites)}).",
                    null);
            var reply = new Reply(backend.Available
                ? $"Docker sandbox is available for image {backend.Configuration}."
                : $"Docker sandbox is unavailable: {string.Join("; ", backend.MissingPrerequisites)}.", run);
            Save(state with
            {
                SandboxBackends = [.. backends], Run = run,
                Receipts = new(state.Receipts) { [commandId] = reply }
            });
            return reply;
        }
    }

    public void RecordSandboxHold(string target, string reason)
    {
        lock (gate)
        {
            if (state.Run is not { } run) return;
            var previous = run.Events.LastOrDefault(item => item.Kind == "Task held" && item.Target == target);
            if (previous?.Text == reason) return;
            Save(state with { Run = Append(run, "Task held", reason, target) });
        }
    }

    public void RecordSandboxExecutionUnavailable(string target, SandboxBackend backend)
    {
        lock (gate)
        {
            var backends = (state.SandboxBackends ?? []).ToList();
            backends.RemoveAll(item => item.Id == backend.Id);
            backends.Add(backend);
            var run = state.Run;
            if (run != null)
            {
                run = Append(run, "Sandbox backend unavailable",
                    $"{backend.Id} became unavailable during {target} (missing: {string.Join(", ", backend.MissingPrerequisites)}).", target);
                if ((state.IsolationRequirements ?? []).GetValueOrDefault(target, IsolationRequirement.None) == IsolationRequirement.Required)
                {
                    var reason = $"isolation is required for {target} but {backend.Id} disappeared: {string.Join("; ", backend.MissingPrerequisites)}";
                    run = Append(run, "Task held", reason, target);
                }
            }
            Save(state with { SandboxBackends = [.. backends], Run = run });
        }
    }

    public SandboxBackend[] SandboxBackends()
    {
        lock (gate) return (state.SandboxBackends ?? []).ToArray();
    }

    public Dictionary<string, IsolationRequirement> IsolationRequirements()
    {
        lock (gate) return new(state.IsolationRequirements ?? [], StringComparer.Ordinal);
    }

    public string? TaskIsolationHoldReason(string target, string? image)
    {
        lock (gate)
        {
            if ((state.IsolationRequirements ?? []).GetValueOrDefault(target, IsolationRequirement.None) != IsolationRequirement.Required)
                return null;
            if (string.IsNullOrWhiteSpace(image))
                return $"isolation is required for {target} but the execution check has no sandbox image";
            var backend = (state.SandboxBackends ?? []).FirstOrDefault(item => item.Id == "docker");
            if (backend is not { Available: true }) return IsolationHoldReason(target);
            if (backend.Configuration != null && !string.Equals(backend.Configuration, image, StringComparison.Ordinal))
                return $"isolation is required for {target} but Docker image {image} was not explicitly discovered";
            return null;
        }
    }

    /// <summary>Returns the hold reason when a target requires isolation and no discovered backend is available.</summary>
    private string? IsolationHoldReason(string target)
    {
        var requirement = (state.IsolationRequirements ?? []).GetValueOrDefault(target, IsolationRequirement.None);
        if (requirement != IsolationRequirement.Required) return null;
        var backends = (state.SandboxBackends ?? []).ToArray();
        if (backends.Any(backend => backend.Available)) return null;
        var missing = backends.Length == 0 ? "none discovered" :
            string.Join("; ", backends.Select(backend =>
                $"{backend.Id} (missing: {string.Join(", ", backend.MissingPrerequisites)})"));
        return $"isolation is required for {target} but no sandbox backend is available ({missing})";
    }

    /// <summary>
    /// Assistance sessions: opt-in per-run browser/desktop tool sessions with scoped references,
    /// navigation generations, and user takeover of interactive control.
    /// </summary>
}
