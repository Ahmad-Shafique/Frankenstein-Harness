using Harness.Infrastructure;
using System.Text.Json;
using Harness.Core;
using Harness.Providers;

if (args is ["fixture-process-parent"]) return await CancellationFixture.RunParentAsync();
if (args is ["fixture-process-leaf"])
{
    await Task.Delay(TimeSpan.FromMinutes(2));
    return 0;
}

if (args is ["serve", var directory, var serverPipe])
{
    CoordinatorProcessLifetime.Bind();
    return await FixtureServer.RunAsync(directory, serverPipe);
}

if (args is ["serve-project-fixture", var fixtureDirectory, var fixturePipe, "--hold-before-ref" or "--hold-after-ref"])
{
    CoordinatorProcessLifetime.Bind();
    return await FixtureServer.RunAsync(fixtureDirectory, fixturePipe, hold: args[3]);
}

if (args is ["serve-csv", _, _, _, _] or ["serve-csv", _, _, _, _, "--hold-after-draft" or "--hold-before-format-ref" or "--hold-after-format-ref" or "--hold-before-export-ref" or "--hold-after-export-ref" or "--hold-before-import-ref" or "--hold-after-import-ref" or "--hold-import-first" or "--hold-before-ref" or "--hold-after-ref" or "--approve-draft" or "--hold-child-process" or "--budget-fixture" or "--worker-limit-fixture"])
{
    CoordinatorProcessLifetime.Bind();
    return await FixtureServer.RunAsync(args[1], args[2], Path.GetFullPath(args[3]), Path.GetFullPath(args[4]), args.ElementAtOrDefault(5));
}

if (args is ["select-project", var projectPipe, var selectionId, var projectDirectory, var revision])
{
    var reply = await FixtureClient.SendAsync(projectPipe,
        new Command(Guid.Parse(selectionId), "", new ProjectSelection(projectDirectory, revision)), default);
    Console.WriteLine(JsonSerializer.Serialize(reply));
    return 0;
}

if (args is ["propose-edit", var proposalPipe, var proposalId, var target, var original, var instruction, var required, .. var proposalCheckArgs])
{
    if (!TryReadCheck(proposalCheckArgs, out var check))
    {
        Console.Error.WriteLine("Use propose-edit <pipe> <id> <file> <before> <instruction> <required> [--check <exe> [args...]].");
        return 2;
    }
    var reply = await FixtureClient.SendAsync(proposalPipe,
        new Command(Guid.Parse(proposalId), "", EditProject: new(target, original, "", instruction, required, check)), default);
    Console.WriteLine(JsonSerializer.Serialize(reply));
    return 0;
}

if (args is ["edit-project", var editPipe, var editId, var file, var before, var after, .. var checkArgs])
{
    if (!TryReadCheck(checkArgs, out var check))
    {
        Console.Error.WriteLine("Use edit-project <pipe> <id> <file> <before> <after> [--check <exe> [args...]].");
        return 2;
    }
    var reply = await FixtureClient.SendAsync(editPipe,
        new Command(Guid.Parse(editId), "", EditProject: new(file, before, after, Check: check)), default);
    Console.WriteLine(JsonSerializer.Serialize(reply));
    return 0;
}

if (args is ["send", var clientPipe, var id, var command])
{
    var reply = await FixtureClient.SendAsync(clientPipe, new Command(Guid.Parse(id), command), default);
    Console.WriteLine(JsonSerializer.Serialize(reply));
    return 0;
}

if (args is ["csv-fixture", _, _] or ["csv-fixture", _, _, "--regression" or "--reject-review"])
    return await CsvCodingFixture.RunAsync(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), args.ElementAtOrDefault(3) == "--regression", rejectReview: args.ElementAtOrDefault(3) == "--reject-review");

if (args is ["probe-deepseek", _] or ["probe-deepseek", _, _])
    return await ProviderProbe.DeepSeekAsync(args[1], args.Length == 3 ? args[2] : null);

if (args is not ["fixture"])
{
    Console.Error.WriteLine("Usage: Coordinator fixture | probe-deepseek <credential-target> [model-id] | csv-fixture <repository> <scratch> [--regression|--reject-review] | serve <directory> <pipe> | serve-csv <state> <pipe> <repository> <scratch> | send <pipe> <id> <command>");
    return 2;
}

var connection = new FixtureConnection("offline");
var snapshot = await new ModelCatalog().RefreshAsync(connection);
var model = snapshot.Models[0];
var turn = await connection.TurnAsync(model.Route.ModelId, "hello", default);
Console.WriteLine(turn.Text);
return 0;

static bool TryReadCheck(string[] arguments, out ProjectCheck? check)
{
    check = null;
    if (arguments.Length == 0) return true;
    if (arguments is not ["--check", var executable, .. var parameters]) return false;
    check = new(executable, parameters);
    return true;
}
