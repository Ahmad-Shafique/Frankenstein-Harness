using Harness.Core;
using Harness.Providers;
using System.Net.Sockets;

/// <summary>Single source for the default and positional CSV contract suites.</summary>
internal static class ContractSuiteScenarios
{
    public static async Task RunDefaultAsync(Action<bool, string> check, string? csvFixture = null)
    {
        try
        {
            await RunDefaultCoreAsync(check, csvFixture);
        }
        finally
        {
            TestProcess.CleanupOwnedFiles();
        }
    }

    private static async Task RunDefaultCoreAsync(Action<bool, string> check, string? csvFixture)
    {
        using var root = new ContractTempDirectory("harness-contract-default-");
        var temp = root.Path;

        AuditStaticContracts.Run(check);

        var catalog = new ModelCatalog();
        var left = new FixtureConnection("left");
        var right = new FixtureConnection("right");
        var snapshots = await Task.WhenAll(catalog.RefreshAsync(left), catalog.RefreshAsync(right));
        check(snapshots.All(snapshot => snapshot.Models.Count == 2), "pagination");
        var shared = snapshots.Select(snapshot => snapshot.Models.Single(entry => entry.DisplayName == "Shared")).ToArray();
        check(shared.Select(entry => entry.Route).Distinct().Count() == 2, "connection-scoped identity");
        var route = shared[1].Route;
        IModelConnection routedConnection = new[] { left, right }.Single(connection => connection.Id == route.ConnectionId);
        var turn = await routedConnection.TurnAsync(route.ModelId, "hello", default);
        check(turn.Text == "right/standard: hello", "exact fixture turn");
        right.FailSecondPage = true;
        try
        {
            await catalog.RefreshAsync(right);
            throw new Exception("Expected the second page to fail.");
        }
        catch (IOException)
        {
            check(ReferenceEquals(snapshots[1], catalog.Get(right.Id)), "failed refresh preserves snapshot");
        }

        await DeepSeekContracts.RunAsync(check);
        await M4LocalGatewayContracts.RunAsync(check);
        await ZaiContracts.RunAsync(Path.Combine(temp, "zai-contract"), check);
        await ModelToolCallContracts.RunAsync(Path.Combine(temp, "model-tool-calls"), check);
        await ExtensionToolContracts.RunAsync(Path.Combine(temp, "extension-tools"), check);
        await ContractDiagnosticContracts.RunAsync(check);
        FixtureJournalCompatibilityContracts.Run(check);
        await ModelContextContracts.RunAsync(Path.Combine(temp, "context-contract"), check);
        await ModelCapabilityContracts.RunAsync(Path.Combine(temp, "capability-contract"), check);
        ModelProfileContracts.Run(Path.Combine(temp, "profile-contract"), check);
        ExtensionCommandContracts.Run(Path.Combine(temp, "extension-contract"), check);
        ExtensionRegistryContracts.Run(check);
        try
        {
            await ProviderFactoryContracts.RunAsync(Path.Combine(temp, "provider-factory"), check);
        }
        catch (Exception error) when (IsSocketPermissionDenied(error))
        {
            Console.WriteLine("SKIP provider-factory coordinator IPC: this environment denies local socket binding.");
        }
        catch (Exception error)
        {
            check(false, $"provider-factory unexpected exception: {error}");
        }
        await ExtensionHostContracts.RunAsync(Path.Combine(temp, "extension-host"), check);
        QueueContracts.Run(check);
        StaffingContracts.Run(check);
        await StaffingContracts.VerifyProviderConcurrencyAsync(check);
        StaffingContracts.VerifyPreRunWorkerControls(Path.Combine(temp, "pre-run-workers"), check);
        StaffingContracts.VerifyRemainingEffortUpdates(Path.Combine(temp, "task-effort"), check);
        FixtureJournalConcurrencyContracts.Run(temp, check);

        if (csvFixture != null)
            await RunCsvAsync(csvFixture, check);
    }

    public static async Task RunCsvAsync(string fixture, Action<bool, string> check)
    {
        try
        {
            await RunCsvCoreAsync(fixture, check);
        }
        finally
        {
            TestProcess.CleanupOwnedFiles();
        }
    }

