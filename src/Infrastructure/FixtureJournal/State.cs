using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    public sealed record State(FixtureRun? Run, [property: JsonConverter(typeof(FixtureReceiptMapJsonConverter))] FixtureReceiptMap Receipts, ModelAttempt[]? Attempts = null,
        Dictionary<string, ModelBinding>? Bindings = null, ToolAction[]? Actions = null, PlannedTask[]? Plan = null, VerifiedIntegration? FinalIntegration = null, bool FinalPublished = false, TokenBudget? TokenBudget = null, int WorkerLimit = 2, ProjectContext? Project = null,
        Dictionary<string, ProjectModelProfile>? Profiles = null, ProviderConnection[]? Providers = null,
        ProviderCatalogStatus[]? ProviderCatalogs = null, VerifiedIntegration? FormatIntegration = null, bool FormatPublished = false, TaskPublication[]? TaskPublications = null, WorkerCandidate[]? WorkerCandidates = null,
        ProjectModelProfile? ApplicationProfile = null, ModelProfileRevision[]? ProfileHistory = null,
        bool WorkerLimitManual = false, ModelPriceRevision[]? PriceRevisions = null,
        int PlanRevision = 0, long? PlanPolicyRevision = null, PlanRevisionSnapshot[]? PlanHistory = null,
        ExtensionRecord[]? Extensions = null, Dictionary<string, string>? ExtensionPins = null,
        string[]? ExtensionHookReceipts = null, PlanComment[]? Comments = null, PermissionRule[]? Permissions = null,
        Artifact[]? Artifacts = null, GoalVerdict[]? Verdicts = null, WorkflowDefinition[]? Workflows = null,
        Dictionary<string, IsolationRequirement>? IsolationRequirements = null, SandboxBackend[]? SandboxBackends = null,
        bool GoalReviewRequired = false, AssistanceSession[]? AssistanceSessions = null,
        ClientSession[]? Clients = null, ToolCatalogEntry[]? ToolCatalog = null,
        BackgroundJob[]? BackgroundJobs = null, bool TelemetryOptIn = false,
        ToolScriptRun[]? ToolScripts = null, bool PermissionCoverageRequired = false,
        Dictionary<string, string>? ProviderHolds = null, Dictionary<string, bool>? CacheWarmingOptIn = null,
        WorkflowSchedule[]? Schedules = null, SideQuestion[]? SideQuestions = null,
        InstructionProposal[]? Proposals = null, ArchivedSession[]? ArchivedSessions = null,
        DecisionRecord[]? Decisions = null, DesktopActivityEntry[]? DesktopActivities = null,
        ComparisonReport[]? Comparisons = null);

    public sealed record WorkerCandidate(string Task, string Base, string Commit, string Worktree);
    public sealed record PlanRevisionSnapshot(int Revision, long PolicyRevision, string RequestId,
        PlannedTask[] Plan, string[] CompletedTasks, string[] PreservedActions, DateTimeOffset AcceptedAt);
    public sealed record TaskPublication(string Task, VerifiedIntegration Intent, bool Published = false);

    private readonly string path;
    private State state;
    private byte[] serializedState;
    private readonly object gate = new();
    private long stateRevision;
    private readonly Dictionary<Guid, ActiveIoCommand> activeIoCommands = [];

    private readonly bool coding;
    private WorkQueue? workQueue;
    private CancellationTokenSource? activeProjectCancellation;
    private TaskCompletionSource limitChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource bindingChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ModelRoute[] fixtureRoutes = [];
    private ModelRoute[] runProviderRoutes = [];
    private ModelRoute[] Routes() => [.. fixtureRoutes,
        .. (state.ProviderCatalogs ?? []).SelectMany(entry => entry.Snapshot?.Models ?? []).Select(model => model.Route),
        .. (state.Providers ?? []).SelectMany(provider => (provider.ManualModelIds ?? []).Select(id => new ModelRoute(provider.Id, id)))];
    private readonly List<RegisteredTextCommand> registeredCommands = [];
    private readonly BuiltInCommandRegistry builtInCommands = BuiltInCommandRegistry.CreateDefault();
    public FixtureJournal(string directory, bool coding = false)
    {
        this.coding = coding;
        Directory.CreateDirectory(directory);
        path = Path.Combine(directory, "fixture.json");
        if (File.Exists(path))
        {
            var raw = File.ReadAllBytes(path);
            var migrated = MigrateLegacyClientTokens(raw);
            if (!raw.AsSpan().SequenceEqual(migrated))
            {
                // Remove legacy plaintext bearer tokens from disk immediately, not only
                // on the next mutation.
                AtomicJsonFile.Write(path, migrated);
            }
            state = JsonSerializer.Deserialize<State>(migrated)
                ?? throw new InvalidDataException("Empty fixture journal.");
            serializedState = migrated;
        }
        else
        {
            state = new(null, []);
            serializedState = JsonSerializer.SerializeToUtf8Bytes(state);
        }
    }
    private static byte[] MigrateLegacyClientTokens(byte[] json)
    {
        var root = JsonNode.Parse(json);
        if (root?["Clients"] is not JsonArray clients) return json;
        var changed = false;
        foreach (var client in clients.OfType<JsonObject>())
        {
            if (client["Token"] is not JsonValue tokenValue || !tokenValue.TryGetValue<string>(out var rawToken) ||
                string.IsNullOrEmpty(rawToken))
                continue;
            client["TokenHash"] = HashClientToken(rawToken);
            client.Remove("Token");
            changed = true;
        }
        return changed ? Encoding.UTF8.GetBytes(root.ToJsonString()) : json;
    }
    private void Save(State next)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(next);
        AtomicJsonFile.Write(path, bytes);
        state = next;
        serializedState = bytes;
        stateRevision = checked(stateRevision + 1);
    }
}
