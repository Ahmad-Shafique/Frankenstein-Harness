using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;
using System.Text.Json;

internal static class StaffingContracts
{
    public static void Run(Action<bool, string> check)
    {
        var plan = Enumerable.Range(1, 4).SelectMany(chain => Chain($"chain-{chain}", 7)).ToArray();
        foreach (var (days, count, forecast) in new[] { (30, 1, 28), (15, 2, 14), (7, 4, 7) })
        {
            var recommendation = StaffingForecast.Recommend(plan, TimeSpan.FromDays(days));
            check(recommendation.Workers == count && recommendation.Duration == TimeSpan.FromDays(forecast) &&
                recommendation.MeetsDeadline == true &&
                (count == 1 || recommendation.NextLowerDuration > TimeSpan.FromDays(days)),
                $"four independent chains meet {days} days with the lowest forecast of {count} workers in {forecast} days");
        }

        check(StaffingForecast.Recommend(Chain("serial", 28), TimeSpan.FromDays(7)) is
            { Workers: 1, MeetsDeadline: false, Reason: "The deadline is shorter than the longest dependency chain." } serial &&
            serial.Duration == TimeSpan.FromDays(28), "a serial chain remains serial under an infeasible deadline");
        check(StaffingForecast.Recommend(plan, null) is { Workers: 2, MeetsDeadline: null } &&
            StaffingForecast.Recommend(plan, TimeSpan.FromDays(7), maximumWorkers: 2) is
                { Workers: 2, MeetsDeadline: false }, "no deadline uses useful parallelism and capacity bounds the forecast");

        var shared = plan.Select(task => task with { ExclusiveResources = ["schema"] }).ToArray();
        check(StaffingForecast.Recommend(shared, TimeSpan.FromDays(7)) is { Workers: 1, MeetsDeadline: false } locked &&
            locked.Duration == TimeSpan.FromDays(28), "exclusive write resources prevent overlapping work");
        var independent = Enumerable.Range(1, 21).Select(index => Chain($"single-{index}", 1)[0]).ToArray();
        check(StaffingForecast.Recommend(independent, TimeSpan.FromDays(1)) is { Workers: 11, MeetsDeadline: false } bounded &&
            bounded.Duration == TimeSpan.FromDays(2), "the earliest bounded forecast breaks ties toward fewer workers");
        check(StaffingForecast.Recommend([independent[0] with { EstimatedMinutes = null }], TimeSpan.FromDays(1)) is
            { Duration: null, MeetsDeadline: null }, "unknown effort does not turn into a delivery promise");
    }

