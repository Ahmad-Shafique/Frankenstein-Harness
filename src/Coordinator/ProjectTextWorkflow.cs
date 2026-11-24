using System.Text;
using Harness.Core;
using Harness.Infrastructure;

internal static class ProjectTextWorkflow
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static async Task<bool> RunAsync(ProjectContext project, Guid runId, ProjectTextEdit edit, string scratch,
        FixtureJournal journal, CancellationToken cancellationToken,
        Func<ProviderConnection, IModelConnection>? connect = null, string? hold = null)
    {
        var integrationRef = $"refs/heads/harness/run-{runId:N}";
        if (journal.IntegrationCheckpoint() is { Intent: { } intent } checkpoint)
        {
            if (intent.Ref != integrationRef || intent.Previous != project.BaseCommit ||
                !string.Equals(Path.GetDirectoryName(intent.Worktree), Path.TrimEndingDirectorySeparator(scratch),
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The integration intent does not belong to the checked edit.");
            await journal.WaitUntilRunningAsync(cancellationToken);

            if (Directory.Exists(intent.Worktree))
            {
                if (await CodingRun.Git(intent.Worktree, "rev-parse", "HEAD") != intent.Candidate ||
                    await CodingRun.Git(intent.Worktree, "rev-parse", "--path-format=absolute", "--git-common-dir") !=
                    await CodingRun.Git(project.Root, "rev-parse", "--path-format=absolute", "--git-common-dir") ||
                    (await CodingRun.Git(intent.Worktree, "status", "--porcelain")).Length != 0)
                    throw new InvalidDataException("The verification worktree changed.");
            }

            var git = new GitIntegration(project.Root, scratch);
            var mode = checkpoint.Published
                ? await CodingRun.Git(project.Root, "rev-parse", "--verify", intent.Ref) == intent.Candidate
                    ? "observed" : throw new IOException("Published integration ref diverged.")
                : await git.ReconcileAsync(intent);
            journal.MarkIntegrationPublished(intent.Candidate);
            if (Directory.Exists(intent.Worktree))
                await CodingRun.Git(project.Root, "worktree", "remove", "--", intent.Worktree);
            journal.RecordCodingEvent($"recovered integration {intent.Candidate} {mode}");
            return true;
        }

        if (edit.Check is { } check &&
            (!Path.IsPathFullyQualified(check.Executable) || !File.Exists(check.Executable) ||
                (OperatingSystem.IsWindows() && !string.Equals(Path.GetExtension(check.Executable), ".exe", StringComparison.OrdinalIgnoreCase))))
            throw new InvalidDataException("Choose an existing executable by absolute path for the project check.");

        var path = edit.Path.Replace('\\', '/');
        var segments = path.Split('/');
        if (segments.Any(segment => string.IsNullOrEmpty(segment) || segment is "." or ".." ||
            segment.Equals(".git", StringComparison.OrdinalIgnoreCase) || segment.EndsWith('.') ||
            segment.EndsWith(' ') || segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new InvalidDataException("Expected a project-relative file path.");

        var gitPath = ":(literal)" + path;
        var entry = await CodingRun.Git(project.Root, "ls-tree", project.BaseCommit, "--", gitPath);
        if (!(entry.StartsWith("100644 blob ", StringComparison.Ordinal) ||
              entry.StartsWith("100755 blob ", StringComparison.Ordinal)))
            throw new InvalidDataException("Choose a regular tracked file at the selected commit.");

        var run = journal.Snapshot()!;
        TrackedModelTurns? proposalTurns = null;
        ModelRoute? proposalRoute = null;
        var savedAction = journal.ActionsFor("task:edit").SingleOrDefault();
        if (savedAction != null && (savedAction.ProposedText == null || savedAction.OriginalSha256 == null ||
            savedAction.WorkspacePath == null || savedAction.Operation != "apply proposed replacement"))
            throw new InvalidDataException("The previous proposal lacks recovery evidence.");

        if (edit.Instruction != null && savedAction == null)
        {
            var configurations = run.RunProviders is { Length: > 0 } configuredProviders
                ? configuredProviders : throw new InvalidOperationException("Provider unavailable.");
            proposalRoute = run.Models!.Workers![0];
            var bounds = run.ProviderBounds!;
            var providerConnections = configurations.Select(configuration =>
                (connect ?? throw new InvalidOperationException("Provider factory unavailable."))(configuration)).ToArray();
            var catalog = new ModelCatalog();
            var listings = await Task.WhenAll(providerConnections.Select(connection =>
                catalog.LoadAsync(connection, configurations.Single(configuration => configuration.Id == connection.Id).ManualModelIds,
                    cancellationToken)));
            var router = new ModelRouter(catalog, providerConnections, configurations);
            journal.SetRunProviderRoutes(listings.SelectMany(listing => listing.Models).Select(model => model.Route));
            proposalTurns = new TrackedModelTurns(router, journal, bounds,
                "Propose a replacement for the supplied fragment. Return only the exact replacement text without Markdown.");
        }

        await journal.WaitUntilRunningAsync(cancellationToken);
        string? recoveryTree = null;
        if (savedAction == null)
        {
            await CodingRun.Git(project.Root, "update-ref", integrationRef, project.BaseCommit,
                new string('0', project.BaseCommit.Length));
        }
        else
        {
            var folder = journal.Snapshot()!.Events.Single(item => item.Text.StartsWith("started edit ", StringComparison.Ordinal))
                .Text.Split(' ', 4)[3];
            recoveryTree = Path.GetFullPath(folder);
            if (!string.Equals(Path.GetDirectoryName(recoveryTree), Path.TrimEndingDirectorySeparator(scratch),
                    StringComparison.OrdinalIgnoreCase) ||
                await CodingRun.Git(recoveryTree, "rev-parse", "HEAD") != project.BaseCommit ||
                await CodingRun.Git(project.Root, "rev-parse", "--verify", integrationRef) != project.BaseCommit ||
                await CodingRun.Git(recoveryTree, "rev-parse", "--path-format=absolute", "--git-common-dir") !=
                    await CodingRun.Git(project.Root, "rev-parse", "--path-format=absolute", "--git-common-dir"))
                throw new InvalidDataException("The proposal worktree or integration ref changed.");
        }
        Directory.CreateDirectory(scratch);
        var runner = new CodingRun(project.Root, scratch, integrationRef, 1);
        byte[]? expected = null;
        var task = new CodingTask(new("edit", $"Edit {path}", [], "Verify the exact replacement in the candidate"),
            async (tree, waitWithoutSlot) =>
            {
                var target = ResolveFile(tree, segments);
                var bytes = await File.ReadAllBytesAsync(target, cancellationToken);
                if (savedAction != null)
                {
                    if (!string.Equals(target, savedAction.WorkspacePath, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The proposal file path changed.");
                    await VerifyScopeAsync(tree);
                    var hash = Hash(bytes);
                    var alreadyWritten = hash == savedAction.ExpectedSha256;
                    if (!alreadyWritten && hash != savedAction.OriginalSha256)
                        throw new InvalidDataException("The interrupted proposal file changed.");
                    await waitWithoutSlot(() => journal.WaitForApprovalAsync(savedAction.Id, cancellationToken));
                    expected = alreadyWritten ? bytes : Replace(bytes, savedAction.ProposedText!);
                    if (Hash(expected) != savedAction.ExpectedSha256)
                        throw new InvalidDataException("The recovered bytes do not match the proposal.");
                    if (!alreadyWritten) await File.WriteAllBytesAsync(target, expected, cancellationToken);
                    journal.SettleAction(savedAction.Id, Hash(await File.ReadAllBytesAsync(target, cancellationToken)));
                    journal.RecordCodingEvent($"recovered proposal {savedAction.Id} {(alreadyWritten ? "observed" : "written")}");
                    return;
                }
                _ = Replace(bytes, edit.Before);
                var replacement = edit.After;
                string? requestId = null;
                if (proposalTurns != null)
                {
                    var input = System.Text.Json.JsonSerializer.Serialize(new
                    {
                        path, fragment = edit.Before, instruction = edit.Instruction, requiredText = edit.RequiredText
                    });
                    var compact = CompactJson.Serialize(new
                    {
                        path,
                        fragment = edit.Before,
                        instruction = edit.Instruction,
                        requiredText = edit.RequiredText
                    });
                    var (route, turn) = await proposalTurns.TurnAsync(proposalRoute!, input, "worker", "edit",
                        cancellationToken, _ => compact, waitWithoutSlot: waitWithoutSlot,
                        configuredFallback: run.Models?.Fallbacks?.Worker);
                    journal.RecordCodingEvent($"model edit {route.ConnectionId} {route.ModelId} {turn.RequestId}");
                    replacement = turn.Text;
                    if (!replacement.Contains(edit.RequiredText!, StringComparison.Ordinal) ||
                        replacement == edit.Before || replacement.Contains('\0'))
                        throw new InvalidDataException("The proposal did not meet the replacement requirement.");
                    requestId = turn.RequestId;
                }
                expected = Replace(bytes, replacement);
                ToolAction? action = null;
                if (requestId != null)
                {
                    var expectedHash = Hash(expected);
                    action = journal.BeginAction("task:edit", requestId, "apply proposed replacement", expectedHash,
                        target, requireApproval: true, proposedText: replacement, originalSha256: Hash(bytes),
                        readSha256: Hash(bytes));
                    await waitWithoutSlot(() => journal.WaitForApprovalAsync(action.Id, cancellationToken));
                }
                await VerifyScopeAsync(tree);
                if (Hash(await File.ReadAllBytesAsync(target, cancellationToken)) != Hash(bytes))
                    throw new InvalidDataException("The target changed while waiting for approval.");
                await File.WriteAllBytesAsync(target, expected, cancellationToken);
                if (action != null)
                {
                    var observed = await File.ReadAllBytesAsync(target, cancellationToken);
                    journal.SettleAction(action.Id,
                        Hash(observed));
                }
            },
            async tree =>
            {
                if (expected == null || !(await File.ReadAllBytesAsync(ResolveFile(tree, segments), cancellationToken))
                    .AsSpan().SequenceEqual(expected))
                    return false;
                if (edit.Check == null) return true;

                var revision = await CodingRun.Git(tree, "rev-parse", "HEAD");
                await journal.WaitUntilRunningAsync(cancellationToken);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromMinutes(2));
                try
                {
                    var start = SupervisedProcess.StartInfo(edit.Check.Executable, tree, edit.Check.Arguments);
                    var result = await SupervisedProcess.RunAsync(start, timeout.Token);
                    journal.RecordCodingEvent($"project check {revision} exit {result.ExitCode}");
                    return result.ExitCode == 0;
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    journal.RecordCodingEvent($"project check {revision} timed out");
                    return false;
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    journal.RecordCodingEvent($"project check {revision} did not start");
                    return false;
                }
            });

        return await runner.ExecuteAsync([task], message => journal.RecordCodingEvent(message),
            resumedTask: recoveryTree == null ? null : "edit", resumedTree: recoveryTree,
            beforeFinalPublish: async intent =>
            {
                journal.RecordIntegrationIntent(intent);
                if (hold == "--hold-before-ref") await Task.Delay(Timeout.Infinite, cancellationToken);
            },
            afterFinalPublish: async intent =>
            {
                if (hold == "--hold-after-ref")
                {
                    journal.RecordCodingEvent("integration ref updated");
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                journal.MarkIntegrationPublished(intent.Candidate);
            },
            checkpoint: () => journal.WaitUntilRunningAsync(cancellationToken), journal: journal,
            retainInterruptedWorktree: () => cancellationToken.IsCancellationRequested &&
                journal.Snapshot()?.Lifecycle != RunLifecycle.Cancelled &&
                journal.ActionsFor("task:edit").Length > 0,
            cancellationToken: cancellationToken);

        async Task VerifyScopeAsync(string tree)
        {
            var otherChanges = await CodingRun.Git(tree, "status", "--porcelain", "--", ".", ":(exclude,literal)" + path);
            if (otherChanges.Length != 0) throw new InvalidDataException("The proposal worktree has unrelated changes.");
        }

        byte[] Replace(byte[] source, string replacement)
        {
            string text;
            try { text = Utf8.GetString(source); }
            catch (DecoderFallbackException) { throw new InvalidDataException("Choose a UTF-8 text file."); }
            var offset = text.IndexOf(edit.Before, StringComparison.Ordinal);
            if (offset < 0 || text.IndexOf(edit.Before, offset + 1, StringComparison.Ordinal) >= 0 || text.Contains('\0'))
                throw new InvalidDataException("The selected text must occur exactly once in the UTF-8 source.");
            return Utf8.GetBytes(text[..offset] + replacement + text[(offset + edit.Before.Length)..]);
        }

        static string Hash(byte[] source) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(source));
    }

    private static string ResolveFile(string tree, string[] segments)
    {
        var current = tree;
        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("The selected file traverses a link.");
        }
        return current;
    }
}
