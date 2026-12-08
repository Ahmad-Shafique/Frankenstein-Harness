using Harness.Core;
using Harness.Providers;
using System.Net.Sockets;

// An unhandled exception prints only the first line of its message, which hid the
// cause of multi-line Git failures. Report the complete failure and fail through the exit code.
try
{
    if (args is ["--extension-endpoint", var endpointMode, var endpointLog])
    {
        await ExtensionHostContracts.ServeAsync(endpointMode, endpointLog);
        return;
    }

    if (args is ["--process-fixture", var processFixtureMode, var processFixturePidPath])
    {
        await RemoteAdapterContracts.RunProcessFixtureAsync(processFixtureMode, processFixturePidPath);
        return;
    }

    if (args is ["--audit-static"])
    {
        AuditStaticContracts.Run(Check);
        return;
    }

    if (args is ["--contract-diagnostic-fixture"])
    {
        Check(false, "diagnostic primary assertion\nfull diagnostic detail line");
        Check(true, "independent assertion ran after the failure");
        return;
    }

    if (args is ["--extension-host", var extensionDirectory])
    {
        await ExtensionHostContracts.RunAsync(extensionDirectory, Check);
        return;
    }

    if (args is ["--provider-crash-server", var state, var pipe])
    {
        await DeepSeekContracts.RunCrashServerAsync(state, pipe);
        return;
    }

    if (args is ["--candidate-repair", var candidateRepairFixture])
    {
        await CodingRunContracts.RunAsync(candidateRepairFixture, Check);
        return;
    }

    if (args is ["--project-candidate-repair", var projectRepairFixture])
    {
        await ProjectCandidateRepairContracts.RunAsync(projectRepairFixture, Check);
        return;
    }

    if (args is ["--task-publication-crash", var recoveryState, var recoveryPipe, var recoveryBoundary])
    {
        await ProjectRecoveryContracts.ServePublicationFixtureAsync(recoveryState, recoveryPipe, recoveryBoundary, default);
        return;
    }

    if (args is ["--context-window-rejection", var contextRepository])
    {
        await DeepSeekContracts.VerifyContextWindowRejectionAsync(contextRepository, Check);
        return;
    }

    if (args is ["--provider-secrets", var providerConfigurationDirectory])
    {
        await DeepSeekContracts.VerifyConfigurationAsync(providerConfigurationDirectory, Check);
        return;
    }

    if (args is ["--provider-run", var providerRepository])
    {
        await DeepSeekContracts.VerifyRunAsync(providerRepository, Check);
        return;
    }

    if (args is ["--zai-provider", var zaiProviderDirectory])
    {
        await ZaiContracts.RunAsync(zaiProviderDirectory, Check);
        return;
    }

    if (args is ["--model-tool-calls", var toolCallDirectory])
    {
        await ModelToolCallContracts.RunAsync(toolCallDirectory, Check);
        return;
    }

    if (args is ["--extension-tools", var extensionToolDirectory])
    {
        await ExtensionToolContracts.RunAsync(extensionToolDirectory, Check);
        return;
    }

    if (args is ["--comments", var commentDirectory])
    {
        CommentContracts.Run(commentDirectory, Check);
        return;
    }

    if (args is ["--permissions", var permissionDirectory])
    {
        PermissionContracts.Run(permissionDirectory, Check);
        return;
    }

    if (args is ["--artifacts", var artifactDirectory])
    {
        await ArtifactContracts.RunAsync(artifactDirectory, Check);
        return;
    }

    if (args is ["--handoff", var handoffDirectory])
    {
        await HandoffContracts.RunAsync(handoffDirectory, Check);
        return;
    }

    if (args is ["--git-changes", var gitChangesDirectory])
    {
        GitChangesContracts.Run(gitChangesDirectory, Check);
        return;
    }

    if (args is ["--doctor", var doctorDirectory])
    {
        ReadinessContracts.Run(doctorDirectory, Check);
        return;
    }

    if (args is ["--m4-contracts"])
    {
        M4ContractsCheck.Run(null, Check);
        return;
    }

    if (args is ["--m4-contracts", var m4ContractsRoot])
    {
        M4ContractsCheck.Run(m4ContractsRoot, Check);
        return;
    }

    if (args is ["--m4-threads"])
    {
        M4ThreadStateContracts.Run(null, null, Check);
        return;
    }

    if (args is ["--m4-threads", var m4ThreadsDirectory])
    {
        M4ThreadStateContracts.Run(m4ThreadsDirectory, null, Check);
        return;
    }

    if (args is ["--m4-reading"])
    {
        M4ReadingContracts.Run(null, null, Check);
        return;
    }

    if (args is ["--m4-reading", var m4ReadingDirectory])
    {
        M4ReadingContracts.Run(m4ReadingDirectory, null, Check);
        return;
    }

    if (args is ["--m4-environments"])
    {
        M4EnvironmentRegistryCheck.Run(null, Check);
        return;
    }

    if (args is ["--m4-environments", var m4EnvironmentsRoot])
    {
        M4EnvironmentRegistryCheck.Run(m4EnvironmentsRoot, Check);
        return;
    }

    if (args is ["--m4-local-gateway"])
    {
        await M4LocalGatewayContracts.RunAsync(Check);
        return;
    }

    if (args is ["--fixture-journal-concurrency"])
    {
        FixtureJournalConcurrencyContracts.Run(Path.GetTempPath(), Check);
        return;
    }

    if (args is ["--sessions", var sessionsDirectory])
    {
        await SessionContracts.RunAsync(sessionsDirectory, Check);
        return;
    }

    if (args is ["--explain", var explainDirectory])
    {
        await DecisionExplanationContracts.RunAsync(explainDirectory, Check);
        return;
    }

    if (args is ["--supervisor-s01", var s01Directory])
    {
        SupervisorContracts.RunS01(s01Directory, Check);
        return;
    }

    if (args is ["--supervisor-s02", var s02Directory])
    {
        SupervisorContracts.RunS02(s02Directory, Check);
        return;
    }

    if (args is ["--supervisor-s03", var s03Directory])
    {
        SupervisorContracts.RunS03(s03Directory, Check);
        return;
    }

    if (args is ["--supervisor-s04", var s04Directory])
    {
        SupervisorContracts.RunS04(s04Directory, Check);
        return;
    }

    if (args is ["--remote-adapters", var remoteDirectory])
    {
        RemoteAdapterContracts.Run(remoteDirectory, Check);
        return;
    }

    if (args is ["--ssh-live", var liveSshDir, var sshEndpoint, var sshPortText, var sshKeyPath, var sshWorkDir, var sshExePath])
    {
        RemoteAdapterContracts.RunLiveSsh(liveSshDir, sshEndpoint, int.Parse(sshPortText), sshKeyPath, sshWorkDir, sshExePath, Check);
        return;
    }

    if (args is ["--goal-review", var goalReviewDirectory])
    {
        GoalReviewContracts.Run(goalReviewDirectory, Check);
        return;
    }

    if (args is ["--workflows", var workflowDirectory])
    {
        WorkflowContracts.Run(workflowDirectory, Check);
        return;
    }

    if (args is ["--session-search", var searchDirectory])
    {
        SessionSearchContracts.Run(searchDirectory, Check);
        return;
    }

    if (args is ["--isolation", var isolationDirectory])
    {
        IsolationContracts.Run(isolationDirectory, Check);
        return;
    }

    if (args is ["--sandbox-execution", var sandboxDirectory])
    {
        await SandboxExecutionContracts.RunAsync(sandboxDirectory, Check);
        return;
    }

    if (args is ["--sandbox-policy", var sandboxPolicyDirectory])
    {
        await SandboxExecutionContracts.RunPolicyAsync(sandboxPolicyDirectory, Check);
        return;
    }

    if (args is ["--sandbox-live", var sandboxLiveDirectory])
    {
        await SandboxExecutionContracts.RunLiveAsync(sandboxLiveDirectory, Check);
        return;
    }

    if (args is ["--goal-judge", var goalJudgeDirectory])
    {
        await GoalJudgeContracts.RunAsync(goalJudgeDirectory, Check);
        return;
    }

    if (args is ["--tool-results", var toolResultDirectory])
    {
        await ToolResultContracts.RunAsync(toolResultDirectory, Check);
        return;
    }

    if (args is ["--assistance", var assistanceDirectory])
    {
        AssistanceContracts.Run(assistanceDirectory, Check);
        return;
    }

    if (args is ["--assistance-runtime", var assistanceRuntimeDirectory])
    {
        AssistanceScopeContracts.Run(assistanceRuntimeDirectory, Check);
        return;
    }

    if (args is ["--clients", var clientDirectory])
    {
        ClientContracts.Run(clientDirectory, Check);
        return;
    }

    if (args is ["--tool-catalog", var catalogDirectory])
    {
        await CatalogContracts.RunAsync(catalogDirectory, Check);
        return;
    }

    if (args is ["--background-jobs", var backgroundJobDirectory])
    {
        CatalogContracts.VerifyBackgroundJobs(backgroundJobDirectory, Check);
        return;
    }

    if (args is ["--telemetry", var telemetryDirectory])
    {
        CatalogContracts.VerifyTelemetry(telemetryDirectory, Check);
        return;
    }

    if (args is ["--tool-scripts", var toolScriptDirectory])
    {
        await ToolScriptContracts.RunAsync(toolScriptDirectory, Check);
        return;
    }

    if (args is ["--provider-reconnection", var providerReconnectionDirectory])
    {
        await ProviderReconnectionContracts.RunAsync(providerReconnectionDirectory, Check);
        return;
    }

    if (args is ["--cache-warming", var cacheWarmingDirectory])
    {
        await CacheWarmingContracts.RunAsync(cacheWarmingDirectory, Check);
        return;
    }

    if (args is ["--proposals", var proposalsDirectory])
    {
        await ProposalContracts.RunAsync(proposalsDirectory, Check);
        return;
    }

    if (args is ["--critical-policy", var journalDirectory])
    {
        QueueContracts.Run(Check);
        StaffingContracts.Run(Check);
        StaffingContracts.VerifyOwnership(Path.Combine(journalDirectory, "staffing"), Check);
        UsageContracts.Run(journalDirectory, Check);
        return;
    }

    if (args is ["--project-planning", var projectJournalDirectory, var projectRepository])
    {
        await StaffingContracts.VerifyProjectPlanningAsync(projectJournalDirectory, projectRepository, Check);
        return;
    }

    if (args is ["--task-effort", var effortJournalDirectory])
    {
        StaffingContracts.VerifyRemainingEffortUpdates(effortJournalDirectory, Check);
        return;
    }

    if (args is ["--policy-publication-recovery", var policyRecoveryDirectory])
    {
        await ProjectRecoveryContracts.VerifyPolicyChangeDuringPublicationAsync(policyRecoveryDirectory, Check);
        return;
    }

    if (args is ["--project-recovery", var recoveryRepository, var recoveryDirectory])
    {
        await ProjectRecoveryContracts.VerifyFinalCheckPathAsync(recoveryRepository, recoveryDirectory, Check);
        return;
    }

    if (args is ["--publication-interruption", var repository, var directory])
    {
        await ProjectRecoveryContracts.VerifyPublicationInterruptionAsync(repository, directory, Check);
        return;
    }

    AuditStaticContracts.Run(Check);

    var catalog = new ModelCatalog();
    var left = new FixtureConnection("left");
    var right = new FixtureConnection("right");
    var snapshots = await Task.WhenAll(catalog.RefreshAsync(left), catalog.RefreshAsync(right));
    Check(snapshots.All(snapshot => snapshot.Models.Count == 2), "pagination");
    var shared = snapshots.Select(snapshot => snapshot.Models.Single(entry => entry.DisplayName == "Shared")).ToArray();
    Check(shared.Select(entry => entry.Route).Distinct().Count() == 2, "connection-scoped identity");
    var route = shared[1].Route;
    IModelConnection routedConnection = new[] { left, right }.Single(connection => connection.Id == route.ConnectionId);
    var turn = await routedConnection.TurnAsync(route.ModelId, "hello", default);
    Check(turn.Text == "right/standard: hello", "exact fixture turn");
    right.FailSecondPage = true;
    try
    {
        await catalog.RefreshAsync(right);
        throw new Exception("Expected the second page to fail.");
    }
    catch (IOException)
    {
        Check(ReferenceEquals(snapshots[1], catalog.Get(right.Id)), "failed refresh preserves snapshot");
    }

    await DeepSeekContracts.RunAsync(Check);
    await M4LocalGatewayContracts.RunAsync(Check);
    await ZaiContracts.RunAsync(Path.Combine(Path.GetTempPath(), $"harness-zai-contract-{Guid.NewGuid():N}"), Check);
    await ModelToolCallContracts.RunAsync(Path.Combine(Path.GetTempPath(), $"harness-model-tool-calls-{Guid.NewGuid():N}"), Check);
    await ExtensionToolContracts.RunAsync(Path.Combine(Path.GetTempPath(), $"harness-extension-tools-{Guid.NewGuid():N}"), Check);
    await ContractDiagnosticContracts.RunAsync(Check);
    FixtureJournalCompatibilityContracts.Run(Check);
    await ModelContextContracts.RunAsync(Path.Combine(Path.GetTempPath(), $"harness-context-contract-{Guid.NewGuid():N}"), Check);
    await ModelCapabilityContracts.RunAsync(Path.Combine(Path.GetTempPath(), $"harness-capability-contract-{Guid.NewGuid():N}"), Check);
    ModelProfileContracts.Run(Path.Combine(Path.GetTempPath(), $"harness-profile-contract-{Guid.NewGuid():N}"), Check);
    ExtensionCommandContracts.Run(Path.Combine(Path.GetTempPath(), $"harness-extension-contract-{Guid.NewGuid():N}"), Check);
    ExtensionRegistryContracts.Run(Check);
    try
    {
        await ProviderFactoryContracts.RunAsync(Path.Combine(Path.GetTempPath(), $"harness-provider-factory-{Guid.NewGuid():N}"), Check);
    }
    catch (Exception error) when (IsSocketPermissionDenied(error))
    {
        Console.WriteLine("SKIP provider-factory coordinator IPC: this environment denies local socket binding.");
    }
    catch (Exception error)
    {
        ContractCheckResults.Unexpected("provider-factory", error);
    }
    await ExtensionHostContracts.RunAsync(Path.Combine(Path.GetTempPath(), $"harness-extension-host-{Guid.NewGuid():N}"), Check);
    QueueContracts.Run(Check);
    StaffingContracts.Run(Check);
    await StaffingContracts.VerifyProviderConcurrencyAsync(Check);
    StaffingContracts.VerifyPreRunWorkerControls(
        Path.Combine(Path.GetTempPath(), $"harness-pre-run-workers-{Guid.NewGuid():N}"), Check);
    StaffingContracts.VerifyRemainingEffortUpdates(
        Path.Combine(Path.GetTempPath(), $"harness-task-effort-{Guid.NewGuid():N}"), Check);
    FixtureJournalConcurrencyContracts.Run(Path.GetTempPath(), Check);
    if (args is [var fixture])
    {
        await GitContracts.RunAsync(fixture, Check);
        await CodingRunContracts.RunAsync(fixture, Check);
        await ProjectRecoveryContracts.RunAsync(fixture, Check);
        await DeepSeekContracts.VerifyRunAsync(fixture, Check);
        await DeepSeekContracts.VerifyRunAsync(fixture, Check, manual: true);
        await DeepSeekContracts.VerifyContextWindowRejectionAsync(fixture, Check);
        await DeepSeekContracts.VerifyCancellationAsync(fixture, Check);
        await DeepSeekContracts.VerifyDispatchCrashAsync(fixture, Check);
        await DeepSeekContracts.VerifyProposalAsync(Path.GetDirectoryName(fixture)!, Check);
        await DeepSeekContracts.VerifyConfigurationAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "provider-contract"), Check);
        await DeepSeekContracts.VerifyStartupDiscoveryAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "provider-startup"), Check);
        UsageContracts.Run(Path.Combine(Path.GetDirectoryName(fixture)!, "usage-contract"), Check);
        CommentContracts.Run(Path.Combine(Path.GetDirectoryName(fixture)!, "comment-contract"), Check);
        PermissionContracts.Run(Path.Combine(Path.GetDirectoryName(fixture)!, "permission-contract"), Check);
        await ArtifactContracts.RunAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "artifact-contract"), Check);
        await HandoffContracts.RunAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "handoff-contract"), Check);
        GitChangesContracts.Run(Path.Combine(Path.GetDirectoryName(fixture)!, "git-changes-contract"), Check);
        ReadinessContracts.Run(Path.Combine(Path.GetDirectoryName(fixture)!, "doctor-contract"), Check);
        await SessionContracts.RunAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "session-contract"), Check);
        await DecisionExplanationContracts.RunAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "explain-contract"), Check);
        SupervisorContracts.RunS01(Path.Combine(Path.GetDirectoryName(fixture)!, "supervisor-s01"), Check);
        SupervisorContracts.RunS02(Path.Combine(Path.GetDirectoryName(fixture)!, "supervisor-s02"), Check);
        SupervisorContracts.RunS03(Path.Combine(Path.GetDirectoryName(fixture)!, "supervisor-s03"), Check);
        SupervisorContracts.RunS04(Path.Combine(Path.GetDirectoryName(fixture)!, "supervisor-s04"), Check);
        RemoteAdapterContracts.Run(Path.Combine(Path.GetDirectoryName(fixture)!, "remote-adapters"), Check);
        GoalReviewContracts.Run(Path.Combine(Path.GetDirectoryName(fixture)!, "goal-review-contract"), Check);
        WorkflowContracts.Run(Path.Combine(Path.GetDirectoryName(fixture)!, "workflow-contract"), Check);
        SessionSearchContracts.Run(Path.Combine(Path.GetDirectoryName(fixture)!, "session-search-contract"), Check);
        IsolationContracts.Run(Path.Combine(Path.GetDirectoryName(fixture)!, "isolation-contract"), Check);
        await SandboxExecutionContracts.RunAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "sandbox-execution-contract"), Check);
        await GoalJudgeContracts.RunAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "goal-judge-contract"), Check);
        await ProviderReconnectionContracts.RunAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "provider-reconnection-contract"), Check);
        await CacheWarmingContracts.RunAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "cache-warming-contract"), Check);
        await ProposalContracts.RunAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "proposal-contract"), Check);
        await ToolResultContracts.RunAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "tool-result-contract"), Check);
        AssistanceContracts.Run(Path.Combine(Path.GetDirectoryName(fixture)!, "assistance-contract"), Check);
        AssistanceScopeContracts.Run(Path.Combine(Path.GetDirectoryName(fixture)!, "assistance-scope-contract"), Check);
        ClientContracts.Run(Path.Combine(Path.GetDirectoryName(fixture)!, "client-contract"), Check);
        await CatalogContracts.RunAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "catalog-contract"), Check);
        await ToolScriptContracts.RunAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "tool-script-contract"), Check);
        StaffingContracts.VerifyOwnership(Path.Combine(Path.GetDirectoryName(fixture)!, "staffing-contract"), Check);
        StaffingContracts.VerifyProgress(Path.Combine(Path.GetDirectoryName(fixture)!, "staffing-progress"), Check);
        await StaffingContracts.VerifyPlannerFenceAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "planner-fence"), Check);
        await StaffingContracts.VerifyProjectPlanningAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "project-planning"), fixture, Check);
        await ProjectCandidateRepairContracts.RunAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "project-candidate-repair"), Check);
    }
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    Environment.ExitCode = 1;
}
finally
{
    TestProcess.CleanupOwnedFiles();
    ContractCheckResults.ReportFailures();
}

static void Check(bool passed, string name)
{
    ContractCheckResults.Record(passed, name);
}

static bool IsSocketPermissionDenied(Exception error)
{
    if (error is SocketException { SocketErrorCode: SocketError.AccessDenied }) return true;
    if (error is AggregateException aggregate && aggregate.InnerExceptions.Any(IsSocketPermissionDenied)) return true;
    return error.InnerException != null && IsSocketPermissionDenied(error.InnerException);
}
