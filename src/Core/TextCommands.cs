namespace Harness.Core;

/// <summary>
/// A text command contributed through the coordinator's composition root instead of a
/// built-in branch in the journal dispatch. Read-only handlers return a reply for the
/// current run without storing a receipt, matching built-in read-only replay behavior.
/// </summary>
public sealed class RegisteredTextCommand(string name, Func<string, bool> matches, Func<string, FixtureRun?, Reply> handle)
{
    public string Name { get; } = name;
    public Func<string, bool> Matches { get; } = matches;
    public Func<string, FixtureRun?, Reply> Handle { get; } = handle;
}
