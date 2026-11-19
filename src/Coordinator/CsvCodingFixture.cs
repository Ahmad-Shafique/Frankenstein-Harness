using System.Security.Cryptography;
using System.Text;
using Harness.Core;
using Harness.Providers;
using Harness.Infrastructure;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;

internal static class CsvCodingFixture
{
    public static async Task<int> RunAsync(string repository, string scratch, bool regress,
        FixtureJournal? journal = null, CancellationToken cancellationToken = default, bool rejectReview = false)
    {
        const string header = "id,name";
        const string integrationRef = "refs/heads/harness/csv-fixture";
        void Report(string message)
        {
            Console.WriteLine(message);
            journal?.RecordCodingEvent(message);
        }
        var expected = new PlannedTask[]
        {
            new("format", "Write the shared CSV format", [], "Verify the format schema"),
            new("export", "Write the exporter schema", ["format"], "Verify exporter compatibility"),
            new("import", "Write the importer schema", ["format"], "Verify importer compatibility"),
            new("roundtrip", "Verify combined CSV", ["export", "import"], "CSV round trip")
        };
        var planner = new ScriptedConnection("fixture-planner", "shared", input =>
        {
            using var json = JsonDocument.Parse(input);
            var error = json.RootElement.GetProperty("validationError").GetString();
            if (error == null)
                return JsonSerializer.Serialize(new[] { expected[0] with { Prerequisites = ["missing"] } });
            if (!error.Contains("Unknown prerequisite missing", StringComparison.Ordinal))
                throw new InvalidDataException("Planner did not receive the validation feedback.");
            return JsonSerializer.Serialize(expected);
        });
        var repairPlanner = new ScriptedConnection("fixture-repair", "shared", input =>
        {
            using var json = JsonDocument.Parse(input);
            var context = json.RootElement;
            if (context.GetProperty("goal").GetString() != "Verify a CSV round trip" ||
                context.GetProperty("validationError").GetString()?.Contains("Unknown prerequisite missing",
                    StringComparison.Ordinal) != true ||
                !context.GetProperty("direction").EnumerateArray().Any(message =>
                    message.GetProperty("Text").GetString() == "Preserve quoted fields."))
                throw new InvalidDataException("Replacement planner did not receive the goal, feedback, and direction.");
            return JsonSerializer.Serialize(expected);
        });
        var formatWorker = new ScriptedConnection("fixture-format", "shared", input =>
        {
            using var json = JsonDocument.Parse(input);
            if (json.RootElement.GetProperty("task").GetProperty("Id").GetString() != "format")
                throw new InvalidDataException("Queued worker assignment lost the format task.");
            return header;
        }, new(5, 2, "synthetic fixture"));
        var exportWorker = new ScriptedConnection("fixture-export", "shared", _ => header, new(5, 2, "synthetic fixture"));
        var importWorker = new ScriptedConnection("fixture-import", "shared", input =>
        {
            using var json = JsonDocument.Parse(input);
            var context = json.RootElement;
            if (context.GetProperty("direction").GetString() != "Keep the column order." ||
                context.GetProperty("format").GetString() != header)
                throw new InvalidDataException("Importer did not receive the accepted format and its direction.");
            return regress ? "name,id" : header;
        });
        var successor = new ScriptedConnection("fixture-successor", "shared", input =>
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
        var reviewer = new ScriptedConnection("fixture-review", "shared", ReviewReply);
        var alternateReviewer = new ScriptedConnection("fixture-review-alt", "shared", ReviewReply);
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
        var catalog = new ModelCatalog();
        var snapshots = await Task.WhenAll(connections.Select(connection => catalog.RefreshAsync(connection)));
        journal?.SetCatalog(snapshots.SelectMany(snapshot => snapshot.Models).Select(model => model.Route));
        var turns = new TrackedModelTurns(new ModelRouter(catalog, connections), journal);
        var planned = await ModelPlanner.PlanAsync(turns, new(planner.Id, "shared"), "Verify a CSV round trip",
            proposed =>
            {
                if (proposed.Length != expected.Length || expected.Any(required =>
                    !proposed.Any(task => task.Id == required.Id &&
                        task.Prerequisites.ToHashSet(StringComparer.Ordinal).SetEquals(required.Prerequisites))))
                    throw new ArgumentException("The CSV plan must preserve the format and round-trip dependencies.");
            }, Report, () => journal?.Pending("planner") ?? [],
            (messages, request) => journal?.MarkDelivered(messages, request),
            journal == null ? null : async () =>
            {
                while (journal.Pending("planner").Length == 0)
                    await Task.Delay(100, cancellationToken);
            }, cancellationToken);

        // The command owns this fixture branch and requires a new one on every invocation.
        var head = await CodingRun.Git(repository, "rev-parse", "HEAD");
        await CodingRun.Git(repository, "update-ref", integrationRef, head, new string('0', head.Length));
        Directory.CreateDirectory(scratch);
        var exporter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var importer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CodingTask Write(PlannedTask task, ScriptedConnection worker, Func<string, Task<bool>> check,
            Func<Task>? synchronize = null, string? direction = null) =>
            new(task, async tree =>
            {
                if (synchronize != null) await synchronize();
                var formatPath = Path.Combine(tree, "format.schema");
                var format = File.Exists(formatPath) ? await File.ReadAllTextAsync(formatPath) : null;
                var target = $"task:{task.Id}";
                var outputPath = Path.Combine(tree, task.Id + ".schema");
                string? draft = null;
                async Task WriteActionAsync(ModelTurn turn, string operation, bool hold = false)
                {
                    var expectedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(turn.Text)));
                    var action = journal?.BeginAction(target, turn.RequestId, operation, expectedHash);
                    if (journal != null && hold)
                    {
                        while (journal.Pending(target).Length == 0)
                            await Task.Delay(100, cancellationToken);
                    }
                    await File.WriteAllTextAsync(outputPath, turn.Text, cancellationToken);
                    if (action != null)
                    {
                        var bytes = await File.ReadAllBytesAsync(outputPath, cancellationToken);
                        journal!.SettleAction(action.Id, Convert.ToHexString(SHA256.HashData(bytes)));
                    }
                }
                if (journal != null && task.Id == "import")
                {
                    var first = JsonSerializer.Serialize(new { task, format, direction });
                    var (initial, initialTurn) = await turns.TurnAsync(new(worker.Id, "shared"), first, "worker",
                        task.Id, cancellationToken);
                    await WriteActionAsync(initialTurn, "write draft schema", hold: true);
                    Report($"draft {task.Id} {initial.ConnectionId} {initial.ModelId} {initialTurn.RequestId}");
                }
                var messages = journal?.Pending(target) ?? [];
                while (journal != null && task.Id == "import" && messages.Length == 0)
                {
                    await Task.Delay(100, cancellationToken);
                    messages = journal.Pending(target);
                }
                if (File.Exists(outputPath)) draft = await File.ReadAllTextAsync(outputPath, cancellationToken);
                var actions = journal?.ActionsFor(target) ?? [];
                var baseRevision = await CodingRun.Git(tree, "rev-parse", "HEAD");
                var input = JsonSerializer.Serialize(new
                {
                    goal = "Verify a CSV round trip", task, baseRevision, format, draft,
                    completedActionIds = actions.Where(action => action.VerifiedSha256 != null).Select(action => action.Id),
                    pendingActionIds = actions.Where(action => action.VerifiedSha256 == null).Select(action => action.Id),
                    direction = messages.Length == 0 ? direction : string.Join("\n", messages.Select(message => message.Text))
                });
                var (actual, turn) = await turns.TurnAsync(new(worker.Id, "shared"), input, "worker", task.Id, cancellationToken);
                await WriteActionAsync(turn, "write final schema");
                journal?.MarkDelivered(messages, turn.RequestId);
                Report($"model {task.Id} {actual.ConnectionId} {actual.ModelId} {turn.RequestId}");
            }, check);

