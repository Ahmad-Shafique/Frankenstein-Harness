using Harness.Core;

namespace Harness.Infrastructure;

/// <summary>
/// Default text commands registered at the composition root. New commands should be
/// added here through registration alone; the journal dispatch consults registered
/// commands before its built-in branches.
/// </summary>
public static class JournalTextCommands
{
    public static RegisteredTextCommand Tasks(FixtureJournal journal) =>
        new("tasks", text => text == "/tasks", (text, run) => journal.InspectTasks(run));

    public static RegisteredTextCommand Version(string version) =>
        new("version", text => text == "/version", (text, run) => new Reply($"Custom Harness {version}", run));
}
