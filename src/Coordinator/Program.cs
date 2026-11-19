using Harness.Infrastructure;
using System.Text.Json;
using Harness.Core;
using Harness.Providers;

if (args is ["serve", var directory, var serverPipe])
    return await FixtureServer.RunAsync(directory, serverPipe);

if (args is ["send", var clientPipe, var id, var command])
{
    var reply = await FixtureClient.SendAsync(clientPipe, new Command(Guid.Parse(id), command), default);
    Console.WriteLine(JsonSerializer.Serialize(reply));
    return 0;
}

if (args is ["csv-fixture", _, _] or ["csv-fixture", _, _, "--regression"])
    return await CsvCodingFixture.RunAsync(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), args.Length == 4);

if (args is not ["fixture"])
{
    Console.Error.WriteLine("Usage: Coordinator fixture | csv-fixture <repository> <scratch> [--regression] | serve <directory> <pipe> | send <pipe> <id> <command>");
    return 2;
}

var connection = new FixtureConnection("offline");
var snapshot = await new ModelCatalog().RefreshAsync(connection);
var model = snapshot.Models[0];
var turn = await connection.TurnAsync(model.Route.ModelId, "hello", default);
Console.WriteLine(turn.Text);
return 0;