    public static void VerifyOwnership(string directory, Action<bool, string> check)
    {
        var start = new DateTimeOffset(2028, 1, 31, 10, 0, 0, TimeSpan.Zero);
        check(DeliveryDeadline.TryResolve("1mo", start, TimeZoneInfo.Utc, out var month) &&
            month == new DateTimeOffset(2028, 2, 29, 10, 0, 0, TimeSpan.Zero),
            "relative deadline uses a local calendar month");

        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var plan = Enumerable.Range(1, 4).SelectMany(chain => Chain($"chain-{chain}", 7))
            .Select(task => task with { EstimatedMinutes = 23 * 60 }).ToArray();
        journal.SavePlan(plan);
        var queue = new WorkQueue(plan);
        journal.AttachQueue(queue);
        Reply Send(string text, Guid? id = null) => journal.Execute(new(id ?? Guid.NewGuid(), text));
        check(Send("/deadline 15d").Workers is { Limit: 2, Staffing: { Manual: false, Recommendation.Workers: 2 } } &&
            Send("/deadline 7d").Workers is { Limit: 4, Staffing: { Manual: false, Recommendation.Workers: 4 } } &&
            Enumerable.Range(0, 4).All(_ => queue.ClaimTask() != null), "deadline changes the Auto limit and actual queue admission");

        var pinId = Guid.NewGuid();
        var pinned = Send("/workers 2", pinId);
        check(pinned.Workers is { Limit: 2, Active: 4, Draining: true, Staffing.Manual: true } &&
            queue.ClaimTask() == null && Send("/workers auto", pinId) == pinned &&
            Send("/deadline 6d").Workers is { Limit: 2, Staffing: { Manual: true, Recommendation.Workers: 4 } },
            "manual ownership drains workers and wins over revised forecasts and replay");

        journal = new FixtureJournal(directory, coding: true);
        var reopened = Send("/status").Workers!;
        check(reopened is { Limit: 2, Staffing: { Manual: true, Recommendation.Workers: 4 } } &&
            DeliveryDeadline.TryResolve("6d", reopened.Staffing!.StartedAt, TimeZoneInfo.Local, out var persistedTarget) &&
            reopened.Staffing.Deadline == persistedTarget,
            "deadline and manual ownership survive restart");
        queue = new WorkQueue(plan);
        journal.AttachQueue(queue);
        check(Send("/workers auto").Workers is { Limit: 4, Staffing.Manual: false } &&
            Enumerable.Range(0, 4).All(_ => queue.ClaimTask() != null), "returning to Auto restores admission using the saved plan");

        var runId = journal.Snapshot()!.Id;
        var stale = journal.Execute(new(Guid.NewGuid(), "/deadline none", ExpectedRunId: Guid.NewGuid()));
        check(stale.Message.Contains("selected run changed", StringComparison.Ordinal) &&
            journal.Snapshot()?.Staffing?.Deadline == reopened.Staffing?.Deadline,
            "a stale planning window cannot edit another run");
        var command = new Command(Guid.NewGuid(), "", LoadPlanningSkill: new(runId, "Method.md", "Estimate in minutes."));
        var skill = journal.Execute(command).Run!.Policy!.Skill!;
        Send("/planning instructions Prefer smaller tasks.");
        journal = new FixtureJournal(directory, coding: true);
        var policy = Send("/planning").Run!.Policy!;
        check(policy is { Revision: 2, Instructions: "Prefer smaller tasks." } &&
            policy.Skill == skill && skill.Sha256.Length == 64 && journal.Execute(command).Run?.Policy?.Revision == 1 &&
            Send("/planning unload").Run?.Policy is { Revision: 3, Skill: null, Instructions: "Prefer smaller tasks." } &&
            Send("/planning reset").Run?.Policy is { Revision: 4, Skill: null, Instructions: null },
            "planning skill and directions persist and reset independently with replay");
    }

    public static void VerifyProgress(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        PlannedTask[] plan =
        [
            new("format", "Shared schema", [], "Verify header", 5),
            new("export", "Write CSV", ["format"], "Verify export", 10),
            new("import", "Read CSV", ["format"], "Verify import", 10)
        ];
        WorkerStatus Status() => journal.Execute(new(Guid.NewGuid(), "/status")).Workers!;
        journal.SavePlan(plan);
        var queue = new WorkQueue(plan);
        journal.AttachQueue(queue);
        var format = new VerifiedIntegration("fixture-ref", "base", "format", directory);
        journal.RecordFormatIntent(format);
        check(Status().Staffing?.Recommendation?.Duration == TimeSpan.FromMinutes(15),
            "an integration intent leaves the original forecast intact");
        journal.MarkFormatPublished("format");
        var afterFormat = Status();
        journal.MarkFormatPublished("format");
        check(afterFormat is { Limit: 2, Staffing.Recommendation.Workers: 2 } &&
            afterFormat.Staffing!.Recommendation!.Duration == TimeSpan.FromMinutes(10) &&
            Status().Staffing?.Version == afterFormat.Staffing.Version,
            "published prerequisites shorten the forecast and replay adds no decision");

        journal.RecordTaskPublication("export", format with { Candidate = "export" });
        journal.MarkTaskPublished("export", "export");
        check(Status() is { Limit: 1, Staffing.Recommendation.Workers: 1 } && queue.Occupancy.Limit == 1,
            "publication shrinks the effective Auto limit through the attached queue");
        journal.Execute(new(Guid.NewGuid(), "/workers 3"));
        journal.RecordTaskPublication("import", format with { Candidate = "import" });
        journal.MarkTaskPublished("import", "import");
        journal = new FixtureJournal(directory, coding: true);
        check(Status() is { Limit: 3, Staffing: { Manual: true, Recommendation.Workers: 1 } } done &&
            done.Staffing!.Recommendation!.Duration == TimeSpan.Zero,
            "publication preserves a manual pin and persists zero remaining work");
    }

