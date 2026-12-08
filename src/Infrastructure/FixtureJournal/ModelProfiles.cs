using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    private ProjectModelProfile? SelectedProfile() =>
        state.Project == null ? null : state.Profiles?.GetValueOrDefault(state.Project.Root.ToUpperInvariant());

    private ProjectModelProfile? EffectiveProfile()
    {
        var project = SelectedProfile();
        var application = state.ApplicationProfile;
        if (project == null) return application;
        if (application == null) return project;
        var projectFallbacks = project.Fallbacks ?? new ModelFallbackProfile();
        var applicationFallbacks = application.Fallbacks ?? new ModelFallbackProfile();
        return new(project.Planner ?? application.Planner,
            project.Workers is { Length: > 0 } ? project.Workers : application.Workers,
            project.Reviewer ?? application.Reviewer, project.Revision,
            new(projectFallbacks.Planner ?? applicationFallbacks.Planner,
                projectFallbacks.Worker ?? applicationFallbacks.Worker,
                projectFallbacks.Reviewer ?? applicationFallbacks.Reviewer));
    }

    private static ModelRoute[] ProfileRoutes(ProjectModelProfile profile) =>
        new[] { profile.Planner, profile.Reviewer, profile.Fallbacks?.Planner, profile.Fallbacks?.Worker, profile.Fallbacks?.Reviewer }
            .OfType<ModelRoute>().Concat(profile.Workers ?? []).Distinct().ToArray();

    private ModelProfileRevisionSnapshot CurrentProfileRevisions() =>
        new(state.ApplicationProfile?.Revision ?? 0, SelectedProfile()?.Revision ?? 0);

    private ModelProfileRevision[] ProfileRevisions(string scope, ProjectContext? project) =>
        (state.ProfileHistory ?? []).Where(revision => revision.Scope == scope &&
            (scope == "application" || project != null &&
                string.Equals(revision.ProjectRoot, project.Root, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(revision => revision.Revision).ToArray();

    private Reply ModelProfile(Guid id, string text, FixtureRun? run, bool application)
    {
        var project = application ? null : state.Project;
        if (!application && project == null) return new("Select a project first.", run);
        var profile = (application ? state.ApplicationProfile : SelectedProfile()) ?? new ProjectModelProfile();
        var command = application ? "/app-profile" : "/profile";
        if (text == $"{command} history")
        {
            var history = ProfileRevisions(application ? "application" : "project", project);
            var scope = application ? "application" : "project";
            var message = history.Length == 0 ? $"No saved {scope} model profile revisions." :
                string.Join(Environment.NewLine, history.Select(revision =>
                    $"r{revision.Revision} · {revision.SavedAt.UtcDateTime:u} · command {revision.CommandId:D}"));
            return new(message, run, Project: project, Profile: profile, ProfileHistory: history);
        }
        if (text == command)
            return new(JsonSerializer.Serialize(profile), run, Project: project, Models: Routes(), Profile: profile,
                ProfileHistory: ProfileRevisions(application ? "application" : "project", project));
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var profileRole = parts.Length > 1 ? parts[1] : "";
        var fallbackRole = profileRole switch
        {
            "planner-fallback" => "planner",
            "worker-fallback" => "worker",
            "reviewer-fallback" => "reviewer",
            _ => null
        };
        var fallbackCommand = fallbackRole != null;
        if (parts.Length < 3 || parts[1] is not ("planner" or "workers" or "reviewer" or
                "planner-fallback" or "worker-fallback" or "reviewer-fallback") ||
            (parts[1] != "workers" && parts.Length != 3) || parts.Length > 22)
            return new($"Use {command} planner|workers|reviewer|planner-fallback|worker-fallback|reviewer-fallback <connection>/<model> [...]. Use none to clear this profile's fallback; project profiles otherwise inherit the application fallback.", run);

        if (fallbackCommand && parts[2] == "none")
        {
            var fallbacks = profile.Fallbacks ?? new ModelFallbackProfile();
            profile = profile with
            {
                Fallbacks = fallbackRole switch
                {
                    "planner" => fallbacks with { Planner = null },
                    "worker" => fallbacks with { Worker = null },
                    _ => fallbacks with { Reviewer = null }
                }
            };
            return SaveModelProfile(id, project, profile, run);
        }

        var selected = new List<ModelRoute>();
        foreach (var key in parts.Skip(2))
        {
            var route = Routes().FirstOrDefault(candidate => $"{candidate.ConnectionId}/{candidate.ModelId}" == key);
            if (route == null) return new($"Model route unavailable: {key}.", run);
            selected.Add(route);
        }
        profile = parts[1] switch
        {
            "planner" => profile with { Planner = selected[0] },
            "workers" => profile with { Workers = selected.ToArray() },
            "reviewer" => profile with { Reviewer = selected[0] },
            "planner-fallback" => profile with { Fallbacks = (profile.Fallbacks ?? new()) with { Planner = selected[0] } },
            "worker-fallback" => profile with { Fallbacks = (profile.Fallbacks ?? new()) with { Worker = selected[0] } },
            _ => profile with { Fallbacks = (profile.Fallbacks ?? new()) with { Reviewer = selected[0] } }
        };
        return SaveModelProfile(id, project, profile, run);
    }

    private Reply SaveModelProfile(Guid id, ProjectContext? project, ProjectModelProfile profile, FixtureRun? run)
    {
        if (project == null)
        {
            var revisionNumber = checked(Math.Max(state.ApplicationProfile?.Revision ?? 0,
                (state.ProfileHistory ?? []).Where(item => item.Scope == "application")
                    .Select(item => item.Revision).DefaultIfEmpty(0).Max()) + 1);
            var savedProfile = profile with { Revision = revisionNumber, Workers = profile.Workers?.ToArray() };
            var revision = new ModelProfileRevision("application", revisionNumber, DateTimeOffset.UtcNow, id, savedProfile);
            ModelProfileRevision[] history = [.. state.ProfileHistory ?? [], revision];
            var applicationReply = new Reply("Application model profile saved.", run,
                Profile: savedProfile, ProfileHistory: history.Where(item => item.Scope == "application").ToArray());
            Save(state with { ApplicationProfile = savedProfile, ProfileHistory = history,
                Receipts = new(state.Receipts) { [id] = applicationReply } });
            return applicationReply;
        }
        var projectKey = project.Root.ToUpperInvariant();
        var currentProjectProfile = state.Profiles?.GetValueOrDefault(projectKey);
        var projectRevisionNumber = checked(Math.Max(currentProjectProfile?.Revision ?? 0,
            (state.ProfileHistory ?? []).Where(item => item.Scope == "project" &&
                    string.Equals(item.ProjectRoot, project.Root, StringComparison.OrdinalIgnoreCase))
                .Select(item => item.Revision).DefaultIfEmpty(0).Max()) + 1);
        var projectProfile = profile with { Revision = projectRevisionNumber, Workers = profile.Workers?.ToArray() };
        var projectRevision = new ModelProfileRevision("project", projectRevisionNumber, DateTimeOffset.UtcNow,
            id, projectProfile, project.Root);
        ModelProfileRevision[] nextHistory = [.. state.ProfileHistory ?? [], projectRevision];
        var profiles = new Dictionary<string, ProjectModelProfile>(state.Profiles ?? [])
        {
            [projectKey] = projectProfile
        };
        var reply = new Reply("Project model profile saved.", run,
            Project: project, Profile: projectProfile,
            ProfileHistory: nextHistory.Where(item => item.Scope == "project" &&
                string.Equals(item.ProjectRoot, project.Root, StringComparison.OrdinalIgnoreCase)).ToArray());
        Save(state with { Profiles = profiles, ProfileHistory = nextHistory,
            Receipts = new(state.Receipts) { [id] = reply } });
        return reply;
    }

}