        Task<bool> HasFormat(string tree) =>
            Task.FromResult(File.ReadAllText(Path.Combine(tree, "format.schema")) == header);
        Task<bool> CombinedWhenReady(string tree) =>
            Task.FromResult(!File.Exists(Path.Combine(tree, "export.schema")) ||
                !File.Exists(Path.Combine(tree, "import.schema")) || RoundTrip(tree));

        async Task<bool> ReviewAsync(string tree, string revision)
        {
            var combinedFormat = await Task.WhenAll(new[] { "format", "export", "import" }.Select(name =>
                File.ReadAllTextAsync(Path.Combine(tree, name + ".schema"), cancellationToken)));
            var input = JsonSerializer.Serialize(new { revision, combinedFormat, acceptance = "CSV round trip" });
            var (actual, turn) = await turns.TurnAsync(new(reviewer.Id, "shared"), input, "reviewer",
                cancellationToken: cancellationToken);
            var approved = turn.Text == "approve";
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
            _ => new CodingTask(task, _ => Task.CompletedTask, tree => Task.FromResult(RoundTrip(tree)), ReviewAsync)
        }).ToArray();

        var runner = new CodingRun(repository, scratch, integrationRef, 2);
        var passed = await runner.ExecuteAsync(plan, Report);
        var accepted = await CodingRun.Git(repository, "rev-parse", integrationRef);
        Report($"accepted {accepted}");
        return passed ? 0 : 3;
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
