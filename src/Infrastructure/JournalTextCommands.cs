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
        new("version", text => text == "/version", (text, run) => new Reply($"Frankenstein Harness {version}", run));

    public static RegisteredTextCommand Task(FixtureJournal journal) =>
        new("task", text => text == "/task" || text.StartsWith("/task ", StringComparison.Ordinal),
            (text, run) => journal.InspectTask(text, run));

    public static RegisteredTextCommand Models(FixtureJournal journal) =>
        new("models", text => text == "/models" || (text.StartsWith("/models ", StringComparison.Ordinal) &&
                journal.IsBindingTarget(text[8..])),
            (text, run) => journal.InspectModels(text, run));

    public static RegisteredTextCommand Providers(FixtureJournal journal) =>
        new("providers", text => text == "/providers", (text, run) => journal.InspectProviders(run));
}
