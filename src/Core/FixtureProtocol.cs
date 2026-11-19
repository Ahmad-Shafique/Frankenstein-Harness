namespace Harness.Core;

public sealed record Command(Guid Id, string Text);
public sealed record RunEvent(int Number, string Kind, string Text, string? Target = null, Guid? MessageId = null, string? RequestId = null, Guid? ActionId = null);
public sealed record FixtureRun(Guid Id, string Goal, int Steps, RunEvent[] Events, RunLifecycle Lifecycle = RunLifecycle.Running);
public enum RunLifecycle { Running, Paused, Cancelled, Completed, Rejected }
public sealed record Reply(string Message, FixtureRun? Run, UsageSummary? Usage = null);

public sealed record ModelBinding(ModelRoute? Effective, ModelRoute? Pending, long Generation);

public sealed record ToolAction(Guid Id, Guid RunId, string Target, long Generation, Guid AttemptId,
    string Operation, string ExpectedSha256, string? VerifiedSha256 = null);

public static class FixtureProtocol
{
    public const string PipeName = "CustomHarness.Fixture.V1";
}
