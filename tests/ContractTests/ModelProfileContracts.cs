using Harness.Core;
using Harness.Infrastructure;

internal static class ModelProfileContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        var journal = new FixtureJournal(directory);
        var firstRoute = new ModelRoute("profile-a", "model-v1");
        var secondRoute = new ModelRoute("profile-b", "model-v2");
        var thirdRoute = new ModelRoute("profile-c", "model-v3");
        journal.SetCatalog([firstRoute, secondRoute, thirdRoute]);

        var project = new ProjectContext(Path.Combine(directory, "project"), "base-commit", false);
        journal.Execute(new(Guid.NewGuid(), "", new ProjectSelection(project.Root, project.BaseCommit)), project);

        var appProfile = new ProjectModelProfile(firstRoute, [firstRoute], firstRoute,
            Fallbacks: new(secondRoute, thirdRoute, secondRoute));
        var appSave = new Command(Guid.NewGuid(), "", SaveProfile: new(null, appProfile));
        var firstApplication = journal.Execute(appSave);
        check(firstApplication.Profile?.Revision == 1 && firstApplication.ProfileHistory?.Length == 1 &&
            firstApplication.ProfileHistory[0].CommandId == appSave.Id,
            "application profile saves create a revision with an idempotency key");
        _ = journal.Execute(appSave);

        var projectProfile = new ProjectModelProfile(secondRoute, Fallbacks: new(thirdRoute));
        var projectSave = new Command(Guid.NewGuid(), "", SaveProfile: new(project, projectProfile));
        var firstProject = journal.Execute(projectSave);
        check(firstProject.Profile?.Revision == 1 && firstProject.ProfileHistory?.Length == 1 &&
            firstProject.ProfileHistory[0].Scope == "project",
            "project profile revisions advance independently from application revisions");

        var launch = journal.Execute(new(Guid.NewGuid(), "/run-csv"));
        var launchedModels = launch.Run?.Models;
        var launchedRevisions = launch.Run?.ProfileRevisions;
        var effectiveFallbacks = new ModelFallbackProfile(thirdRoute, thirdRoute, secondRoute);
        check(launchedRevisions == new ModelProfileRevisionSnapshot(1, 1) &&
            launchedModels?.Planner == secondRoute && launchedModels?.Workers?.SequenceEqual([firstRoute]) == true &&
            launchedModels?.Fallbacks == effectiveFallbacks,
            "launched run freezes effective model selections, inherited and overridden fallbacks, and both profile revisions");

        var nextAppProfile = appProfile with { Workers = [secondRoute], Fallbacks = new(firstRoute, secondRoute, firstRoute) };
        var secondAppSave = journal.Execute(new(Guid.NewGuid(), "", SaveProfile: new(null, nextAppProfile)));
        var nextProjectProfile = projectProfile with { Planner = firstRoute, Fallbacks = new(secondRoute, firstRoute, thirdRoute) };
        var secondProjectSave = journal.Execute(new(Guid.NewGuid(), "", SaveProfile: new(project, nextProjectProfile)));
        check(secondAppSave.Profile?.Revision == 2 && secondProjectSave.Profile?.Revision == 2 &&
            launchedModels?.Workers?.SequenceEqual([firstRoute]) == true &&
            launchedRevisions == new ModelProfileRevisionSnapshot(1, 1) &&
            launchedModels?.Fallbacks == effectiveFallbacks &&
            secondAppSave.Profile?.Fallbacks == nextAppProfile.Fallbacks &&
            secondProjectSave.Profile?.Fallbacks == nextProjectProfile.Fallbacks,
            "later fallback edits persist in revisions without altering a launched run snapshot");

        var projectHistory = journal.Execute(new(Guid.NewGuid(), "/profile history"));
        var applicationHistory = journal.Execute(new(Guid.NewGuid(), "/app-profile history"));
        check(projectHistory.ProfileHistory?.Select(item => item.Revision).SequenceEqual([1, 2]) == true &&
            applicationHistory.ProfileHistory?.Select(item => item.Revision).SequenceEqual([1, 2]) == true,
            "profile history queries return ordered per-scope revisions");

        journal = new FixtureJournal(directory);
        journal.SetCatalog([firstRoute, secondRoute]);
        var reopenedProjectHistory = journal.Execute(new(Guid.NewGuid(), "/profile history"));
        var reopenedApplication = journal.Execute(new(Guid.NewGuid(), "/app-profile"));
        var reopenedStatus = journal.Execute(new(Guid.NewGuid(), "/status"));
        _ = journal.Execute(appSave);
        var afterReplay = journal.Execute(new(Guid.NewGuid(), "/app-profile history"));
        check(reopenedProjectHistory.ProfileHistory?.Length == 2 && reopenedApplication.Profile?.Revision == 2 &&
            reopenedApplication.Profile?.Fallbacks == nextAppProfile.Fallbacks &&
            reopenedProjectHistory.ProfileHistory?.Last().Profile.Fallbacks == nextProjectProfile.Fallbacks &&
            reopenedStatus.Run?.ProfileRevisions == new ModelProfileRevisionSnapshot(1, 1) &&
            afterReplay.ProfileHistory?.Length == 2,
            "fallback profile history and launch snapshots survive reopen without replay duplication");

        var commands = new FixtureJournal(Path.Combine(directory, "fallback-commands"));
        commands.SetCatalog([firstRoute, secondRoute, thirdRoute]);
        _ = commands.Execute(new(Guid.NewGuid(), "", new ProjectSelection(project.Root, project.BaseCommit)), project);
        var applicationFallback = commands.Execute(new(Guid.NewGuid(), "/app-profile planner-fallback profile-b/model-v2"));
        var projectFallback = commands.Execute(new(Guid.NewGuid(), "/profile worker-fallback profile-c/model-v3"));
        var clearProjectPlanner = commands.Execute(new(Guid.NewGuid(), "/profile planner-fallback none"));
        var applicationQuery = commands.Execute(new(Guid.NewGuid(), "/app-profile"));
        var projectQuery = commands.Execute(new(Guid.NewGuid(), "/profile"));
        var help = commands.Execute(new(Guid.NewGuid(), "/help"));
        check(applicationFallback.Profile?.Fallbacks?.Planner == secondRoute &&
            projectFallback.Profile?.Fallbacks?.Worker == thirdRoute &&
            clearProjectPlanner.Profile?.Fallbacks?.Planner == null &&
            applicationQuery.ProfileHistory?.Single().Profile.Fallbacks?.Planner == secondRoute &&
            projectQuery.Profile?.Fallbacks?.Worker == thirdRoute &&
            help.Message.Contains("planner-fallback", StringComparison.Ordinal) &&
            help.Message.Contains("worker-fallback", StringComparison.Ordinal),
            "fallback settings commands save, clear, query and document role routes");
    }
}
