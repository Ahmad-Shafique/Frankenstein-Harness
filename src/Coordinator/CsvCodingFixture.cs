using Harness.Core;
using Harness.Providers;
using Harness.Infrastructure;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;

internal static class CsvCodingFixture
{
    public static async Task<int> RunAsync(string repository, string scratch, bool regress,
        FixtureJournal? journal = null, CancellationToken cancellationToken = default)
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
        IModelConnection[] connections = [planner, exportWorker, importWorker];
        var catalog = new ModelCatalog();
        await Task.WhenAll(connections.Select(connection => catalog.RefreshAsync(connection)));
        var turns = new TrackedModelTurns(new ModelRouter(catalog, connections), journal);
        var planned = await ModelPlanner.PlanAsync(turns, new(planner.Id, "shared"), "Verify a CSV round trip",
            proposed =>
            {
                if (proposed.Length != expected.Length || expected.Any(required =>
                    !proposed.Any(task => task.Id == required.Id &&
                        task.Prerequisites.ToHashSet(StringComparer.Ordinal).SetEquals(required.Prerequisites))))
                    throw new ArgumentException("The CSV plan must preserve the format and round-trip dependencies.");
            }, Report, () => journal?.Pending("planner") ?? [], (messages, request) => journal?.MarkDelivered(messages, request));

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
                var messages = journal?.Pending(target) ?? [];
                while (journal != null && task.Id == "import" && messages.Length == 0)
                {
                    await Task.Delay(100, cancellationToken);
                    messages = journal.Pending(target);
                }
                var input = JsonSerializer.Serialize(new
                {
                    task, format, direction = messages.Length == 0 ? direction : string.Join("\n", messages.Select(message => message.Text))
                });
                var turn = await turns.TurnAsync(new(worker.Id, "shared"), input, "worker", task.Id, cancellationToken);
                journal?.MarkDelivered(messages, turn.RequestId);
                Report($"model {task.Id} {worker.Id} shared {turn.RequestId}");
                await File.WriteAllTextAsync(Path.Combine(tree, task.Id + ".schema"), turn.Text);
            }, check);

        Task<bool> HasFormat(string tree) =>
            Task.FromResult(File.ReadAllText(Path.Combine(tree, "format.schema")) == header);
        Task<bool> CombinedWhenReady(string tree) =>
            Task.FromResult(!File.Exists(Path.Combine(tree, "export.schema")) ||
                !File.Exists(Path.Combine(tree, "import.schema")) || RoundTrip(tree));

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
            _ => new CodingTask(task, _ => Task.CompletedTask, tree => Task.FromResult(RoundTrip(tree)))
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
