using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    /// <summary>Replaces the large tool catalog; turns still offer only the definitions they discover.</summary>
    public void SetToolCatalog(IReadOnlyList<ToolCatalogEntry> entries)
    {
        lock (gate)
        {
            var list = entries.ToArray();
            if (list.Any(entry => !ModelToolProtocol.IsValidName(entry.Name) ||
                    string.IsNullOrWhiteSpace(entry.Description) || string.IsNullOrWhiteSpace(entry.Category)) ||
                list.Select(entry => entry.Name).Distinct(StringComparer.Ordinal).Count() != list.Length ||
                list.Any(entry => !IsBoundedSchema(entry.SchemaJson)))
                throw new ArgumentException(
                    "Catalog tools need unique valid names, descriptions, categories, and bounded JSON schema objects.",
                    nameof(entries));
            Save(state with { ToolCatalog = list });
        }
    }

    public ToolCatalogEntry[] ToolCatalog()
    {
        lock (gate) return (state.ToolCatalog ?? []).ToArray();
    }

    public BackgroundJob[] BackgroundJobs()
    {
        lock (gate) return (state.BackgroundJobs ?? []).ToArray();
    }

    /// <summary>On-demand discovery: resolves exactly the requested catalog entries into bounded tool definitions.</summary>
    public ModelToolDefinition[] SelectCatalogTools(IReadOnlyList<string> names)
    {
        lock (gate)
        {
            var catalog = state.ToolCatalog ?? [];
            var definitions = new List<ModelToolDefinition>(names.Count);
            foreach (var name in names)
            {
                var entry = catalog.FirstOrDefault(item => item.Name == name) ??
                    throw new InvalidOperationException(
                        $"Unknown catalog tool '{name}'. Discover tools from the catalog before offering them to a turn.");
                using var document = JsonDocument.Parse(entry.SchemaJson);
                definitions.Add(new ModelToolDefinition(entry.Name, entry.Description, document.RootElement.Clone()));
            }
            _ = ModelToolProtocol.DefinitionBytes(definitions);
            return [.. definitions];
        }
    }

    private static bool IsBoundedSchema(string schemaJson)
    {
        try
        {
            using var document = JsonDocument.Parse(schemaJson, new JsonDocumentOptions { MaxDepth = 32 });
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                Encoding.UTF8.GetByteCount(schemaJson) <= ModelToolProtocol.MaximumDefinitionBytes;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>Starts one background check; its completion is recorded once and links its output.</summary>
    public BackgroundJob StartBackgroundJob(string name)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var job = new BackgroundJob(Guid.NewGuid(), run.Id, name, "running", DateTimeOffset.UtcNow);
            Save(state with
            {
                BackgroundJobs = [.. (state.BackgroundJobs ?? []), job],
                Run = Append(run, "Background job started", $"{name} · {job.Id:D}")
            });
            return job;
        }
    }

    /// <summary>Completes one background job with linked output; an identical completion replays once, never twice.</summary>
    public BackgroundJob CompleteBackgroundJob(Guid jobId, string output)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            var jobs = (state.BackgroundJobs ?? []).ToArray();
            var index = Array.FindIndex(jobs, job => job.Id == jobId && job.RunId == run.Id);
            if (index < 0) throw new InvalidOperationException("Unknown background job.");
            var job = jobs[index];
            var outputHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(output)));
            if (job.Status == "completed")
            {
                if (job.OutputSha256 == outputHash) return job;
                throw new InvalidOperationException("The background job already completed with different output.");
            }
            var bytes = System.Text.Encoding.UTF8.GetBytes(output);
            var outputPath = path + ".job-" + jobId.ToString("N");
            File.WriteAllBytes(outputPath, bytes);
            jobs[index] = job with
            {
                Status = "completed",
                CompletedAt = DateTimeOffset.UtcNow,
                OutputPath = outputPath,
                OutputBytes = bytes.Length,
                OutputSha256 = outputHash
            };
            Save(state with
            {
                BackgroundJobs = jobs,
                Run = Append(run, "Background job completed", $"{job.Name} ({bytes.Length} bytes)")
            });
            return jobs[index];
        }
    }

    /// <summary>Arms opt-in telemetry export.</summary>
    public void SetTelemetryOptIn(bool optIn)
    {
        lock (gate)
        {
            if (state.TelemetryOptIn == optIn) return;
            Save(state with
            {
                TelemetryOptIn = optIn,
                Run = state.Run == null ? null :
                    Append(state.Run, "Telemetry opt-in", optIn ? "enabled" : "disabled")
            });
        }
    }

    /// <summary>The durable per-step call identifier for one tool script step.</summary>
    public static string ToolScriptCallId(Guid scriptId, int stepIndex) => $"script-{scriptId:N}-{stepIndex}";

    /// <summary>Starts a bounded tool script; its steps then stage, get approved or denied, and dispatch
    /// through the same extension-tool boundaries as individual calls.</summary>
}
