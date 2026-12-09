using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    private sealed record FixtureComparisonInput(ComparisonSpec Spec, ModelRoute RouteA, ModelRoute RouteB,
        ModelPriceRevision? PriceA, ModelPriceRevision? PriceB);

    private async Task<Reply> ExecuteHandoffAsync(SlowCommand operation, Command command, string? clientToken,
        CancellationToken cancellationToken)
    {
        var parts = operation.Text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        var action = parts.Length > 1 ? parts[1] : "";
        if (action is not ("export" or "inspect" or "preview"))
            return new("Use /handoff export <directory>, /handoff inspect <directory>, or /handoff preview.", operation.CapturedRun);
        HandoffExportStage? stage = null;
        string? target = null;
        var promoted = false;
        try
        {
            if (action == "preview")
            {
                var snapshot = DeserializeSnapshot(operation.SnapshotBytes);
                var preview = await RunHandoff.PreviewAsync(snapshot, path, cancellationToken);
                lock (gate)
                {
                    if (clientToken != null) ClientForToken(clientToken);
                    if (ExpectedRunChanged(command, state.Run) || state.Run?.Id != operation.CapturedRun?.Id)
                        return new("The selected run changed while the handoff preview was running; retry the preview.", state.Run);
                }
                return new($"Handoff preview for run {preview.RunId:D} ({preview.Lifecycle}): " +
                    $"{preview.Artifacts.Length} artifacts and {preview.Files.Length} files would be exported. " +
                    $"Redactions: {string.Join(", ", preview.Redactions)}. Export with /handoff export <directory>.", operation.CapturedRun);
            }
            if (parts.Length != 3) return new($"Use /handoff {action} <directory>.", operation.CapturedRun);
            target = ResolveLocalPath(parts[2]);
            if (action == "inspect")
            {
                var report = await RunHandoff.InspectAsync(target, cancellationToken);
                lock (gate)
                {
                    if (clientToken != null) ClientForToken(clientToken);
                    if (ExpectedRunChanged(command, state.Run))
                        return new("The selected run changed while the handoff was inspected; retry the inspection.", state.Run);
                }
                return new(DescribeHandoff(report), operation.CapturedRun, Handoff: report);
            }

            var exportSnapshot = DeserializeSnapshot(operation.SnapshotBytes);
            stage = await RunHandoff.PrepareExportAsync(exportSnapshot, path, target, cancellationToken);
            lock (gate)
            {
                if (clientToken != null) ClientForToken(clientToken);
                if (state.Receipts.TryGetValue(command.Id, out var saved)) return saved;
                if (stateRevision != operation.StateRevision || state.Run?.Id != operation.CapturedRun?.Id ||
                    ExpectedRunChanged(command, state.Run))
                    return new("Journal state changed while the handoff was being prepared; retry the export.", state.Run);
                cancellationToken.ThrowIfCancellationRequested();
                var manifest = RunHandoff.PromoteExport(stage);
                promoted = true;
                var exported = new Reply($"Handoff exported to {Path.GetFullPath(target)}: {manifest.Files.Length} files, " +
                    $"{manifest.Artifacts.Length} artifacts. Redactions: {string.Join(", ", manifest.Redactions)}.", state.Run);
                Save(state with { Receipts = new(state.Receipts) { [command.Id] = exported } });
                return exported;
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            if (promoted)
                return new($"Handoff bundle is complete and inspectable at {Path.GetFullPath(target!)} but its journal receipt could not be saved: " +
                    $"{error.Message} The bundle was left intact; inspect it and choose a new empty target for another export.", operation.CapturedRun);
            return new($"Handoff {action} failed: {error.Message}", operation.CapturedRun);
        }
        finally
        {
            if (stage != null) RunHandoff.DiscardExportStage(stage.StagingDirectory);
        }
    }

    private async Task<Reply> ExecuteFixtureComparisonAsync(SlowCommand operation, Command command,
        string? clientToken, CancellationToken cancellationToken)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("HARNESS_FIXTURE_COMPARE"), "1", StringComparison.Ordinal))
            return new("SIMULATED fixture-only comparison is disabled; set HARNESS_FIXTURE_COMPARE=1 to enable this test path.", operation.CapturedRun);

        var input = operation.ComparisonInput!;
        var scratch = Path.Combine(Path.GetTempPath(), "hcmp-" + Guid.NewGuid().ToString("N"));
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var report = await Task.Run(() => MarkComparisonSimulated(ModelComparisonRunner.Run(input.Spec, scratch,
                reserveTokensPerTrial: 500, (route, trialIndex, worktree) =>
                {
                    var price = route == input.RouteA ? input.PriceA : input.PriceB;
                    var hasFixture = File.Exists(Path.Combine(worktree, "people.csv")) || Directory.Exists(worktree);
                    var accepted = hasFixture && !(route == input.RouteB && trialIndex == 2);
                    decimal? cost = price == null ? null : (price.InputPerMillion + price.OutputPerMillion) * 0.00025m;
                    return new ModelComparisonRunner.TrialOutcome(accepted, route == input.RouteA ? 120 : 95,
                        accepted ? 0 : 1, 0, 500, cost, price?.Currency ?? "USD",
                        price == null ? "unknown" : "configured-price",
                        accepted ? null : "simulated trial rejection");
                }, cancellationToken)), CancellationToken.None);
            cancellationToken.ThrowIfCancellationRequested();
            lock (gate)
            {
                if (clientToken != null) ClientForToken(clientToken);
                if (state.Receipts.TryGetValue(command.Id, out var saved)) return saved;
                if (!SameFixtureComparisonBasis(operation.CapturedRun, operation.Project, input, state) || ExpectedRunChanged(command, state.Run))
                    return new("Journal state changed while the fixture comparison was running; retry the comparison.", state.Run);
                var updatedRun = state.Run == null ? null : Append(state.Run, "Model comparison recorded",
                    $"{report.Spec.Name} · {report.Trials.Length} trials · leader {report.Leader}");
                var reply = new Reply($"{SimulatedComparisonMarker}{Environment.NewLine}{report.FormatText()}", updatedRun,
                    Comparison: report);
                Save(state with
                {
                    Run = updatedRun,
                    Comparisons = [.. state.Comparisons ?? [], report],
                    Receipts = new(state.Receipts) { [command.Id] = reply }
                });
                return reply;
            }
        }
        finally
        {
            try { if (Directory.Exists(scratch)) Directory.Delete(scratch, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private FixtureComparisonInput? PrepareFixtureComparison(State snapshot, string text, out Reply? reply)
    {
        var run = snapshot.Run;
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 3 or > 5)
        {
            reply = new("Use /compare-fixture <connectionA>/<modelA> <connectionB>/<modelB> [trials] [token-cap].", run);
            return null;
        }

        ModelRoute[] routes =
        [
            .. fixtureRoutes,
            .. (snapshot.ProviderCatalogs ?? []).SelectMany(entry => entry.Snapshot?.Models ?? []).Select(model => model.Route),
            .. (snapshot.Providers ?? []).SelectMany(provider => (provider.ManualModelIds ?? [])
                .Select(id => new ModelRoute(provider.Id, id)))
        ];
        var routeA = routes.FirstOrDefault(route => $"{route.ConnectionId}/{route.ModelId}" == parts[1]);
        var routeB = routes.FirstOrDefault(route => $"{route.ConnectionId}/{route.ModelId}" == parts[2]);
        if (routeA == null || routeB == null || routeA == routeB)
        {
            reply = new("Choose two distinct configured model routes from /models for /compare-fixture.", run);
            return null;
        }
        var trials = 2;
        if (parts.Length >= 4 && (!int.TryParse(parts[3], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out trials) || trials is < 1 or > 10))
        {
            reply = new("Trials per route must be an integer from 1 through 10.", run);
            return null;
        }
        long tokenCap = 4000;
        if (parts.Length == 5 && (!long.TryParse(parts[4], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out tokenCap) || tokenCap < 100))
        {
            reply = new("Token cap must be an integer >= 100.", run);
            return null;
        }
        var project = snapshot.Project;
        if (project == null)
        {
            reply = new("Select a Git project first before running /compare-fixture.", run);
            return null;
        }
        var spec = new ComparisonSpec($"compare-{routeA.ConnectionId}-vs-{routeB.ConnectionId}", "worker",
            project.BaseCommit, project.Root, "fixture worktree verification", [routeA, routeB], trials, tokenCap);
        reply = null;
        return new(spec, routeA, routeB,
            (snapshot.PriceRevisions ?? []).Where(price => price.Route == routeA).OrderByDescending(price => price.Revision).FirstOrDefault(),
            (snapshot.PriceRevisions ?? []).Where(price => price.Route == routeB).OrderByDescending(price => price.Revision).FirstOrDefault());
    }

    private bool SameFixtureComparisonBasis(FixtureRun? capturedRun, ProjectContext? capturedProject,
        FixtureComparisonInput input, State current)
    {
        if (capturedRun?.Id != current.Run?.Id || capturedRun?.Lifecycle != current.Run?.Lifecycle ||
            !Equals(capturedProject, current.Project))
            return false;
        var currentRoutes = Routes();
        if (!currentRoutes.Contains(input.RouteA) || !currentRoutes.Contains(input.RouteB)) return false;
        var currentPriceA = (current.PriceRevisions ?? []).Where(price => price.Route == input.RouteA)
            .OrderByDescending(price => price.Revision).FirstOrDefault();
        var currentPriceB = (current.PriceRevisions ?? []).Where(price => price.Route == input.RouteB)
            .OrderByDescending(price => price.Revision).FirstOrDefault();
        return Equals(input.PriceA, currentPriceA) && Equals(input.PriceB, currentPriceB);
    }
}
