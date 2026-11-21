using Harness.Core;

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

    private static PlannedTask[] Chain(string name, int count) => Enumerable.Range(1, count)
        .Select(step => new PlannedTask($"{name}-{step}", "Change the fixture", step == 1 ? [] : [$"{name}-{step - 1}"],
            "Verify the fixture", EstimatedMinutes: 24 * 60)).ToArray();
}
