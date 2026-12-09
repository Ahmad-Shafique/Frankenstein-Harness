using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    private static bool Exact(string text, string command) => text == command;

    private static bool ExactOrPrefix(string text, string command) =>
        text == command || text.StartsWith(command + " ", StringComparison.Ordinal);

    private static bool Prefix(string text, string command) =>
        text.StartsWith(command + " ", StringComparison.Ordinal);

    private static void RegisterSlowCommands(BuiltInCommandRegistry registry)
    {
        registry.Register(new("doctor-probe", "review",
            (_, text) => Exact(text, "/doctor"), SlowKind: SlowCommandKind.Doctor));
        registry.Register(new("changes", "review",
            (_, text) => ExactOrPrefix(text, "/changes"), SlowKind: SlowCommandKind.Changes));
        registry.Register(new("handoff", "review",
            (_, text) => ExactOrPrefix(text, "/handoff"), SlowKind: SlowCommandKind.Handoff));
        registry.Register(new("compare-fixture", "review",
            (_, text) => ExactOrPrefix(text, "/compare-fixture"), SlowKind: SlowCommandKind.FixtureComparison));
    }

    private static void RegisterRunCommands(BuiltInCommandRegistry registry)
    {
        registry.Register(new("help", "run",
            (_, text) => Exact(text, "/help"),
            (journal, _, _, run) => journal.HelpReply(run)));
        registry.Register(new("status", "run",
            (_, text) => Exact(text, "/status"),
            (journal, _, _, _) => journal.StatusReply()));
        registry.Register(new("lifecycle", "run",
            (_, text) => text is "/pause" or "/resume" or "/cancel" || Prefix(text, "/cancel"),
            (journal, commandId, text, run) => journal.ChangeLifecycle(commandId, text, run)));
        registry.Register(new("report", "run",
            (_, text) => Exact(text, "/report"),
            (journal, _, _, run) => journal.ReportReply(run)));
        registry.Register(new("goal-read", "run",
            (_, text) => Exact(text, "/goal"),
            (_, _, _, run) => new(run?.Goal ?? "No active goal.", run)));
        registry.Register(new("goal-write", "run",
            (_, text) => Prefix(text, "/goal"),
            (journal, commandId, text, run) => journal.GoalCommand(commandId, text, run)));
        registry.Register(new("steer", "run",
            (_, text) => Prefix(text, "/steer"),
            (journal, commandId, text, run) => journal.SteerCommand(commandId, text, run)));
    }

    private static void RegisterProjectAndPlanCommands(BuiltInCommandRegistry registry)
    {
        registry.Register(new("tasks", "plan",
            (_, text) => Exact(text, "/tasks"),
            (journal, _, _, run) => journal.InspectTasks(run)));
        registry.Register(new("task", "plan",
            (_, text) => ExactOrPrefix(text, "/task"),
            (journal, _, text, run) => journal.InspectTask(text, run)));
        registry.Register(new("run-csv", "project",
            (_, text) => text is "/run-csv" or "/run-csv-live" || Prefix(text, "/run-csv-live"),
            (journal, commandId, text, run) => journal.RunCsvCommand(commandId, text, run)));
        registry.Register(new("plan-project", "project",
            (_, text) => Prefix(text, "/plan-project"),
            (journal, commandId, text, run) => journal.PlanProjectCommand(commandId, text, run)));
        registry.Register(new("execute-plan", "project",
            (_, text) => ExactOrPrefix(text, "/execute-plan"),
            (journal, commandId, text, run) => journal.ExecutePlanCommand(commandId, text, run)));
        registry.Register(new("isolation", "project",
            (_, text) => ExactOrPrefix(text, "/isolation"),
            (journal, commandId, text, run) => journal.IsolationCommand(commandId, text, run)));
        registry.Register(new("planning", "plan",
            (_, text) => ExactOrPrefix(text, "/planning"),
            (journal, commandId, text, run) => journal.Planning(commandId, text, run)));
        registry.Register(new("approvals", "plan",
            (_, text) => Exact(text, "/approvals"),
            (journal, _, _, run) => journal.ApprovalsReply(run)));
        registry.Register(new("approval-decision", "plan",
            (_, text) => Prefix(text, "/approve") || Prefix(text, "/deny"),
            (journal, commandId, text, run) => journal.DecideApproval(commandId, text, run)));
        registry.Register(new("undo", "plan",
            (_, text) => ExactOrPrefix(text, "/undo"),
            (journal, commandId, text, run) => journal.UndoAction(commandId, text, run)));
    }

    private static void RegisterStaffingCommands(BuiltInCommandRegistry registry)
    {
        registry.Register(new("workers", "staffing",
            (_, text) => ExactOrPrefix(text, "/workers"),
            (journal, commandId, text, run) => journal.Workers(commandId, text, run)));
        registry.Register(new("estimate", "staffing",
            (_, text) => ExactOrPrefix(text, "/estimate"),
            (journal, commandId, text, run) => journal.RemainingEffort(commandId, text, run)));
        registry.Register(new("estimate-review", "staffing",
            (_, text) => ExactOrPrefix(text, "/estimate-review"),
            (journal, commandId, text, run) => journal.RemainingReviewEffort(commandId, text, run)));
        registry.Register(new("deadline", "staffing",
            (_, text) => ExactOrPrefix(text, "/deadline"),
            (journal, commandId, text, run) => journal.Deadline(commandId, text, run)));
    }

    private static void RegisterModelAndUsageCommands(BuiltInCommandRegistry registry)
    {
        registry.Register(new("profile", "models",
            (_, text) => ExactOrPrefix(text, "/profile"),
            (journal, commandId, text, run) => journal.ModelProfile(commandId, text, run, application: false)));
        registry.Register(new("app-profile", "models",
            (_, text) => ExactOrPrefix(text, "/app-profile"),
            (journal, commandId, text, run) => journal.ModelProfile(commandId, text, run, application: true)));
        registry.Register(new("price", "usage",
            (_, text) => ExactOrPrefix(text, "/price"),
            (journal, commandId, text, run) => journal.Price(commandId, text, run)));
        registry.Register(new("charge", "usage",
            (_, text) => ExactOrPrefix(text, "/charge"),
            (journal, commandId, text, run) => journal.ReconcileCharge(commandId, text, run)));
        registry.Register(new("budget", "usage",
            (_, text) => Exact(text, "/budget"),
            (journal, _, _, run) => journal.BudgetReply(run)));
        registry.Register(new("usage", "usage",
            (_, text) => ExactOrPrefix(text, "/usage"),
            (journal, _, text, run) => journal.QueryUsage(text, run)));
        registry.Register(new("providers", "models",
            (_, text) => Exact(text, "/providers"),
            (journal, _, _, run) => journal.InspectProviders(run)));
        registry.Register(new("models", "models",
            (journal, text) => Exact(text, "/models") || (Prefix(text, "/models") && journal.IsBindingTarget(text[8..])),
            (journal, _, text, run) => journal.InspectModels(text, run)));
        registry.Register(new("model", "models",
            (_, text) => Prefix(text, "/model"),
            (journal, commandId, text, run) => journal.SwitchModel(commandId, text, run)));
    }

    private static void RegisterReviewAndHistoryCommands(BuiltInCommandRegistry registry)
    {
        registry.Register(new("sessions", "history",
            (_, text) => ExactOrPrefix(text, "/sessions"),
            (journal, _, text, run) => journal.InspectSessions(text, run)));
        registry.Register(new("session", "history",
            (_, text) => ExactOrPrefix(text, "/session"),
            (journal, _, text, run) => journal.InspectSession(text, run)));
        registry.Register(new("comments", "review",
            (_, text) => Exact(text, "/comments"),
            (journal, _, _, run) => journal.InspectComments(run)));
        registry.Register(new("comment", "review",
            (_, text) => Prefix(text, "/comment"),
            (journal, commandId, text, run) => journal.CommentAction(commandId, text, run)));
        registry.Register(new("questions", "review",
            (_, text) => Exact(text, "/questions"),
            (journal, _, _, run) => journal.InspectQuestions(run)));
        registry.Register(new("proposals", "review",
            (_, text) => Exact(text, "/proposals"),
            (journal, _, _, run) => journal.InspectProposals(run)));
        registry.Register(new("proposal", "review",
            (_, text) => Prefix(text, "/proposal"),
            (journal, commandId, text, run) => journal.ReviewProposal(commandId, text, run)));
        registry.Register(new("artifacts", "review",
            (_, text) => Exact(text, "/artifacts"),
            (journal, _, _, run) => journal.InspectArtifacts(run)));
        registry.Register(new("verdicts", "review",
            (_, text) => Exact(text, "/verdicts"),
            (journal, _, _, run) => journal.InspectVerdicts(run)));
        registry.Register(new("doctor-args", "review",
            (_, text) => Prefix(text, "/doctor"),
            (journal, commandId, text, run) => journal.RunDoctor(commandId, text, run)));
        registry.Register(new("explain", "review",
            (_, text) => ExactOrPrefix(text, "/explain"),
            (journal, _, text, run) => journal.InspectDecisions(text, run)));
        registry.Register(new("activity", "history",
            (_, text) => Exact(text, "/activity"),
            (journal, _, _, run) => journal.InspectDesktopActivity(run)));
        registry.Register(new("compare", "review",
            (_, text) => ExactOrPrefix(text, "/compare"),
            (journal, commandId, text, run) => journal.CompareCommand(commandId, text, run)));
        registry.Register(new("workflows", "history",
            (_, text) => Exact(text, "/workflows"),
            (journal, _, _, _) => journal.InspectWorkflows()));
        registry.Register(new("search", "history",
            (_, text) => ExactOrPrefix(text, "/search"),
            (journal, _, text, run) => journal.SearchHistory(text, run)));
    }
}