    public static async Task VerifyPlannerFenceAsync(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory);
        journal.StartCoding();
        journal.Execute(new(Guid.NewGuid(), "/steer planner Preserve the shared interface."));
        var requests = 0;
        var connection = new ScriptedConnection("fixture", "planner", input =>
        {
            using var document = JsonDocument.Parse(input);
            var planning = document.RootElement.GetProperty("planning");
            requests++;
            if (requests == 1)
            {
                if (planning.GetProperty("policyRevision").GetInt64() != 0)
                    throw new InvalidOperationException("Expected the original planning policy.");
                journal.Execute(new(Guid.NewGuid(), "/planning instructions Use the revised estimate."));
            }
            else if (planning.GetProperty("userInstructions").GetString() != "Use the revised estimate.")
                throw new InvalidOperationException("Replacement plan did not receive the updated policy.");
            if (requests == 2)
                journal.Execute(new(Guid.NewGuid(), "/steer planner Keep checks local."));
            var expectedDirections = requests < 3 ? 1 : 2;
            if (document.RootElement.GetProperty("direction").GetArrayLength() != expectedDirections)
                throw new InvalidOperationException("Replacement plan lost an undelivered direction.");
            return JsonSerializer.Serialize(new PlannedTask[]
            {
                new("edit", "Edit the fixture", [], "Verify the fixture", requests == 1 ? 50 : 10)
            });
        });
        var catalog = new ModelCatalog();
        await catalog.RefreshAsync(connection);
        var route = new ModelRoute(connection.Id, "planner");
        journal.SetCatalog([route]);
        var turns = new TrackedModelTurns(new ModelRouter(catalog, [connection]), journal);
        var plan = await ModelPlanner.PlanAsync(turns, route, () => journal.Snapshot()!.Goal, _ => { },
            text => journal.RecordCodingEvent(text), snapshot: journal.Snapshot, accept: journal.TryAcceptPlan);
        var persisted = new FixtureJournal(directory);
        check(requests == 3 && plan.Single().EstimatedMinutes == 10 &&
            persisted.SavedPlan()?.Single().EstimatedMinutes == 10 &&
            persisted.Snapshot()?.Events.Count(item => item.Kind == "Plan accepted") == 1 &&
            persisted.Snapshot()?.Events.Count(item => item.Text == "plan superseded by updated run inputs") == 2,
            "in-flight policy and steering changes supersede outdated plans before acceptance");
        var events = persisted.Snapshot()!.Events;
        var accepted = events.Single(item => item.Kind == "Plan accepted");
        var delivered = events.Where(item => item.Kind == "Direction delivered").ToArray();
        check(persisted.Pending("planner").Length == 0 && delivered.Length == 2 && accepted.RequestId != null &&
            delivered.All(item => item.RequestId == accepted.RequestId && item.Number < accepted.Number),
            "only the accepted planner request acknowledges both steering messages after reopen");
    }

    private static PlannedTask[] Chain(string name, int count) => Enumerable.Range(1, count)
        .Select(step => new PlannedTask($"{name}-{step}", "Change the fixture", step == 1 ? [] : [$"{name}-{step - 1}"],
            "Verify the fixture", EstimatedMinutes: 24 * 60)).ToArray();
}