    private static async Task RunCsvCoreAsync(string fixture, Action<bool, string> check)
    {
        var fixtureDirectory = Path.GetDirectoryName(fixture)
            ?? throw new ArgumentException("The CSV fixture must have a parent directory.", nameof(fixture));

        await GitContracts.RunAsync(fixture, check);
        await CodingRunContracts.RunAsync(fixture, check);
        await ProjectRecoveryContracts.RunAsync(fixture, check);
        await DeepSeekContracts.VerifyRunAsync(fixture, check);
        await DeepSeekContracts.VerifyRunAsync(fixture, check, manual: true);
        await DeepSeekContracts.VerifyContextWindowRejectionAsync(fixture, check);
        await DeepSeekContracts.VerifyCancellationAsync(fixture, check);
        await DeepSeekContracts.VerifyDispatchCrashAsync(fixture, check);
        await DeepSeekContracts.VerifyProposalAsync(fixtureDirectory, check);
        await DeepSeekContracts.VerifyConfigurationAsync(Path.Combine(fixtureDirectory, "provider-contract"), check);
        await DeepSeekContracts.VerifyStartupDiscoveryAsync(Path.Combine(fixtureDirectory, "provider-startup"), check);
        UsageContracts.Run(Path.Combine(fixtureDirectory, "usage-contract"), check);
        CommentContracts.Run(Path.Combine(fixtureDirectory, "comment-contract"), check);
        PermissionContracts.Run(Path.Combine(fixtureDirectory, "permission-contract"), check);
        await ArtifactContracts.RunAsync(Path.Combine(fixtureDirectory, "artifact-contract"), check);
        await HandoffContracts.RunAsync(Path.Combine(fixtureDirectory, "handoff-contract"), check);
        GitChangesContracts.Run(Path.Combine(fixtureDirectory, "git-changes-contract"), check);
        ReadinessContracts.Run(Path.Combine(fixtureDirectory, "doctor-contract"), check);
        await SessionContracts.RunAsync(Path.Combine(fixtureDirectory, "session-contract"), check);
        await DecisionExplanationContracts.RunAsync(Path.Combine(fixtureDirectory, "explain-contract"), check);
        SupervisorContracts.RunS01(Path.Combine(fixtureDirectory, "supervisor-s01"), check);
        SupervisorContracts.RunS02(Path.Combine(fixtureDirectory, "supervisor-s02"), check);
        SupervisorContracts.RunS03(Path.Combine(fixtureDirectory, "supervisor-s03"), check);
        SupervisorContracts.RunS04(Path.Combine(fixtureDirectory, "supervisor-s04"), check);
        RemoteAdapterContracts.Run(Path.Combine(fixtureDirectory, "remote-adapters"), check);
        GoalReviewContracts.Run(Path.Combine(fixtureDirectory, "goal-review-contract"), check);
        WorkflowContracts.Run(Path.Combine(fixtureDirectory, "workflow-contract"), check);
        SessionSearchContracts.Run(Path.Combine(fixtureDirectory, "session-search-contract"), check);
        IsolationContracts.Run(Path.Combine(fixtureDirectory, "isolation-contract"), check);
        await SandboxExecutionContracts.RunAsync(Path.Combine(fixtureDirectory, "sandbox-execution-contract"), check);
        await GoalJudgeContracts.RunAsync(Path.Combine(fixtureDirectory, "goal-judge-contract"), check);
        await ProviderReconnectionContracts.RunAsync(Path.Combine(fixtureDirectory, "provider-reconnection-contract"), check);
        await CacheWarmingContracts.RunAsync(Path.Combine(fixtureDirectory, "cache-warming-contract"), check);
        await ProposalContracts.RunAsync(Path.Combine(fixtureDirectory, "proposal-contract"), check);
        await ToolResultContracts.RunAsync(Path.Combine(fixtureDirectory, "tool-result-contract"), check);
        AssistanceContracts.Run(Path.Combine(fixtureDirectory, "assistance-contract"), check);
        AssistanceScopeContracts.Run(Path.Combine(fixtureDirectory, "assistance-scope-contract"), check);
        ClientContracts.Run(Path.Combine(fixtureDirectory, "client-contract"), check);
        await CatalogContracts.RunAsync(Path.Combine(fixtureDirectory, "catalog-contract"), check);
        await ToolScriptContracts.RunAsync(Path.Combine(fixtureDirectory, "tool-script-contract"), check);
        StaffingContracts.VerifyOwnership(Path.Combine(fixtureDirectory, "staffing-contract"), check);
        StaffingContracts.VerifyProgress(Path.Combine(fixtureDirectory, "staffing-progress"), check);
        await StaffingContracts.VerifyPlannerFenceAsync(Path.Combine(fixtureDirectory, "planner-fence"), check);
        await StaffingContracts.VerifyProjectPlanningAsync(Path.Combine(fixtureDirectory, "project-planning"), fixture, check);
        await ProjectCandidateRepairContracts.RunAsync(Path.Combine(fixtureDirectory, "project-candidate-repair"), check);
    }

    private static bool IsSocketPermissionDenied(Exception error)
    {
        if (error is SocketException { SocketErrorCode: SocketError.AccessDenied }) return true;
        if (error is AggregateException aggregate && aggregate.InnerExceptions.Any(IsSocketPermissionDenied)) return true;
        return error.InnerException != null && IsSocketPermissionDenied(error.InnerException);
    }
}
