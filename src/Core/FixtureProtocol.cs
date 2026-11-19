namespace Harness.Core;

public sealed record Command(Guid Id, string Text);
public sealed record RunEvent(int Number, string Kind, string Text, string? Target = null, Guid? MessageId = null, string? RequestId = null);
public sealed record FixtureRun(Guid Id, string Goal, int Steps, RunEvent[] Events);
public sealed record Reply(string Message, FixtureRun? Run, UsageSummary? Usage = null);

public sealed record ModelBinding(ModelRoute? Effective, ModelRoute? Pending, long Generation);

public static class FixtureProtocol
{
    public const string PipeName = "CustomHarness.Fixture.V1";
}
