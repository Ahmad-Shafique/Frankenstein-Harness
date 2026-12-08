using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    private ModelAttempt[] UsageFor(FixtureRun? run) =>
        (state.Attempts ?? []).Where(attempt => attempt.RunId == run?.Id &&
            attempt.Outcome is not (AttemptOutcome.Pending or AttemptOutcome.NotSent)).ToArray();

    private Reply QueryUsage(string text, FixtureRun? run)
    {
        const string help = "Use /usage [--all] [--run id] [--project path] [--since time] [--until time] [--timezone id] [--by model|role|connection|task|run|project] [--role planner|worker|reviewer] [--model connection/model] [--task id] [--attempt id] [--purpose \"operation purpose\"]. Quote paths and purpose text that contain spaces. Times may be ISO 8601 with an offset, or local wall time interpreted in --timezone.";
        if (!TrySplitUsageQuery(text, out var fields))
            return new(help, run);
        var filters = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var offset = 1; offset < fields.Length;)
        {
            if (fields[offset] == "--all")
            {
                if (!filters.TryAdd("--all", "true")) return new(help, run);
                offset++;
                continue;
            }
            if (offset + 1 >= fields.Length || fields[offset] is not ("--run" or "--project" or "--since" or "--until" or "--timezone" or
                    "--by" or "--role" or "--model" or "--task" or "--attempt" or "--purpose") ||
                fields[offset + 1].StartsWith("--", StringComparison.Ordinal) ||
                !filters.TryAdd(fields[offset], fields[offset + 1]))
                return new(help, run);
            offset += 2;
        }
        var by = filters.GetValueOrDefault("--by");
        var role = filters.GetValueOrDefault("--role");
        var model = filters.GetValueOrDefault("--model");
        var task = filters.GetValueOrDefault("--task");
        var purpose = filters.GetValueOrDefault("--purpose");
        if (purpose is { Length: 0 }) return new(help, run);
        var allRuns = filters.ContainsKey("--all");
        Guid? runId = null;
        if (filters.TryGetValue("--run", out var runText))
        {
            if (!Guid.TryParse(runText, out var parsedRun)) return new(help, run);
            runId = parsedRun;
        }
        string? projectPath = null;
        if (filters.TryGetValue("--project", out var projectText))
        {
            if (string.IsNullOrWhiteSpace(projectText)) return new(help, run);
            try { projectPath = CanonicalProjectPath(projectText); }
            catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
            { return new(help, run); }
        }
        var timeZoneId = filters.GetValueOrDefault("--timezone") ?? "UTC";
        TimeZoneInfo timeZone;
        try { timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId); }
        catch (Exception error) when (error is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        { return new(help, run); }
        DateTimeOffset? since = null;
        if (filters.TryGetValue("--since", out var sinceText))
        {
            if (!TryParseUsageInstant(sinceText, timeZone, out var parsedSince)) return new(help, run);
            since = parsedSince;
        }
        DateTimeOffset? until = null;
        if (filters.TryGetValue("--until", out var untilText))
        {
            if (!TryParseUsageInstant(untilText, timeZone, out var parsedUntil)) return new(help, run);
            until = parsedUntil;
        }
        if (since is { } start && until is { } end && start > end) return new(help, run);
        Guid? attemptId = null;
        if (filters.TryGetValue("--attempt", out var attemptText))
        {
            if (!Guid.TryParse(attemptText, out var parsedAttempt)) return new(help, run);
            attemptId = parsedAttempt;
        }
        if (by is not (null or "model" or "role" or "connection" or "task" or "run" or "project") ||
            role is not (null or "planner" or "worker" or "reviewer"))
            return new(help, run);

        var allAttempts = (state.Attempts ?? []).Where(attempt =>
            attempt.Outcome is not (AttemptOutcome.Pending or AttemptOutcome.NotSent)).ToArray();
        var historicalScope = allRuns || runId != null || projectPath != null || since != null || until != null || attemptId != null;
        var all = historicalScope ? allAttempts : UsageFor(run);
        var firstByOperation = new HashSet<Guid>();
        var retryIds = allAttempts.Where(attempt => !firstByOperation.Add(attempt.OperationId)).Select(attempt => attempt.Id).ToHashSet();
        var selected = all.Where(attempt => (role == null || attempt.Role == role) &&
            (model == null || ModelKey(attempt) == model) && (task == null || attempt.TaskId == task) &&
            (attemptId == null || attempt.Id == attemptId) &&
            (purpose == null || string.Equals(attempt.Purpose, purpose, StringComparison.OrdinalIgnoreCase)) &&
            (runId == null || attempt.RunId == runId) &&
            (projectPath == null || attempt.ProjectRoot != null &&
                string.Equals(CanonicalProjectPath(attempt.ProjectRoot), projectPath, StringComparison.OrdinalIgnoreCase)) &&
            (since == null || attempt.CreatedAt >= since) && (until == null || attempt.CreatedAt <= until)).ToArray();
        var usage = UsageSummary.From(selected, retryIds);
        var groups = by == null ? [] : selected.GroupBy(attempt => by switch
            {
                "role" => attempt.Role,
                "connection" => attempt.Route.ConnectionId,
                "task" => attempt.TaskId ?? "(no task)",
                "run" => attempt.RunId.ToString("D"),
                "project" => attempt.ProjectRoot ?? "(no project)",
                _ => ModelKey(attempt)
            })
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new UsageGroup(group.Key, UsageSummary.From(group, retryIds))).ToArray();
        var details = selected.OrderBy(attempt => attempt.CreatedAt).ThenBy(attempt => attempt.Id)
            .Select(UsageAttemptDetail.From).ToArray();
        var filterSummary = new List<string>();
        if (allRuns) filterSummary.Add("all runs and projects");
        if (runId is { } selectedRun) filterSummary.Add($"run {selectedRun:D}");
        if (projectPath != null) filterSummary.Add($"project {projectPath}");
        if (since != null || until != null)
            filterSummary.Add($"window {since?.ToString("O") ?? "beginning"} through {until?.ToString("O") ?? "now"} ({timeZoneId})");
        var message = string.Join(Environment.NewLine,
            (filterSummary.Count == 0 ? Array.Empty<string>() : [$"Filters · {string.Join("; ", filterSummary)}"])
            .Append(UsageText.Detailed(usage))
            .Concat(groups.Select(group => $"{group.Key} · {UsageText.Detailed(group.Usage)}"))
            .Append(details.Length == 0 ? "Attempts: none" : "Attempts")
            .Concat(details.Select(UsageText.Attempt)));
        return new(message, run, usage, Breakdown: new(by, groups, role, model, task, details, purpose, attemptId,
            runId, projectPath, since, until, timeZoneId, allRuns));

        static string ModelKey(ModelAttempt attempt) =>
            $"{attempt.Route.ConnectionId}/{attempt.ResolvedModel ?? attempt.Route.ModelId}";
    }

    private static string CanonicalProjectPath(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool TryParseUsageInstant(string text, TimeZoneInfo timeZone, out DateTimeOffset instant)
    {
        if (HasExplicitOffset(text) && DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var withOffset))
        {
            instant = withOffset.ToUniversalTime();
            return true;
        }
        if (!DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var localTime))
        {
            instant = default;
            return false;
        }
        localTime = DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified);
        if (timeZone.IsInvalidTime(localTime) || timeZone.IsAmbiguousTime(localTime))
        {
            instant = default;
            return false;
        }
        instant = new DateTimeOffset(localTime, timeZone.GetUtcOffset(localTime)).ToUniversalTime();
        return true;
    }

    private static bool HasExplicitOffset(string text)
    {
        if (text.EndsWith('Z') || text.EndsWith('z')) return true;
        var timeStart = Math.Max(text.IndexOf('T'), text.IndexOf(' '));
        return timeStart >= 0 && Math.Max(text.LastIndexOf('+'), text.LastIndexOf('-')) > timeStart;
    }

    private static bool TrySplitUsageQuery(string text, out string[] fields)
    {
        var values = new List<string>();
        var value = new StringBuilder();
        var quoted = false;
        var started = false;
        foreach (var character in text)
        {
            if (character == '"')
            {
                quoted = !quoted;
                started = true;
            }
            else if (char.IsWhiteSpace(character) && !quoted)
            {
                if (!started) continue;
                values.Add(value.ToString());
                value.Clear();
                started = false;
            }
            else
            {
                value.Append(character);
                started = true;
            }
        }
        if (quoted)
        {
            fields = [];
            return false;
        }
        if (started) values.Add(value.ToString());
        fields = values.ToArray();
        return fields.Length > 0;
    }

    private Reply Price(Guid commandId, string text, FixtureRun? run)
    {
        var fields = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        const string help = "Use /price list, /price history <connection> <model>, or /price set <connection> <model> <currency> <input-per-million> <output-per-million> [cached-input-per-million].";
        if (fields.Length == 1 || fields is ["/price", "list"])
        {
            var latest = (state.PriceRevisions ?? []).GroupBy(price => price.Route)
                .Select(group => group.OrderByDescending(price => price.Revision).First())
                .OrderBy(price => price.Route.ConnectionId, StringComparer.Ordinal)
                .ThenBy(price => price.Route.ModelId, StringComparer.Ordinal).ToArray();
            return new(latest.Length == 0 ? "No model prices configured." : string.Join(Environment.NewLine,
                latest.Select(FormatPrice)), run);
        }
        if (fields is ["/price", "history", var connection, var model])
        {
            var history = (state.PriceRevisions ?? []).Where(price => price.Route == new ModelRoute(connection, model))
                .OrderBy(price => price.Revision).ToArray();
            return new(history.Length == 0 ? "No price history for that exact model route." :
                string.Join(Environment.NewLine, history.Select(FormatPrice)), run);
        }
        if (fields.Length is < 7 or > 8 || fields[1] != "set") return new(help, run);
        var route = new ModelRoute(fields[2], fields[3]);
        var currency = fields[4].ToUpperInvariant();
        if (!Routes().Contains(route)) return new("Choose a model route from /models before setting its price.", run);
        if (!ValidCurrency(currency) || !TryPriceRate(fields[5], out var input) ||
            !TryPriceRate(fields[6], out var output) ||
            (fields.Length == 8 && !TryPriceRate(fields[7], out _)))
            return new(help + " Rates must be nonnegative decimal amounts in the selected currency per million tokens.", run);
        decimal? cached = fields.Length == 8 && TryPriceRate(fields[7], out var cacheRate) ? cacheRate : null;
        var revision = checked((state.PriceRevisions ?? []).Where(price => price.Route == route)
            .Select(price => price.Revision).DefaultIfEmpty().Max() + 1);
        var price = new ModelPriceRevision(route, revision, currency, input, output, cached, DateTimeOffset.UtcNow, commandId);
        var reply = new Reply($"Saved price revision {revision}: {FormatPrice(price)}", run);
        Save(state with
        {
            PriceRevisions = [.. state.PriceRevisions ?? [], price],
            Receipts = new(state.Receipts) { [commandId] = reply }
        });
        return reply;

        static string FormatPrice(ModelPriceRevision price) =>
            $"{price.Route.ConnectionId}/{price.Route.ModelId} rev {price.Revision} · {price.Currency} " +
            $"input {FormatRate(price.InputPerMillion)}/M · output {FormatRate(price.OutputPerMillion)}/M" +
            (price.CachedInputPerMillion is { } cache ? $" · cached input {FormatRate(cache)}/M" : "") +
            $" · saved {price.SavedAt:O}";

        static string FormatRate(decimal rate) => rate.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
    }

    private Reply ReconcileCharge(Guid commandId, string text, FixtureRun? run)
    {
        var fields = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        const string help = "Use /charge <attempt-id> <amount> <currency> to record a late provider-reported charge.";
        if (fields.Length != 4 || !Guid.TryParse(fields[1], out var attemptId) ||
            !decimal.TryParse(fields[2], System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture, out var amount) || amount < 0 ||
            !ValidCurrency(fields[3].ToUpperInvariant()))
            return new(help, run);
        var attempts = (state.Attempts ?? []).ToArray();
        var index = Array.FindIndex(attempts, attempt => attempt.Id == attemptId && attempt.RunId == run?.Id);
        if (index < 0) return new("No attempt with that ID exists in the selected run.", run);
        var existing = attempts[index].ProviderCharges ?? [];
        var charge = new ProviderCharge(new(amount, fields[3].ToUpperInvariant()),
            "manual provider reconciliation", DateTimeOffset.UtcNow, commandId);
        var reply = new Reply($"Recorded provider charge {FormatMoney(charge.Amount.Amount)} {charge.Amount.Currency} for attempt {attemptId:D}. " +
            "It replaces the estimate for spend while the original estimate and price revision remain in the ledger.", run);
        Save(state with
        {
            Attempts = [.. attempts.Take(index), attempts[index] with { ProviderCharges = [.. existing, charge] }, .. attempts.Skip(index + 1)],
            Receipts = new(state.Receipts) { [commandId] = reply }
        });
        return reply;
    }

    private ModelPriceRevision? CurrentPrice(ModelRoute route) => (state.PriceRevisions ?? [])
        .Where(price => price.Route == route).OrderByDescending(price => price.Revision).FirstOrDefault();

    private static CostEstimate? EstimateCost(ModelPriceRevision? price, TokenUsage? tokens)
    {
        if (price == null || tokens is not { Input: { } input, Output: { } output }) return null;
        decimal inputCost;
        if (price.CachedInputPerMillion is { } cachedRate)
        {
            if (tokens.CacheHitsIncludedInInput is not { } cacheHits || cacheHits < 0 || cacheHits > input) return null;
            inputCost = checked((decimal)(input - cacheHits) * price.InputPerMillion + (decimal)cacheHits * cachedRate);
        }
        else inputCost = checked((decimal)input * price.InputPerMillion);
        var amount = decimal.Round(checked((inputCost + (decimal)output * price.OutputPerMillion) / 1_000_000m),
            6, MidpointRounding.AwayFromZero);
        return new(new(amount, price.Currency), price.Revision, DateTimeOffset.UtcNow);
    }

    private static bool TryPriceRate(string text, out decimal rate) =>
        decimal.TryParse(text, System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out rate) && rate >= 0;

    private static bool ValidCurrency(string currency) => currency.Length == 3 &&
        currency.All(character => character is >= 'A' and <= 'Z');

    private static string FormatMoney(decimal amount) =>
        amount.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);

}
