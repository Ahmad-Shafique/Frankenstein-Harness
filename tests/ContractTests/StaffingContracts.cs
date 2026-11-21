using Harness.Core;
using Harness.Infrastructure;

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

    private static PlannedTask[] Chain(string name, int count) => Enumerable.Range(1, count)
        .Select(step => new PlannedTask($"{name}-{step}", "Change the fixture", step == 1 ? [] : [$"{name}-{step - 1}"],
            "Verify the fixture", EstimatedMinutes: 24 * 60)).ToArray();
}
