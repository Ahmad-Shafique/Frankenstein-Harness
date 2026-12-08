using System.Text.Json.Serialization;
using Harness.Core.M4.LocalGateway;

namespace Harness.Core;

public sealed record Command(Guid Id, string Text, ProjectSelection? SelectProject = null, ProjectTextEdit? EditProject = null,
    ProjectProfileUpdate? SaveProfile = null, PlanningSkillSelection? LoadPlanningSkill = null,
    Guid? ExpectedRunId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] M4LocalRequest? M4 = null);
public sealed record RunEvent(int Number, string Kind, string Text, string? Target = null, Guid? MessageId = null,
    string? RequestId = null, Guid? ActionId = null, DateTimeOffset? RecordedAt = null);
public sealed record FixtureRun(Guid Id, string Goal, int Steps, RunEvent[] Events, RunLifecycle Lifecycle = RunLifecycle.Running, ProjectContext? Project = null, bool ProjectCsv = false, ProjectModelProfile? Models = null, ProviderConnection[]? RunProviders = null, ProviderRunBounds? ProviderBounds = null, ProjectTextEdit? TextEdit = null, RunStaffing? Staffing = null, PlanningPolicy? Policy = null, bool ProjectPlanning = false, bool ProjectExecution = false, ProjectCheck? ExecutionCheck = null, ModelProfileRevisionSnapshot? ProfileRevisions = null);

public sealed record PlanningSkillSelection(Guid RunId, string Name, string Markdown);
public sealed record PlanningSkillSnapshot(string Name, string Markdown, string Sha256);
public sealed record PlanningPolicy(long Revision = 0, PlanningSkillSnapshot? Skill = null, string? Instructions = null);
public enum RunLifecycle { Running, Paused, Cancelled, Completed, Rejected }
public sealed record Reply(string Message, FixtureRun? Run, UsageSummary? Usage = null, ToolAction[]? Approvals = null, BudgetSummary? Budget = null, WorkerStatus? Workers = null, ProjectContext? Project = null,
    UsageBreakdown? Breakdown = null, RunReport? Report = null, ModelRoute[]? Models = null, ProjectModelProfile? Profile = null,
    ModelBinding? PlannerBinding = null, PlannedTask[]? Plan = null, ModelProfileRevision[]? ProfileHistory = null,
    PlanComment[]? Comments = null, Artifact[]? Artifacts = null, GoalVerdict[]? Verdicts = null,
    WorkflowDefinition[]? Workflows = null, SideQuestion[]? SideQuestions = null, InstructionProposal[]? Proposals = null,
    AssistanceSession[]? Assistance = null, HandoffReport? Handoff = null, GitChangesReport? Changes = null,
    ReadinessReport? Readiness = null, SessionListReport? Sessions = null, SessionSnapshot? Session = null,
    SessionEventReplay? Replay = null, Dictionary<string, ModelBinding>? Bindings = null,
    DecisionExplanation[]? Explanations = null, DesktopActivityEntry[]? DesktopActivities = null,
    ComparisonReport? Comparison = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] M4LocalReply? M4 = null);

public sealed record ModelFallbackProfile(ModelRoute? Planner = null, ModelRoute? Worker = null, ModelRoute? Reviewer = null);
public sealed record ProjectModelProfile(ModelRoute? Planner = null, ModelRoute[]? Workers = null, ModelRoute? Reviewer = null,
    long Revision = 0, ModelFallbackProfile? Fallbacks = null);
public sealed record ProjectProfileUpdate(ProjectContext? Project, ProjectModelProfile Profile);
public sealed record ModelProfileRevisionSnapshot(long Application, long Project);
public sealed record ModelProfileRevision(string Scope, long Revision, DateTimeOffset SavedAt, Guid CommandId,
    ProjectModelProfile Profile, string? ProjectRoot = null);

public sealed record ProviderRunBounds(long TokenLimit, int MaxOutputTokens);
public enum ProviderKind { DeepSeek, Zai }
public sealed record ProviderConnection(string Id, string CredentialTarget, string[]? ManualModelIds = null,
    int? MaxConcurrentTurns = null, ProviderKind Kind = ProviderKind.DeepSeek, string? Factory = null);
public sealed record ProviderCatalogStatus(string Id, CatalogSnapshot? Snapshot, string? Failure);

public sealed record ProjectTextEdit(string Path, string Before, string After, string? Instruction = null, string? RequiredText = null, ProjectCheck? Check = null);
public sealed record ProjectCheck(string Executable, string[] Arguments, string? SandboxImage = null);
public sealed record ProjectSelection(string Directory, string Revision);
public sealed record ProjectContext(string Root, string BaseCommit, bool HasLocalEdits);

