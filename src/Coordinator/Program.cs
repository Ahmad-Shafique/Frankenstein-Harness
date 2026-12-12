using Harness.Infrastructure;
using System.Text.Json;
using Harness.Core;
using Harness.Providers;
using Harness.Coordinator.M4.LocalGateway;

if (args is ["fixture-process-parent"]) return await CancellationFixture.RunParentAsync();
if (args is ["fixture-process-leaf"])
{
    await Task.Delay(TimeSpan.FromMinutes(2));
    return 0;
}

if (args is ["f10-browser-host", var debuggerEndpoint, var adapterEventLog])
    return await F10BrowserHost.RunAsync(debuggerEndpoint, adapterEventLog);

if (args is ["f10-local-target", var targetEvidence, var targetPort] && int.TryParse(targetPort, out var port))
    return await F10LocalTarget.RunAsync(Path.GetFullPath(targetEvidence), port);

if (args.Length >= 3 && args[0] == "serve")
{
    if (!TryReadServeOptions(args.Skip(3).ToArray(), out var steeringTest, out var assistanceCdp,
            out var enableLocalStub, out var codexOfflineStub))
    {
        Console.Error.WriteLine("Use serve <directory> <pipe> [--steering-test] [--assistance-cdp <loopback-url>] [--enable-local-stub | --codex-offline-stub].");
        return 2;
    }
    CoordinatorProcessLifetime.Bind();
    IM4TurnBackend localTurnBackend = enableLocalStub
        ? new M4StubTurnBackend()
        : await M4CodexDriverBackend.CreateAsync(args[1], codexOfflineStub);
    return await FixtureServer.RunAsync(args[1], args[2], steeringTest: steeringTest,
        assistanceCdp: assistanceCdp, enableM4LocalGateway: true, localTurnBackend: localTurnBackend);
}

if (args is ["serve-project-fixture", var fixtureDirectory, var fixturePipe, "--hold-before-ref" or "--hold-after-ref"])
{
    CoordinatorProcessLifetime.Bind();
    return await FixtureServer.RunAsync(fixtureDirectory, fixturePipe, hold: args[3]);
}

if (args.Length >= 5 && args.Length <= 7 && args[0] == "serve-csv" &&
    (args.Length == 5 ||
     args.Length == 6 && (IsCsvHoldOption(args[5]) || args[5] == "--steering-test") ||
     args.Length == 7 && IsCsvHoldOption(args[5]) && args[6] == "--steering-test"))
{
    CoordinatorProcessLifetime.Bind();
    var hold = args.Length > 5 && IsCsvHoldOption(args[5]) ? args[5] : null;
    var steeringTest = args.Contains("--steering-test", StringComparer.Ordinal);
    return await FixtureServer.RunAsync(args[1], args[2], Path.GetFullPath(args[3]), Path.GetFullPath(args[4]),
        hold, steeringTest: steeringTest);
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

if (args is ["probe-zai", _] or ["probe-zai", _, _])
    return await ProviderProbe.ZaiAsync(args[1], args.Length == 3 ? args[2] : null);

if (args is ["extension-conformance", var manifestPath])
{
    var results = await ExtensionConformance.RunAsync(Path.GetFullPath(manifestPath));
    Console.WriteLine(ExtensionConformance.Report(results));
    return ExtensionConformance.ExitCode(results);
}

if (args is not ["fixture"])
{
    Console.Error.WriteLine("Usage: Coordinator fixture | probe-deepseek <credential-target> [model-id] | probe-zai <credential-target> [model-id] | extension-conformance <manifest.json> | csv-fixture <repository> <scratch> [--regression|--reject-review] | serve <directory> <pipe> [--steering-test] [--assistance-cdp <loopback-url>] [--enable-local-stub] | serve-csv <state> <pipe> <repository> <scratch> [hold-option] [--steering-test] | send <pipe> <id> <command> | f10-local-target <evidence-dir> <port>");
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

static bool IsCsvHoldOption(string option) => option is
    "--hold-after-draft" or "--hold-before-format-ref" or "--hold-after-format-ref" or
    "--hold-before-export-ref" or "--hold-after-export-ref" or "--hold-before-import-ref" or
    "--hold-after-import-ref" or "--hold-import-first" or "--hold-before-ref" or "--hold-after-ref" or
    "--approve-draft" or "--hold-child-process" or "--budget-fixture" or "--worker-limit-fixture";

static bool TryReadServeOptions(string[] options, out bool steeringTest, out string? assistanceCdp,
    out bool enableLocalStub, out bool codexOfflineStub)
{
    steeringTest = false;
    assistanceCdp = null;
    enableLocalStub = false;
    codexOfflineStub = false;
    for (var index = 0; index < options.Length; index++)
    {
        switch (options[index])
        {
            case "--steering-test" when !steeringTest:
                steeringTest = true;
                break;
            case "--enable-local-stub" when !enableLocalStub:
                enableLocalStub = true;
                break;
            case "--codex-offline-stub" when !codexOfflineStub:
                codexOfflineStub = true;
                break;
            case "--assistance-cdp" when assistanceCdp == null && index + 1 < options.Length:
                assistanceCdp = options[++index];
                if (!Uri.TryCreate(assistanceCdp, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp)
                    return false;
                break;
            default:
                return false;
        }
    }
    return !(enableLocalStub && codexOfflineStub);
}
