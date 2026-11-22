using Harness.Infrastructure;

internal static class GitContracts
{
    public static async Task RunAsync(string fixture, Action<bool, string> check)
    {
        const string branch = "refs/heads/harness/integration";
        var workspace = Directory.GetParent(Path.GetFullPath(fixture))!.FullName;
        var exporter = Path.Combine(workspace, "export");
        var importer = Path.Combine(workspace, "import");

        async Task<string> Git(string path, params string[] arguments) =>
            (await GitIntegration.RunAsync(path, arguments)).RequireSuccess();

        async Task<string> CommitFile(string tree, string file, string contents)
        {
            await File.WriteAllTextAsync(Path.Combine(tree, file), contents);
            await Git(tree, "add", file);
            await Git(tree, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid",
                "commit", "-m", file);
            return await Git(tree, "rev-parse", "HEAD");
        }

        var baseCommit = await Git(fixture, "rev-parse", "HEAD");
        await Git(fixture, "update-ref", branch, baseCommit);
        await Git(fixture, "worktree", "add", "--detach", exporter, baseCommit);
        await Git(fixture, "worktree", "add", "--detach", importer, baseCommit);
        try
        {
            var coordinator = new GitIntegration(fixture, Path.Combine(workspace, "candidates"));
            var export = await CommitFile(exporter, "export.schema", "id,name");
            var imported = await CommitFile(importer, "import.schema", "name,id");
            var exported = await coordinator.VerifyAsync(branch, export,
                tree => Task.FromResult(File.Exists(Path.Combine(tree, "export.schema"))));
            check(exported == export, "verified Git candidate advances integration");

            async Task<bool> RoundTrip(string tree)
            {
                var source = Path.Combine(tree, "people.csv");
                var rows = await File.ReadAllLinesAsync(source);
                var exportHeader = await File.ReadAllTextAsync(Path.Combine(tree, "export.schema"));
                var importHeader = await File.ReadAllTextAsync(Path.Combine(tree, "import.schema"));
                if (rows[0] != exportHeader || rows[0] != importHeader) return false;
                var records = Parse(source);
                var csv = string.Join("\r\n", records.Select(fields => string.Join(",", fields
                    .Select(field => "\"" + field.Replace("\"", "\"\"") + "\""))));
                using var roundTrip = new Microsoft.VisualBasic.FileIO.TextFieldParser(new StringReader(csv));
                roundTrip.SetDelimiters(",");
                return records.All(row => roundTrip.ReadFields()?.SequenceEqual(row) == true) &&
                    roundTrip.EndOfData && records.Count == 4 && records[2][1] == "Grace, Jr.";
            }

            var rejected = await coordinator.VerifyAsync(branch, imported, RoundTrip);
            check(rejected == null && await Git(fixture, "rev-parse", branch) == export,
                "combined CSV regression leaves integration ref unchanged");

            var repaired = await CommitFile(importer, "import.schema", "id,name");
            var combined = await coordinator.VerifyAsync(branch, repaired, RoundTrip);
            check(combined != null && combined == await Git(fixture, "rev-parse", branch),
                "combined Git candidate passes CSV round trip");

            var withWhitespace = await CommitFile(importer, "extra.txt", "invalid trailing whitespace \n");
            var whitespaceRejected = await coordinator.VerifyAsync(branch, withWhitespace, async tree =>
            {
                var revision = await Git(tree, "rev-parse", "HEAD");
                var result = await ProjectExecutionWorkflow.CheckIntegratedDiffAsync(tree, revision);
                return result.ExitCode == 0;
            });
            check(whitespaceRejected == null && await Git(fixture, "rev-parse", branch) == combined,
                "committed whitespace errors stop project candidate publication");
            check(await Git(fixture, "rev-parse", "HEAD") == baseCommit &&
                await Git(fixture, "status", "--porcelain") == "", "fixture checkout preserved");
        }
        finally
        {
            await Git(fixture, "worktree", "remove", "--force", exporter);
            await Git(fixture, "worktree", "remove", "--force", importer);
        }

        static List<string[]> Parse(string file)
        {
            using var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(file);
            parser.SetDelimiters(",");
            var fields = new List<string[]>();
            while (!parser.EndOfData)
                fields.Add(parser.ReadFields() ?? throw new InvalidDataException("Missing CSV record."));
            return fields;
        }
    }
}
