using Harness.Core;
using Harness.Providers;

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
        using var concurrencyTemp = new ContractTempDirectory("fixture-journal-concurrency-");
        FixtureJournalConcurrencyContracts.Run(concurrencyTemp.Path, Check);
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

    string? csvFixture = args is [var fixture] ? fixture : null;
    await ContractSuiteScenarios.RunDefaultAsync(Check, csvFixture);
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