public sealed record RunStaffing(DateTimeOffset StartedAt, DateTimeOffset? Deadline = null,
    bool Manual = false, long Version = 0, StaffingForecast? Recommendation = null);

public sealed record WorkerStatus(int Active, int Limit, RunStaffing? Staffing = null)
{
    public bool Draining => Active > Limit;
}

public sealed record ModelBinding(ModelRoute? Effective, ModelRoute? Pending, long Generation);

public enum ApprovalDecision { NotRequired, Pending, Allowed, Denied }

public sealed record ToolAction(Guid Id, Guid RunId, string Target, long Generation, Guid AttemptId,
    string Operation, string ExpectedSha256, string? VerifiedSha256 = null, ApprovalDecision Approval = ApprovalDecision.NotRequired,
    string? WorkspacePath = null, string? ProposedText = null, string? OriginalSha256 = null, string? OriginalText = null,
    string? BindingTarget = null, string? ExtensionId = null, string? ExtensionVersion = null,
    string? ContributionId = null, string? ToolCallId = null, string? ToolName = null, string? ArgumentsJson = null,
    string? ReadSha256 = null, string? ToolResultJson = null, string? ToolError = null, Guid? DeliveredTo = null);

public sealed record UndoEffect(string Kind, string Detail, int EventNumber);

public sealed record UndoPreview(ToolAction? Action, string Status, string Message, UndoEffect[]? OutsideEffects = null);

public sealed record PlanComment(Guid Id, Guid RunId, int PlanRevision, string Anchor, string Direction,
    int? DeliveredEvent = null, string? ResolutionEvidence = null);

public sealed record SideQuestion(Guid Id, Guid RunId, string Question, string Answer, string RequestId,
    DateTimeOffset AskedAt);

public sealed record InstructionProposal(Guid Id, Guid RunId, string Proposal, string Source, string Status,
    string? Note = null, DateTimeOffset? ReviewedAt = null, int? InstructionEvent = null);

public enum PermissionDecision { Allow, Ask, Block }

public sealed record PermissionRule(string Scope, string Operation, PermissionDecision Decision);

public sealed record Artifact(Guid Id, Guid RunId, string Name, long Bytes, string Sha256, string? Note = null);

public sealed record WorkflowDefinition(string Name, int Version, PlannedTask[] Tasks, TokenBudget Budget,
    string ContentHash, ModelRoute? Planner = null, ModelRoute? Worker = null, ModelRoute? Reviewer = null);

public sealed record WorkflowSchedule(Guid Id, string WorkflowName, DateTimeOffset DueAt, string MissedRunPolicy,
    string Status, Guid? RunId = null, DateTimeOffset? FiredAt = null, string? Detail = null);

public enum IsolationRequirement { None, Optional, Required }

public sealed record SandboxBackend(string Id, bool Available, string[] MissingPrerequisites, string? Configuration = null);

public sealed record AssistanceSession(Guid Id, Guid RunId, string Tool, string Scope, long Generation,
    string Owner, string[] KnownReferences, DateTimeOffset CreatedAt, DateTimeOffset? ClosedAt = null,
    string? TargetId = null, string? Url = null, string? Title = null, bool Paused = false,
    string? TransferRoot = null, string[]? AllowedSendOrigins = null, string? ArtifactDirectory = null,
    string[]? ReferenceLabels = null, int? UiActionCount = null);

public sealed record ClientSession(Guid Id, string Device, string TokenHash, bool Revoked, DateTimeOffset RegisteredAt)
{
    [JsonIgnore]
    public string Token { get; init; } = "";
}

public sealed record ClientEventPage(RunEvent[] Events, int Cursor);

public sealed record ToolCatalogEntry(string Name, string Description, string Category, string SchemaJson);

public sealed record BackgroundJob(Guid Id, Guid RunId, string Name, string Status, DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt = null, string? OutputPath = null, long? OutputBytes = null, string? OutputSha256 = null);

public sealed record TelemetryExport(string Path, long Bytes, int Events, int Attempts, int Actions,
    int Comments, int Verdicts, int CompletedJobs);

public sealed record ToolScriptStep(string ToolName, string ArgumentsJson);

public sealed record ToolScriptRun(Guid Id, Guid RunId, string Name, string Status, ToolScriptStep[] Steps,
    int CompletedSteps, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt = null, string? Detail = null);

public static class FixtureProtocol
{
    public const string PipeName = "FrankensteinHarness.Fixture.V1";
    public const string ClientProtocol = "CoordinatorClients/1";
}
