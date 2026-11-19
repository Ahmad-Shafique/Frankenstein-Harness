using Harness.Core;
using Harness.Providers;

if (args is not ["fixture"])
{
    Console.Error.WriteLine("Usage: Coordinator fixture");
    return 2;
}

var connection = new FixtureConnection("offline");
var snapshot = await new ModelCatalog().RefreshAsync(connection);
var model = snapshot.Models[0];
var turn = await connection.TurnAsync(model.Route.ModelId, "hello", default);
Console.WriteLine(turn.Text);
return 0;
