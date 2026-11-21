using Harness.Core;
using Harness.Providers;

if (args is ["--provider-crash-server", var state, var pipe])
{
    await DeepSeekContracts.RunCrashServerAsync(state, pipe);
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

var catalog = new ModelCatalog();
var left = new FixtureConnection("left");
var right = new FixtureConnection("right");
var snapshots = await Task.WhenAll(catalog.RefreshAsync(left), catalog.RefreshAsync(right));
Check(snapshots.All(snapshot => snapshot.Models.Count == 2), "pagination");
var shared = snapshots.Select(snapshot => snapshot.Models.Single(entry => entry.DisplayName == "Shared")).ToArray();
Check(shared.Select(entry => entry.Route).Distinct().Count() == 2, "connection-scoped identity");
var route = shared[1].Route;
IModelConnection routedConnection = new[] { left, right }.Single(connection => connection.Id == route.ConnectionId);
var turn = await routedConnection.TurnAsync(route.ModelId, "hello", default);
Check(turn.Text == "right/standard: hello", "exact fixture turn");
right.FailSecondPage = true;
try
{
    await catalog.RefreshAsync(right);
    throw new Exception("Expected the second page to fail.");
}
catch (IOException)
{
    Check(ReferenceEquals(snapshots[1], catalog.Get(right.Id)), "failed refresh preserves snapshot");
}

await DeepSeekContracts.RunAsync(Check);
QueueContracts.Run(Check);
StaffingContracts.Run(Check);
if (args is [var fixture])
{
    await GitContracts.RunAsync(fixture, Check);
    await ProjectRecoveryContracts.RunAsync(fixture, Check);
    await DeepSeekContracts.VerifyRunAsync(fixture, Check);
    await DeepSeekContracts.VerifyRunAsync(fixture, Check, manual: true);
    await DeepSeekContracts.VerifyCancellationAsync(fixture, Check);
    await DeepSeekContracts.VerifyDispatchCrashAsync(fixture, Check);
    await DeepSeekContracts.VerifyProposalAsync(Path.GetDirectoryName(fixture)!, Check);
    await DeepSeekContracts.VerifyConfigurationAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "provider-contract"), Check);
    await DeepSeekContracts.VerifyStartupDiscoveryAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "provider-startup"), Check);
    UsageContracts.Run(Path.Combine(Path.GetDirectoryName(fixture)!, "usage-contract"), Check);
    StaffingContracts.VerifyOwnership(Path.Combine(Path.GetDirectoryName(fixture)!, "staffing-contract"), Check);
    StaffingContracts.VerifyProgress(Path.Combine(Path.GetDirectoryName(fixture)!, "staffing-progress"), Check);
    await StaffingContracts.VerifyPlannerFenceAsync(Path.Combine(Path.GetDirectoryName(fixture)!, "planner-fence"), Check);
}

static void Check(bool passed, string name)
{
    if (!passed) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}
