using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed record ConformanceResult(string Check, bool Passed, string Detail);

/// <summary>
/// Local conformance check for an extension manifest: registration rules, the initialize handshake, and a
/// working answer for every contribution the manifest declares. `Coordinator extension-conformance` runs it.
/// </summary>
public static class ExtensionConformance
{
    public static async Task<IReadOnlyList<ConformanceResult>> RunAsync(string manifestPath, TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var bound = timeout ?? TimeSpan.FromSeconds(15);
        var results = new List<ConformanceResult>();
        ExtensionManifest manifest;
        try
        {
            manifest = ExtensionRuntime.ReadManifest(manifestPath);
            results.Add(new("manifest parses", true, $"{manifest.Id} {manifest.Version}"));
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            results.Add(new("manifest parses", false, error.Message));
            return results;
        }
        var registration = new ExtensionRegistry().Register(manifest);
        results.Add(new("registration accepts the manifest", registration.Accepted, registration.Message ?? "accepted"));
        if (!registration.Accepted) return results;
        var unsupported = ExtensionRuntime.UnsupportedContributions(manifest);
        if (unsupported.Count > 0)
        {
            results.Add(new("coordinator dispatches declared contribution types", false,
                $"The coordinator does not dispatch {string.Join(", ", unsupported)} contributions yet."));
            return results;
        }
        if (manifest.Executable == null)
        {
            results.Add(new("executable declared", manifest.Contributions.All(item => item.Kind == ExtensionContributionKind.Panel),
                "Only panel contributions need no executable."));
            return results;
        }
        using var process = new ExtensionProcess(manifest.Id, manifest.Executable, manifest.Arguments ?? [],
            Path.GetDirectoryName(Path.GetFullPath(manifestPath)), bound);
        try
        {
            _ = await process.CallAsync("initialize", null, cancellationToken);
            results.Add(new("initialize handshake", true, $"host API {ExtensionContract.HostApiVersion}"));
        }
        catch (Exception error) when (error is ExtensionProcessException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            results.Add(new("initialize handshake", false, error.Message));
            return results;
        }
        foreach (var contribution in manifest.Contributions)
        {
            try
            {
                var answered = await ProbeAsync(process, contribution, cancellationToken);
                results.Add(new($"{contribution.Kind} {contribution.Name} answers", answered,
                    answered ? "answered" : "The reply is missing the expected field."));
            }
            catch (Exception error) when (error is ExtensionProcessException or OperationCanceledException or JsonException or InvalidOperationException)
            {
                results.Add(new($"{contribution.Kind} {contribution.Name} answers", false, error.Message));
            }
        }
        return results;
    }

    private static async Task<bool> ProbeAsync(ExtensionProcess process, ExtensionContribution contribution,
        CancellationToken cancellationToken)
    {
        switch (contribution.Kind)
        {
            case ExtensionContributionKind.Command:
                return (await process.CallAsync("command.execute", new { contributionId = contribution.Id, text = "conformance" },
                    cancellationToken))["message"]?.GetValue<string>() is { Length: > 0 };
            case ExtensionContributionKind.Provider:
                return (await process.CallAsync("provider.list", new { connectionId = "conformance" }, cancellationToken))
                    ["models"]?.AsArray() is { Count: > 0 };
            case ExtensionContributionKind.Skill:
                return (await process.CallAsync("skill.read", new { contributionId = contribution.Id }, cancellationToken))
                    ["markdown"]?.GetValue<string>() is { Length: > 0 };
            case ExtensionContributionKind.Hook:
                return (await process.CallAsync("hook.run", new { contributionId = contribution.Id, eventName = "conformance" },
                    cancellationToken))["message"]?.GetValue<string>() is { Length: > 0 };
            case ExtensionContributionKind.Tool when ModelToolProtocol.IsValidName(contribution.ToolName) &&
                contribution.ToolSchema is { ValueKind: System.Text.Json.JsonValueKind.Object } &&
                !string.IsNullOrWhiteSpace(contribution.Description):
                _ = ModelToolProtocol.DefinitionBytes([new ModelToolDefinition(contribution.ToolName!, contribution.Description!,
                    contribution.ToolSchema.Value.Clone())]);
                return true;
            default:
                return false;
        }
    }

    public static string Report(IReadOnlyList<ConformanceResult> results)
    {
        var text = string.Join(Environment.NewLine, results.Select(result =>
            $"{(result.Passed ? "PASS" : "FAIL")} {result.Check} · {result.Detail}"));
        return $"{text}{Environment.NewLine}{(results.All(result => result.Passed) ? "COMPATIBLE" : "INCOMPATIBLE")}";
    }

    public static int ExitCode(IReadOnlyList<ConformanceResult> results) => results.All(result => result.Passed) ? 0 : 1;
}
