using Harness.Core;
using Microsoft.VisualBasic.FileIO;

internal static class CsvCodingFixture
{
    public static async Task<int> RunAsync(string repository, string scratch, bool regress)
    {
        const string header = "id,name";
        const string integrationRef = "refs/heads/harness/csv-fixture";
        // The command owns this fixture branch and requires a new one on every invocation.
        var head = await CodingRun.Git(repository, "rev-parse", "HEAD");
        await CodingRun.Git(repository, "update-ref", integrationRef, head, new string('0', head.Length));
        Directory.CreateDirectory(scratch);
        var exporter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var importer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CodingTask Write(string id, string file, string value, string[] dependencies,
            Func<string, Task<bool>> check, Func<Task>? synchronize = null) =>
            new(new PlannedTask(id, $"Write {file}", dependencies, $"Verify {file}"),
                async tree =>
                {
                    if (synchronize != null) await synchronize();
                    await File.WriteAllTextAsync(Path.Combine(tree, file), value);
                }, check);
        Task<bool> HasFormat(string tree) =>
            Task.FromResult(File.ReadAllText(Path.Combine(tree, "format.schema")) == header);
        Task<bool> CombinedWhenReady(string tree) =>
            Task.FromResult(!File.Exists(Path.Combine(tree, "export.schema")) ||
                !File.Exists(Path.Combine(tree, "import.schema")) || RoundTrip(tree));

        var plan = new CodingTask[]
        {
            Write("format", "format.schema", header, [], HasFormat),
            Write("export", "export.schema", header, ["format"], CombinedWhenReady, () =>
            {
                exporter.TrySetResult();
                return importer.Task.WaitAsync(TimeSpan.FromSeconds(15));
            }),
            Write("import", "import.schema", regress ? "name,id" : header, ["format"], CombinedWhenReady, () =>
            {
                importer.TrySetResult();
                return exporter.Task.WaitAsync(TimeSpan.FromSeconds(15));
            }),
            new(new PlannedTask("roundtrip", "Verify combined CSV", ["export", "import"], "CSV round trip"),
                _ => Task.CompletedTask, tree => Task.FromResult(RoundTrip(tree)))
        };
        var runner = new CodingRun(repository, scratch, integrationRef, 2);
        var passed = await runner.ExecuteAsync(plan, Console.WriteLine);
        var accepted = await CodingRun.Git(repository, "rev-parse", integrationRef);
        Console.WriteLine($"accepted {accepted}");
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
