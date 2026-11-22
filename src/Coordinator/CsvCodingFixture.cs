using System.Security.Cryptography;
using System.Text;
using Harness.Core;
using Harness.Providers;
using Harness.Infrastructure;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;

internal static class CsvCodingFixture
{
    private const string Planner = "fixture-planner";
    private const string PlannerAlt = "fixture-planner-alt";
    private const string Repair = "fixture-repair";
    private const string Format = "fixture-format";
    private const string Export = "fixture-export";
    private const string Import = "fixture-import";
    private const string Successor = "fixture-successor";
    private const string Reviewer = "fixture-review";
    private const string ReviewerAlt = "fixture-review-alt";

    public static ModelRoute[] AvailableRoutes(bool projectLaunch) =>
        (projectLaunch
            ? new[] { Planner, PlannerAlt, Repair, Format, Export, Import, Successor, Reviewer, ReviewerAlt }
            : [Planner, Repair, Format, Export, Import, Successor, Reviewer, ReviewerAlt])
        .Select(connection => new ModelRoute(connection, "shared")).ToArray();

    public static async Task<int> RunAsync(string repository, string scratch, bool regress,
        FixtureJournal? journal = null, CancellationToken cancellationToken = default, bool rejectReview = false,
        bool resume = false, string? hold = null, ProjectContext? project = null, Guid? runId = null,
        Func<ProviderConnection, IModelConnection>? connect = null, bool steeringTest = false)
    {
        Task Checkpoint() => journal?.WaitUntilRunningAsync(cancellationToken) ?? Task.CompletedTask;
        await Checkpoint();
        string CurrentGoal() => journal?.Snapshot()?.Goal ?? "Verify a CSV round trip";
        const string header = "id,name";
        var integrationRef = runId is { } id ? $"refs/heads/harness/run-{id:N}" : "refs/heads/harness/csv-fixture";
        void Report(string message)
        {
            Console.WriteLine(message);
            journal?.RecordCodingEvent(message);
        }
        if (resume && journal!.IntegrationCheckpoint() is { Intent: { } intent } finalCheckpoint)
        {
            if (intent.Ref != integrationRef || !string.Equals(Path.GetDirectoryName(intent.Worktree),
                    Path.TrimEndingDirectorySeparator(scratch), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Integration checkpoint does not belong to the fixture.");
            try
            {
                var git = new GitIntegration(repository, scratch);
                var mode = finalCheckpoint.Published
                    ? await CodingRun.Git(repository, "rev-parse", "--verify", integrationRef) == intent.Candidate
                        ? "observed" : throw new IOException("Published integration ref diverged.")
                    : await git.ReconcileAsync(intent);
                journal.MarkIntegrationPublished(intent.Candidate);
                if (Directory.Exists(intent.Worktree))
                {
                    if (await CodingRun.Git(intent.Worktree, "rev-parse", "HEAD") != intent.Candidate ||
                        await CodingRun.Git(intent.Worktree, "rev-parse", "--path-format=absolute", "--git-common-dir") !=
                        await CodingRun.Git(repository, "rev-parse", "--path-format=absolute", "--git-common-dir"))
                        throw new IOException("Integration worktree changed.");
                    await CodingRun.Git(repository, "worktree", "remove", "--", intent.Worktree);
                }
                Report($"recovered integration {intent.Candidate} {mode}");
                if (!journal.Snapshot()!.Events.Any(entry => entry.Text == $"integrated roundtrip {intent.Candidate}"))
                    Report($"integrated roundtrip {intent.Candidate}");
                if (!journal.Snapshot()!.Events.Any(entry => entry.Text == $"accepted {intent.Candidate}"))
                    Report($"accepted {intent.Candidate}");
                await RemoveWorkerPinsAsync();
                return 0;
            }
            catch (IOException error)
            {
                Report($"recovery blocked: {error.Message}");
                return 4;
            }
        }

        var expected = new PlannedTask[]
        {
            new("format", "Write the shared CSV format", [], "Verify the format schema", EstimatedMinutes: 5),
            new("export", "Write the exporter schema", ["format"], "Verify exporter compatibility", EstimatedMinutes: 10),
            new("import", "Write the importer schema", ["format"], "Verify importer compatibility", EstimatedMinutes: 10),
            new("roundtrip", "Verify combined CSV", ["export", "import"], "CSV round trip", EstimatedMinutes: 5)
        };
        string PlannerReply(string input)
        {
            using var json = JsonDocument.Parse(input);
            var error = json.RootElement.GetProperty("validationError").GetString();
            if (error == null)
                return JsonSerializer.Serialize(new[] { expected[0] with { Prerequisites = ["missing"] } });
            if (!error.Contains("Unknown prerequisite missing", StringComparison.Ordinal))
                throw new InvalidDataException("Planner did not receive the validation feedback.");
            return JsonSerializer.Serialize(expected);
        }
        var planner = new ScriptedConnection(Planner, "shared", PlannerReply);
        var repairPlanner = new ScriptedConnection(Repair, "shared", input =>
        {
            using var json = JsonDocument.Parse(input);
            var context = json.RootElement;
            if (context.GetProperty("goal").GetString() != CurrentGoal() ||
                context.GetProperty("validationError").GetString()?.Contains("Unknown prerequisite missing",
                    StringComparison.Ordinal) != true ||
                steeringTest && !context.GetProperty("direction").EnumerateArray().Any(message =>
                    message.GetProperty("Text").GetString() == "Preserve quoted fields."))
                throw new InvalidDataException("Replacement planner did not receive the goal, feedback, and direction.");
            return JsonSerializer.Serialize(expected);
        });
        var formatWorker = new ScriptedConnection(Format, "shared", input =>
        {
            using var json = JsonDocument.Parse(input);
            if (json.RootElement.GetProperty("task").GetProperty("Id").GetString() != "format")
                throw new InvalidDataException("Queued worker assignment lost the format task.");
            return header;
        }, new(5, 2, "synthetic fixture"));
        var exportWorker = new ScriptedConnection(Export, "shared", input =>
        {
            using var json = JsonDocument.Parse(input);
            var repair = json.RootElement.GetProperty("repair");
            if (repair.ValueKind == JsonValueKind.Object &&
                (repair.GetProperty("reason").GetString() != "task acceptance check failed" ||
                 repair.GetProperty("failedCandidate").GetString() is not { Length: 40 or 64 }))
                throw new InvalidDataException("Exporter repair omitted its failure reason or candidate identity.");
            return header;
        }, new(5, 2, "synthetic fixture"));
        var importWorker = new ScriptedConnection(Import, "shared", input =>
        {
            using var json = JsonDocument.Parse(input);
            var context = json.RootElement;
            if (context.GetProperty("direction").GetString() != "Keep the column order." ||
                context.GetProperty("format").GetString() != header)
                throw new InvalidDataException("Importer did not receive the accepted format and its direction.");
            var repair = context.TryGetProperty("repair", out var repairContext)
                ? repairContext : default;
            if (repair.ValueKind == JsonValueKind.Object &&
                (repair.GetProperty("reason").GetString() != "task acceptance check failed" ||
                 repair.GetProperty("failedCandidate").GetString() is not { Length: 40 or 64 }))
                throw new InvalidDataException("Importer repair omitted its failure reason or candidate identity.");
            return regress ? "name,id" : header;
        });
        var successor = new ScriptedConnection(Successor, "shared", input =>
        {
            using var json = JsonDocument.Parse(input);
            var context = json.RootElement;
            if (context.GetProperty("draft").GetString() != header ||
                context.GetProperty("direction").GetString() != "Keep the column order." ||
                context.GetProperty("completedActionIds").GetArrayLength() != 1 ||
                context.GetProperty("pendingActionIds").GetArrayLength() != 0)
                throw new InvalidDataException("Successor did not receive the draft and pending direction.");
            return header;
        });
        var reviewer = new ScriptedConnection(Reviewer, "shared", ReviewReply);
        var alternateReviewer = new ScriptedConnection(ReviewerAlt, "shared", ReviewReply);
        string ReviewReply(string input)
        {
            using var json = JsonDocument.Parse(input);
            var request = json.RootElement;
            var revision = request.GetProperty("revision").GetString();
            if (revision?.Length is not (40 or 64) ||
                request.GetProperty("combinedFormat").EnumerateArray().Any(item => item.GetString() != header))
                throw new InvalidDataException("Review input lacks the verified candidate and combined format.");
            return rejectReview ? "reject" : "approve";
        }
        IModelConnection[] connections = [planner, repairPlanner, formatWorker, exportWorker, importWorker, successor, reviewer, alternateReviewer];
        if (runId != null) connections = [.. connections, new ScriptedConnection(PlannerAlt, "shared", PlannerReply)];
        var run = journal?.Snapshot();
        var profile = run?.Models;
        var live = run?.RunProviders != null;
        var bounds = live ? run!.ProviderBounds ?? throw new InvalidOperationException("Provider request bounds are missing.") : null;
        if (run?.RunProviders is { } providers)
            connections = providers.Select(connect ?? throw new InvalidOperationException("Provider factory unavailable.")).ToArray();
        var catalog = new ModelCatalog();
        var snapshots = await Task.WhenAll(connections.Select(connection => catalog.LoadAsync(connection,
            run?.RunProviders?.FirstOrDefault(provider => provider.Id == connection.Id)?.ManualModelIds, cancellationToken)));
        var routes = snapshots.SelectMany(snapshot => snapshot.Models).Select(model => model.Route).ToArray();
        if (live)
        {
            journal!.SetRunProviderRoutes(routes);
        }
        else
        {
            journal?.SetCatalog(routes);
        }
        var router = new ModelRouter(catalog, connections, run?.RunProviders);
        var turns = new TrackedModelTurns(router, journal, bounds);
        var planned = resume
            ? journal!.SavedPlan() ?? throw new InvalidOperationException("No durable CSV plan.")
            : await ModelPlanner.PlanAsync(turns, profile?.Planner ?? new(planner.Id, "shared"), CurrentGoal,
            proposed =>
            {
                if (proposed.Length != expected.Length || expected.Any(required =>
                    !proposed.Any(task => task.Id == required.Id &&
                        task.Prerequisites.ToHashSet(StringComparer.Ordinal).SetEquals(required.Prerequisites))))
                    throw new ArgumentException("The CSV plan must preserve the format and round-trip dependencies.");
            }, Report, () => journal?.Pending("planner") ?? [],
            journal == null || live || !steeringTest ? null : async () =>
            {
                await WaitForDirectionAsync("planner");
            }, cancellationToken, () => journal?.Snapshot(),
            (basis, plan, messages, request) => journal!.TryAcceptPlan(basis, plan, messages, request),
            fallbackRoute: profile?.Fallbacks?.Planner);

        string? resumedTree = null;
        ToolAction? interrupted = null;
        var recoveredCandidates = new Dictionary<string, string>(StringComparer.Ordinal);
        var publications = resume ? journal!.TaskPublications() : [];
        if (publications.Length > 0)
        {
            var completed = new HashSet<string>(StringComparer.Ordinal) { "format" };
            var events = journal!.Snapshot()!.Events;
            var previous = journal.FormatCheckpoint().Intent?.Candidate ??
                events.LastOrDefault(entry => entry.Text.StartsWith("integrated format ", StringComparison.Ordinal))?.Text.Split(' ')[2] ??
                throw new InvalidDataException("Task publication requires a format checkpoint.");
            // Older journals can have an accepted exporter recorded only in the event stream.
            if (publications[0].Task == "import" &&
                events.Any(entry => entry.Text == $"integrated export {publications[0].Intent.Previous}") &&
                publications[0].Intent.Previous != previous)
            {
                completed.Add("export");
                previous = publications[0].Intent.Previous;
            }
            foreach (var publication in publications)
            {
                if (publication.Task is not ("export" or "import") || !completed.Add(publication.Task) ||
                    publication.Intent.Previous != previous)
                    throw new InvalidDataException("The intermediate publication chain changed.");
                previous = publication.Intent.Candidate;
            }

            var last = publications[^1];
            var taskIntent = last.Intent;
            if (taskIntent.Ref != integrationRef || !InScratch(taskIntent.Worktree))
                throw new InvalidDataException("The task integration intent does not belong to this run.");
            await Checkpoint();
            if (Directory.Exists(taskIntent.Worktree))
                await ValidateTree(taskIntent.Worktree, taskIntent.Candidate, clean: true);
            var git = new GitIntegration(repository, scratch);
            var mode = last.Published
                ? await CodingRun.Git(repository, "rev-parse", "--verify", integrationRef) == taskIntent.Candidate
                    ? "observed" : throw new IOException("Published task ref diverged.")
                : await git.ReconcileAsync(taskIntent);
            journal.MarkTaskPublished(last.Task, taskIntent.Candidate);
            if (Directory.Exists(taskIntent.Worktree))
                await CodingRun.Git(repository, "worktree", "remove", "--", taskIntent.Worktree);
            var eventText = $"integrated {last.Task} {taskIntent.Candidate}";
            if (!journal.Snapshot()!.Events.Any(entry => entry.Text == eventText))
                Report(eventText);
            Report($"recovered {last.Task} {taskIntent.Candidate} {mode}");
            foreach (var candidate in journal.WorkerCandidates().Where(entry => !completed.Contains(entry.Task)))
            {
                if (candidate.Task is not ("export" or "import") || !InScratch(candidate.Worktree) ||
                    await CodingRun.Git(repository, "rev-parse", "--verify", $"{candidate.Commit}^") != candidate.Base ||
                    (await GitIntegration.RunAsync(repository, "merge-base", "--is-ancestor", candidate.Base,
                        taskIntent.Candidate)).ExitCode != 0)
                    throw new InvalidDataException("The recorded worker candidate changed.");
                await EnsureWorkerPinAsync(candidate);
                if (Directory.Exists(candidate.Worktree))
                {
                    await ValidateTree(candidate.Worktree, candidate.Commit, clean: true);
                    await CodingRun.Git(repository, "worktree", "remove", "--", candidate.Worktree);
                }
                recoveredCandidates.Add(candidate.Task, candidate.Commit);
                Report($"recovered worker candidate {candidate.Task} {candidate.Commit}");
            }
            if (!completed.Contains("import") && !recoveredCandidates.ContainsKey("import") &&
                events.Any(entry => entry.Text.StartsWith("started import ", StringComparison.Ordinal)))
                (resumedTree, interrupted) = await RestoreImporterAsync();
            if (!completed.Contains("export") && !recoveredCandidates.ContainsKey("export") && journal.ActionsFor("task:export").Length > 0)
                throw new InvalidOperationException("Interrupted exporter requires effect reconciliation.");

            planned = planned.Where(task => !completed.Contains(task.Id))
                .Select(task => task with { Prerequisites = task.Prerequisites.Where(id => !completed.Contains(id)).ToArray() })
                .ToArray();
        }
        else if (resume && journal!.FormatCheckpoint() is { Intent: { } formatIntent } formatCheckpoint &&
            !journal.Snapshot()!.Events.Any(entry => entry.Text.StartsWith("started export ", StringComparison.Ordinal) ||
                entry.Text.StartsWith("started import ", StringComparison.Ordinal)))
        {
            var basis = project?.BaseCommit ?? await CodingRun.Git(repository, "rev-parse", "HEAD");
            if (formatIntent.Ref != integrationRef || formatIntent.Previous != basis ||
                !string.Equals(Path.GetDirectoryName(formatIntent.Worktree),
                    Path.TrimEndingDirectorySeparator(scratch), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The format integration intent does not belong to this run.");
            await Checkpoint();
            if (Directory.Exists(formatIntent.Worktree) &&
                (await CodingRun.Git(formatIntent.Worktree, "rev-parse", "HEAD") != formatIntent.Candidate ||
                await CodingRun.Git(formatIntent.Worktree, "rev-parse", "--path-format=absolute", "--git-common-dir") !=
                await CodingRun.Git(repository, "rev-parse", "--path-format=absolute", "--git-common-dir") ||
                (await CodingRun.Git(formatIntent.Worktree, "status", "--porcelain")).Length != 0))
                throw new InvalidDataException("The format verification worktree changed.");
            var git = new GitIntegration(repository, scratch);
            var mode = formatCheckpoint.Published
                ? await CodingRun.Git(repository, "rev-parse", "--verify", integrationRef) == formatIntent.Candidate
                    ? "observed" : throw new IOException("Published format ref diverged.")
                : await git.ReconcileAsync(formatIntent);
            journal.MarkFormatPublished(formatIntent.Candidate);
            if (Directory.Exists(formatIntent.Worktree))
                await CodingRun.Git(repository, "worktree", "remove", "--", formatIntent.Worktree);
            var eventText = $"integrated format {formatIntent.Candidate}";
            if (!journal.Snapshot()!.Events.Any(entry => entry.Text == eventText))
                Report(eventText);
            Report($"recovered format {formatIntent.Candidate} {mode}");
            planned = planned.Where(task => task.Id != "format")
                .Select(task => task with { Prerequisites = task.Prerequisites.Where(id => id != "format").ToArray() })
                .ToArray();
        }
        else if (resume)
        {
            var events = journal!.Snapshot()!.Events;
            var checkpoint = events.LastOrDefault(entry => entry.Text.StartsWith("integrated ", StringComparison.Ordinal));
            if (checkpoint == null || !checkpoint.Text.StartsWith("integrated export ", StringComparison.Ordinal) ||
                await CodingRun.Git(repository, "rev-parse", "--verify", integrationRef) != checkpoint.Text.Split(' ')[2])
                throw new InvalidOperationException("Recovered integration revision changed.");
            (resumedTree, interrupted) = await RestoreImporterAsync();
            planned = planned.Where(task => task.Id is "import" or "roundtrip")
                .Select(task => task with { Prerequisites = task.Id == "import" ? [] : ["import"] }).ToArray();
        }
        else
        {
            var head = project?.BaseCommit ?? await CodingRun.Git(repository, "rev-parse", "HEAD");
            await CodingRun.Git(repository, "update-ref", integrationRef, head, new string('0', head.Length));
            Directory.CreateDirectory(scratch);
        }
        var exporter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var importer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ModelRoute WorkerRoute(string task, ScriptedConnection fallback)
        {
            if (profile?.Workers is not { Length: > 0 } pool) return new(fallback.Id, "shared");
            var index = task switch { "format" => 0, "export" => 1, _ => 2 };
            return pool[index % pool.Length];
        }

        CodingTask Write(PlannedTask task, ScriptedConnection worker, Func<string, Task<bool>> check,
            Func<Task>? synchronize = null, string? direction = null)
        {
            async Task RunWorkAsync(string tree, Func<Func<Task>, Task> waitWithoutSlot,
                CandidateRepairContext? repairContext)
            {
                if (journal == null && !resume && synchronize != null) await synchronize();
                if (hold == "--worker-limit-fixture" && task.Id == "export")
                    await waitWithoutSlot(() => WaitForDirectionAsync("task:export"));
                var formatPath = Path.Combine(tree, "format.schema");
                var format = File.Exists(formatPath) ? await File.ReadAllTextAsync(formatPath) : null;
                var target = $"task:{task.Id}";
                var outputPath = Path.Combine(tree, task.Id + ".schema");
                string? draft = null;
                async Task WriteActionAsync(ModelTurn turn, string operation, bool holdDraft = false)
                {
                    var expectedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(turn.Text)));
                    var action = journal?.BeginAction(target, turn.RequestId, operation, expectedHash,
                        outputPath, requireApproval: holdDraft && hold == "--approve-draft");
                    if (action != null) await waitWithoutSlot(() => journal!.WaitForApprovalAsync(action.Id, cancellationToken));
                    if (journal != null && holdDraft && steeringTest)
                    {
                        await waitWithoutSlot(() => WaitForDirectionAsync(target));
                    }
                    await Checkpoint();
                    if (holdDraft && hold == "--hold-child-process")
                        await CancellationFixture.RunAsync(tree, Report, cancellationToken);
                    await File.WriteAllTextAsync(outputPath, turn.Text, cancellationToken);
                    if (holdDraft && hold == "--hold-after-draft")
                    {
                        Report("draft effect written");
                        await Task.Delay(Timeout.Infinite, cancellationToken);
                    }
                    if (action != null)
                    {
                        var bytes = await File.ReadAllBytesAsync(outputPath, cancellationToken);
                        journal!.SettleAction(action.Id, Convert.ToHexString(SHA256.HashData(bytes)));
                    }
                }
                if (task.Id == "import" && interrupted != null)
                {
                    var expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(header)));
                    if (expected != interrupted.ExpectedSha256)
                        throw new InvalidOperationException("Recorded draft does not match the fixture schema.");
                    if (interrupted.WorkspacePath != null &&
                        !string.Equals(interrupted.WorkspacePath, outputPath, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Recovered action scope changed.");
                    await waitWithoutSlot(() => journal!.WaitForApprovalAsync(interrupted.Id, cancellationToken));
                    var exists = File.Exists(outputPath);
                    if (!exists)
                    {
                        await waitWithoutSlot(() => WaitForDirectionAsync(target));
                        await Checkpoint();
                        await File.WriteAllTextAsync(outputPath, header, cancellationToken);
                    }
                    var bytes = await File.ReadAllBytesAsync(outputPath, cancellationToken);
                    journal!.SettleAction(interrupted.Id, Convert.ToHexString(SHA256.HashData(bytes)));
                    Report($"recovered draft {interrupted.Id} {(exists ? "observed" : "written")}");
                }
                else if (!live && journal != null && task.Id == "import" && hold != "--budget-fixture")
                {
                    var firstPayload = new { task, format, direction };
                    var first = JsonSerializer.Serialize(firstPayload);
                    var compactFirst = CompactJson.Serialize(new
                    {
                        task = new { task.Id, task.Outcome, task.Prerequisites, task.Acceptance },
                        format,
                        steering = direction
                    });
                    var (initial, initialTurn) = await turns.TurnAsync(WorkerRoute(task.Id, worker), first, "worker",
                        task.Id, cancellationToken, _ => compactFirst, waitWithoutSlot: waitWithoutSlot,
                        configuredFallback: profile?.Fallbacks?.Worker);
                    await WriteActionAsync(initialTurn, "write draft schema", holdDraft: true);
                    Report($"draft {task.Id} {initial.ConnectionId} {initial.ModelId} {initialTurn.RequestId}");
                }
                var messages = journal?.Pending(target) ?? [];
                while (steeringTest && !live && journal != null && task.Id == "import" && hold != "--budget-fixture" && messages.Length == 0)
                {
                    await waitWithoutSlot(() => WaitForDirectionAsync(target));
                    messages = journal.Pending(target);
                }
                if (File.Exists(outputPath)) draft = await File.ReadAllTextAsync(outputPath, cancellationToken);
                var actions = journal?.ActionsFor(target) ?? [];
                var baseRevision = await CodingRun.Git(tree, "rev-parse", "HEAD");
                var repair = repairContext == null ? null : new
                {
                    reason = repairContext.Reason,
                    failedCandidate = repairContext.FailedCandidate
                };
                var payload = new
                {
                    goal = CurrentGoal(), task, baseRevision, format, draft,
                    completedActionIds = actions.Where(action => action.VerifiedSha256 != null).Select(action => action.Id),
                    pendingActionIds = actions.Where(action => action.VerifiedSha256 == null).Select(action => action.Id),
                    direction = messages.Length == 0 ? direction : string.Join("\n", messages.Select(message => message.Text)),
                    repair
                };
                var input = JsonSerializer.Serialize(payload);
                var compact = CompactJson.Serialize(new
                {
                    goal = payload.goal,
                    task = new { task.Id, task.Outcome, task.Prerequisites, task.Acceptance },
                    baseRevision,
                    format,
                    draft,
                    completedActionIds = payload.completedActionIds,
                    pendingActionIds = payload.pendingActionIds,
                    steering = payload.direction,
                    repair
                });
                var (actual, turn) = await turns.TurnAsync(WorkerRoute(task.Id, worker), input, "worker", task.Id,
                    cancellationToken, _ => compact, waitWithoutSlot: waitWithoutSlot,
                    configuredFallback: profile?.Fallbacks?.Worker);
                if (live)
                {
                    if (!string.Equals(turn.Text.Trim(), header, StringComparison.Ordinal))
                        throw new InvalidDataException("Provider returned an invalid CSV schema.");
                    turn = turn with { Text = header };
                }
                await WriteActionAsync(turn, "write final schema");
                journal?.MarkDelivered(messages, turn.RequestId);
                Report($"model {task.Id} {actual.ConnectionId} {actual.ModelId} {turn.RequestId}");
            }

            return new(task,
                (tree, waitWithoutSlot) => RunWorkAsync(tree, waitWithoutSlot, null),
                check,
                Repair: (tree, repair, waitWithoutSlot) => RunWorkAsync(tree, waitWithoutSlot, repair));
        }

        Task<bool> HasFormat(string tree) =>
            Task.FromResult(File.ReadAllText(Path.Combine(tree, "format.schema")) == header);
        Task<bool> CombinedWhenReady(string tree) =>
            Task.FromResult(!File.Exists(Path.Combine(tree, "export.schema")) ||
                !File.Exists(Path.Combine(tree, "import.schema")) || RoundTrip(tree));

        async Task<bool> ReviewAsync(string tree, string revision, Func<Func<Task>, Task> waitWithoutSlot)
        {
            var combinedFormat = await Task.WhenAll(new[] { "format", "export", "import" }.Select(name =>
                File.ReadAllTextAsync(Path.Combine(tree, name + ".schema"), cancellationToken)));
            var reviewPayload = new { revision, combinedFormat, acceptance = "CSV round trip" };
            var input = JsonSerializer.Serialize(reviewPayload);
            var compact = CompactJson.Serialize(reviewPayload);
            var (actual, turn) = await turns.TurnAsync(profile?.Reviewer ?? new(reviewer.Id, "shared"), input, "reviewer",
                cancellationToken: cancellationToken, compactInput: _ => compact, waitWithoutSlot: waitWithoutSlot,
                configuredFallback: profile?.Fallbacks?.Reviewer);
            var approved = turn.Text.Trim() == "approve";
            Report($"review {revision} {(approved ? "approved" : "rejected")} {actual.ConnectionId} {actual.ModelId} {turn.RequestId}");
            return approved;
        }

        var plan = planned.Select(task => task.Id switch
        {
            "format" => Write(task, exportWorker, HasFormat),
            "export" => Write(task, exportWorker, CombinedWhenReady, () =>
            {
                exporter.TrySetResult();
                return importer.Task.WaitAsync(TimeSpan.FromSeconds(15));
            }),
            "import" => Write(task, importWorker, CombinedWhenReady, () =>
            {
                importer.TrySetResult();
                return exporter.Task.WaitAsync(TimeSpan.FromSeconds(15));
            }, "Keep the column order."),
            _ => new CodingTask(task, (_, _) => Task.CompletedTask, tree => Task.FromResult(RoundTrip(tree)), ReviewAsync)
        }).ToArray();

        if (hold == "--worker-limit-fixture")
            plan = plan.OrderBy(task => task.Plan.Id == "import" ? 0 : 1).ToArray();
        var runner = new CodingRun(repository, scratch, integrationRef, 2);
        bool passed;
        try
        {
            passed = await runner.ExecuteAsync(plan, Report, resumedTree == null ? null : "import", resumedTree,
                journal == null ? null : async intent =>
                {
                    journal.RecordIntegrationIntent(intent);
                    if (hold == "--hold-before-ref") await Task.Delay(Timeout.Infinite, cancellationToken);
                },
                journal == null ? null : async intent =>
                {
                    if (hold == "--hold-after-ref")
                    {
                        Report("integration ref updated");
                        await Task.Delay(Timeout.Infinite, cancellationToken);
                    }
                    journal.MarkIntegrationPublished(intent.Candidate);
                }, Checkpoint, journal, intermediatePublication: journal == null ? null : async (task, intent, published) =>
                {
                    if (task != "format")
                    {
                        if (!published)
                        {
                            journal.RecordTaskPublication(task, intent);
                            if (hold == $"--hold-before-{task}-ref") await Task.Delay(Timeout.Infinite, cancellationToken);
                            return;
                        }
                        if (hold == $"--hold-after-{task}-ref" || (task == "import" && hold == "--hold-import-first"))
                        {
                            Report($"{task} ref updated");
                            await Task.Delay(Timeout.Infinite, cancellationToken);
                        }
                        journal.MarkTaskPublished(task, intent.Candidate);
                        return;
                    }
                    if (!published)
                    {
                        journal.RecordFormatIntent(intent);
                        if (hold == "--hold-before-format-ref") await Task.Delay(Timeout.Infinite, cancellationToken);
                        return;
                    }
                    if (hold == "--hold-after-format-ref")
                    {
                        Report("format ref updated");
                        await Task.Delay(Timeout.Infinite, cancellationToken);
                    }
                    journal.MarkFormatPublished(intent.Candidate);
                }, resumedCandidates: recoveredCandidates, candidateReady: journal == null ? null : async candidate =>
                {
                    if (candidate.Task is not ("export" or "import")) return;
                    journal.RecordWorkerCandidate(candidate);
                    await EnsureWorkerPinAsync(candidate);
                    if (candidate.Task == "export" && hold == "--hold-import-first")
                        await Task.Delay(Timeout.Infinite, cancellationToken);
                }, cancellationToken: cancellationToken);
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested || journal?.Snapshot()?.Lifecycle == RunLifecycle.Cancelled)
                await RemoveWorkerPinsAsync();
        }
        var accepted = await CodingRun.Git(repository, "rev-parse", integrationRef);
        Report($"accepted {accepted}");
        return passed ? 0 : 3;

        string WorkerPin(string task)
        {
            if (task is not ("export" or "import"))
                throw new InvalidDataException("Invalid worker candidate task.");
            return $"refs/harness/candidates/{journal!.Snapshot()!.Id:N}/{task}";
        }

        async Task EnsureWorkerPinAsync(FixtureJournal.WorkerCandidate candidate)
        {
            var reference = WorkerPin(candidate.Task);
            var observed = await GitIntegration.RunAsync(repository, "show-ref", "--verify", "--quiet", reference);
            if (observed.ExitCode == 1)
            {
                await CodingRun.Git(repository, "update-ref", reference, candidate.Commit,
                    new string('0', candidate.Commit.Length));
                return;
            }
            if (observed.ExitCode != 0) throw new IOException(observed.Error);
            var existing = await CodingRun.Git(repository, "rev-parse", "--verify", reference);
            if (existing == candidate.Commit) return;
            if (journal?.Snapshot()?.Events.Any(entry => entry.Kind == "Worker candidate ready" &&
                    entry.Target == candidate.Task && entry.Text == existing) != true)
                throw new IOException("Worker candidate pin diverged.");
            await CodingRun.Git(repository, "update-ref", reference, candidate.Commit, existing);
        }

        async Task RemoveWorkerPinsAsync()
        {
            if (journal == null) return;
            foreach (var candidate in journal.WorkerCandidates())
            {
                var reference = WorkerPin(candidate.Task);
                var observed = await GitIntegration.RunAsync(repository, "show-ref", "--verify", "--quiet", reference);
                if (observed.ExitCode == 1) continue;
                if (observed.ExitCode != 0) throw new IOException(observed.Error);
                await CodingRun.Git(repository, "update-ref", "-d", reference, candidate.Commit);
            }
        }

        bool InScratch(string path) =>
            string.Equals(Path.GetDirectoryName(path), Path.TrimEndingDirectorySeparator(scratch), StringComparison.OrdinalIgnoreCase);

        async Task ValidateTree(string tree, string revision, bool clean)
        {
            if (!InScratch(tree) || await CodingRun.Git(tree, "rev-parse", "HEAD") != revision ||
                await CodingRun.Git(tree, "rev-parse", "--path-format=absolute", "--git-common-dir") !=
                await CodingRun.Git(repository, "rev-parse", "--path-format=absolute", "--git-common-dir") ||
                (clean && (await CodingRun.Git(tree, "status", "--porcelain")).Length != 0))
                throw new InvalidDataException("Recovered worktree or integration revision changed.");
        }

        async Task<(string Tree, ToolAction Draft)> RestoreImporterAsync()
        {
            var started = journal!.Snapshot()!.Events.SingleOrDefault(entry =>
                entry.Text.StartsWith("started import ", StringComparison.Ordinal));
            var parts = started?.Text.Split(' ', 4);
            var actions = journal.ActionsFor("task:import");
            if (parts?.Length != 4 || actions is not [{ Operation: "write draft schema", VerifiedSha256: null }])
                throw new InvalidOperationException("Recovery requires an interrupted import draft.");
            var tree = Path.GetFullPath(parts[3]);
            await ValidateTree(tree, parts[2], clean: false);
            return (tree, actions[0]);
        }

        async Task WaitForDirectionAsync(string target)
        {
            await Checkpoint();
            while (journal!.Pending(target).Length == 0)
            {
                await Task.Delay(100, cancellationToken);
                await Checkpoint();
            }
        }
    }

    private static bool RoundTrip(string tree)
    {
        var header = File.ReadAllText(Path.Combine(tree, "format.schema"));
        if (new[] { "export.schema", "import.schema" }.Any(file =>
            File.ReadAllText(Path.Combine(tree, file)) != header))
            return false;

        using var source = new TextFieldParser(Path.Combine(tree, "people.csv"));
        source.SetDelimiters(",");
        var rows = new List<string[]>();
        while (!source.EndOfData)
            rows.Add(source.ReadFields() ?? throw new InvalidDataException("Missing CSV row."));
        var csv = string.Join("\r\n", rows.Select(row => string.Join(",", row.Select(
            field => "\"" + field.Replace("\"", "\"\"") + "\""))));
        using var parsed = new TextFieldParser(new StringReader(csv));
        parsed.SetDelimiters(",");
        return rows.Count == 4 && string.Join(",", rows[0]) == header &&
            rows[2][1] == "Grace, Jr." &&
            rows.All(row => parsed.ReadFields()?.SequenceEqual(row) == true) && parsed.EndOfData;
    }
}
