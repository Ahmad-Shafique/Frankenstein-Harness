using Harness.Core;
using Harness.Infrastructure;

internal static class ExtensionCommandContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);

        var baseline = new FixtureJournal(Path.Combine(directory, "baseline"));
        var baselineTasks = baseline.Execute(new(Guid.NewGuid(), "/tasks"));
        check(baselineTasks.Message == "No saved task plan.",
            "built-in read-only /tasks returns the no-plan result");
        var builtInReplayId = Guid.NewGuid();
        var builtInReplayFirst = baseline.Execute(new(builtInReplayId, "/tasks"));
        var builtInReplaySecond = baseline.Execute(new(builtInReplayId, "/tasks"));
        check(!ReferenceEquals(builtInReplayFirst, builtInReplaySecond),
            "built-in read-only /tasks re-executes on replay instead of serving a saved receipt");
        var baselineModels = baseline.Execute(new(Guid.NewGuid(), "/models"));
        var baselineProviders = baseline.Execute(new(Guid.NewGuid(), "/providers"));
        var baselineTaskSyntax = baseline.Execute(new(Guid.NewGuid(), "/task"));
        var baselineModelsNonTarget = baseline.Execute(new(Guid.NewGuid(), "/models not-a-target"));

        var journal = new FixtureJournal(Path.Combine(directory, "registry"));
        journal.Register(JournalTextCommands.Tasks(journal));
        journal.Register(JournalTextCommands.Version("test 1.2.3+fixture"));
        journal.Register(JournalTextCommands.Task(journal));
        journal.Register(JournalTextCommands.Models(journal));
        journal.Register(JournalTextCommands.Providers(journal));

        var tasks = journal.Execute(new(Guid.NewGuid(), "/tasks"));
        check(tasks.Message == baselineTasks.Message && tasks.Plan == null,
            "the registered /tasks command overrides the built-in branch with the identical read-only result");

        var version = journal.Execute(new(Guid.NewGuid(), "/version"));
        check(version.Message == "Frankenstein Harness test 1.2.3+fixture",
            "the registered /version command is dispatched purely through registration");

        var versionReplayId = Guid.NewGuid();
        var versionFirst = journal.Execute(new(versionReplayId, "/version"));
        var versionSecond = journal.Execute(new(versionReplayId, "/version"));
        check(versionFirst.Message == versionSecond.Message && !ReferenceEquals(versionFirst, versionSecond),
            "registered read-only commands re-execute on replay exactly like built-ins");

        var models = journal.Execute(new(Guid.NewGuid(), "/models"));
        check(models.Message == baselineModels.Message &&
            (models.Models ?? []).SequenceEqual(baselineModels.Models ?? []),
            "the registered /models command preserves the built-in catalog result");
        var providers = journal.Execute(new(Guid.NewGuid(), "/providers"));
        check(providers.Message == baselineProviders.Message,
            "the registered /providers command preserves the built-in no-connections result");
        var taskSyntax = journal.Execute(new(Guid.NewGuid(), "/task"));
        check(taskSyntax.Message == baselineTaskSyntax.Message,
            "the registered /task command preserves the built-in syntax reply");
        var modelsNonTarget = journal.Execute(new(Guid.NewGuid(), "/models not-a-target"));
        check(modelsNonTarget.Message == baselineModelsNonTarget.Message,
            "the registered /models matcher preserves the built-in non-binding-target fallthrough");

        var duplicateRejected = false;
        try { journal.Register(JournalTextCommands.Version("other")); }
        catch (InvalidOperationException) { duplicateRejected = true; }
        check(duplicateRejected, "duplicate command registration is rejected");

        var unknown = journal.Execute(new(Guid.NewGuid(), "/definitely-not-a-command"));
        check(unknown.Message == "Use /help for available commands.",
            "unregistered commands keep the built-in unknown-command reply");
    }
}
