using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Harness.Core;

namespace Harness.M4Bridge;

/// <summary>
/// Closed argument-to-command map for the retained desktop utility views.
/// The web page can select an operation from this list, but it cannot submit
/// arbitrary Coordinator command text.
/// </summary>
public static class UtilityCommands
{
    public sealed class InvalidUtilityRequestException(string code, string message) : Exception(message)
    {
        public string Code { get; } = code;
    }

    public static bool IsSupported(string operation) => operation is
        "utility.planning.get" or "utility.planning.update" or
        "utility.usage.get" or "utility.sessions.list" or "utility.sessions.get" or
        "utility.changes.get" or "utility.readiness.doctor" or "utility.readiness.handoffPreview" or
        "utility.models.get" or "utility.models.save" or "utility.switchModel.apply" or
        "utility.assistance.status" or "utility.assistance.action";

    public static Command Build(string operation, JsonElement message, Guid commandId)
    {
        if (!IsSupported(operation)) throw Invalid("unsupported_operation", "This utility operation is not supported.");
        if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("arguments", out var args) ||
            args.ValueKind != JsonValueKind.Object)
            throw Invalid("invalid_arguments", "Utility arguments must be an object.");

        return operation switch
        {
            "utility.planning.get" => Empty(args, commandId, "/status"),
            "utility.planning.update" => PlanningUpdate(args, commandId),
            "utility.usage.get" => Usage(args, commandId),
            "utility.sessions.list" => SessionsList(args, commandId),
            "utility.sessions.get" => SessionsGet(args, commandId),
            "utility.changes.get" => Empty(args, commandId, "/changes"),
            "utility.readiness.doctor" => Empty(args, commandId, "/doctor"),
            "utility.readiness.handoffPreview" => Empty(args, commandId, "/handoff preview"),
            "utility.models.get" => ModelsGet(args, commandId),
            "utility.models.save" => ModelsSave(args, commandId),
            "utility.switchModel.apply" => SwitchModel(args, commandId),
            "utility.assistance.status" => AssistanceStatus(args, commandId),
            "utility.assistance.action" => AssistanceAction(args, commandId),
            _ => throw Invalid("unsupported_operation", "This utility operation is not supported.")
        };
    }

    private static Command Empty(JsonElement args, Guid id, string text)
    {
        Only(args);
        return new(id, text);
    }

    private static Command PlanningUpdate(JsonElement args, Guid id)
    {
        var action = RequiredString(args, "action", 32);
        switch (action)
        {
            case "deadline":
                Only(args, "action", "value");
                var deadline = RequiredString(args, "value", 80).Trim();
                if (deadline.Length == 0 || !DeliveryDeadline.TryResolve(deadline, DateTimeOffset.UtcNow,
                        TimeZoneInfo.Local, out _))
                    throw Invalid("invalid_arguments", "Use YYYY-MM-DD, a duration such as 15d or 1mo, or none.");
                return new(id, "/deadline " + deadline);
            case "workers":
                Only(args, "action", "value");
                if (args.TryGetProperty("value", out var workerValue) && workerValue.ValueKind == JsonValueKind.String &&
                    workerValue.GetString() == "auto") return new(id, "/workers auto");
                if (!TryInt(args, "value", out var limit) || limit is < 1 or > 20)
                    throw Invalid("invalid_arguments", "Worker limit must be Auto or an integer from 1 to 20.");
                return new(id, "/workers " + limit.ToString(CultureInfo.InvariantCulture));
            case "instructions":
                Only(args, "action", "value");
                var instructions = RequiredString(args, "value", 12000, allowNewlines: true).Trim();
                return new(id, instructions.Length == 0 ? "/planning reset" : "/planning instructions " + instructions);
            case "resetInstructions":
                Only(args, "action");
                return new(id, "/planning reset");
            case "unloadSkill":
                Only(args, "action");
                return new(id, "/planning unload");
            case "skill":
                Only(args, "action", "runId", "name", "markdown");
                var runId = RequiredGuid(args, "runId");
                var name = RequiredString(args, "name", 180);
                if (name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || name.Contains('/') || name.Contains('\\'))
                    throw Invalid("invalid_arguments", "Skill name must be a plain Markdown filename.");
                var markdown = RequiredString(args, "markdown", 65536, allowNewlines: true);
                if (string.IsNullOrWhiteSpace(markdown)) throw Invalid("invalid_arguments", "The Markdown skill is empty.");
                return new(id, "", LoadPlanningSkill: new PlanningSkillSelection(runId, name, markdown));
            default:
                throw Invalid("invalid_arguments", "Choose a supported planning update action.");
        }
    }

    private static Command Usage(JsonElement args, Guid id)
    {
        Only(args, "scope", "runId", "projectRoot", "groupBy", "role", "model", "task", "attempt",
            "purpose", "since", "until", "timeZone");
        var scope = OptionalString(args, "scope", 16) ?? "current";
        var parts = new System.Collections.Generic.List<string> { "/usage" };
        switch (scope)
        {
            case "current": break;
            case "all": parts.Add("--all"); break;
            case "project":
                parts.Add("--project");
                parts.Add(Quote(RequiredString(args, "projectRoot", 4096)));
                break;
            case "run":
                parts.Add("--run");
                parts.Add(RequiredGuid(args, "runId").ToString("D"));
                break;
            default: throw Invalid("invalid_arguments", "Usage scope must be current, all, project, or run.");
        }

        Add("groupBy", "--by", ["model", "role", "connection", "task", "run", "project"]);
        Add("role", "--role", ["planner", "worker", "reviewer"]);
        Add("model", "--model", []);
        Add("task", "--task", []);
        Add("attempt", "--attempt", []);
        Add("purpose", "--purpose", []);
        var since = OptionalString(args, "since", 80);
        var until = OptionalString(args, "until", 80);
        var timeZone = OptionalString(args, "timeZone", 120) ?? "UTC";
        if (since != null || until != null)
        {
            if (since == null && until == null) throw Invalid("invalid_arguments", "Usage time filters are invalid.");
            TimeZoneInfo zone;
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone); }
            catch (Exception error) when (error is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
            { throw Invalid("invalid_arguments", "Choose a valid time zone for date filters."); }
            DateTimeOffset? start = null;
            DateTimeOffset? end = null;
            if (since != null && TryUsageInstant(since, zone, out var startInstant)) start = startInstant;
            else if (since != null)
                throw Invalid("invalid_arguments", "Usage start time is invalid or ambiguous in the selected time zone.");
            if (until != null && TryUsageInstant(until, zone, out var endInstant)) end = endInstant;
            else if (until != null)
                throw Invalid("invalid_arguments", "Usage end time is invalid or ambiguous in the selected time zone.");
            if (start is { } startValue && end is { } endValue && startValue > endValue)
                throw Invalid("invalid_arguments", "Usage start time must be before its end time.");
            parts.Add("--timezone"); parts.Add(Quote(timeZone));
            if (since != null) { parts.Add("--since"); parts.Add(Quote(since)); }
            if (until != null) { parts.Add("--until"); parts.Add(Quote(until)); }
        }
        return new(id, string.Join(' ', parts));

        void Add(string key, string flag, string[] allowed)
        {
            var value = OptionalString(args, key, key == "purpose" ? 1000 : 512);
            if (value == null) return;
            if (allowed.Length > 0 && !allowed.Contains(value, StringComparer.Ordinal))
                throw Invalid("invalid_arguments", $"Unsupported usage {key} filter.");
            if (key == "attempt" && !Guid.TryParse(value, out _))
                throw Invalid("invalid_arguments", "Usage attempt filter must be a GUID.");
            parts.Add(flag);
            parts.Add(key is "model" or "task" or "purpose" ? Quote(value) : value);
        }
    }

    private static Command SessionsList(JsonElement args, Guid id)
    {
        Only(args, "filter");
        var filter = OptionalString(args, "filter", 240)?.Trim();
        return new(id, string.IsNullOrEmpty(filter) ? "/sessions" : "/sessions " + filter);
    }

    private static Command SessionsGet(JsonElement args, Guid id)
    {
        Only(args, "runId", "cursor");
        if (!TryInt(args, "cursor", out var cursor) || cursor < 0)
            throw Invalid("invalid_arguments", "Session cursor must be a non-negative integer.");
        return new(id, $"/session {RequiredGuid(args, "runId"):D} {cursor}");
    }

    private static Command ModelsGet(JsonElement args, Guid id)
    {
        Only(args, "scope");
        var scope = OptionalString(args, "scope", 16) ?? "project";
        return scope switch
        {
            "project" => new(id, "/models"),
            "application" => new(id, "/app-profile"),
            _ => throw Invalid("invalid_arguments", "Model scope must be project or application.")
        };
    }

    private static Command ModelsSave(JsonElement args, Guid id)
    {
        Only(args, "scope", "project", "profile");
        var scope = RequiredString(args, "scope", 16);
        var project = ReadProject(args, scope);
        var profile = ReadProfile(RequiredObject(args, "profile"));
        if (profile.Planner == null || profile.Reviewer == null || profile.Workers is not { Length: > 0 })
            throw Invalid("invalid_arguments", "Choose planner, worker, and reviewer routes before saving the model profile.");
        return new(id, "", SaveProfile: new ProjectProfileUpdate(project, profile));
    }

    private static Command SwitchModel(JsonElement args, Guid id)
    {
        Only(args, "runId", "target", "route");
        var runId = RequiredGuid(args, "runId");
        var target = RequiredString(args, "target", 120);
        if (target is not ("planner" or "reviewer") &&
            !(target.StartsWith("task:", StringComparison.Ordinal) && IsSimpleIdentifier(target[5..])))
            throw Invalid("invalid_arguments", "Switch target must be planner, reviewer, or task:<id>.");
        var route = ReadRoute(RequiredObject(args, "route"));
        return new(id, $"/model {target} {route.ConnectionId}/{route.ModelId}", ExpectedRunId: runId);
    }

    private static Command AssistanceStatus(JsonElement args, Guid id)
    {
        Only(args, "runId");
        return new(id, "/assist status", ExpectedRunId: RequiredGuid(args, "runId"));
    }

    private static Command AssistanceAction(JsonElement args, Guid id)
    {
        Only(args, "action", "runId", "url", "transferRoot", "sendOrigin");
        var action = RequiredString(args, "action", 24);
        var runId = RequiredGuid(args, "runId");
        if (action == "start")
        {
            var url = RequireLoopbackUrl(RequiredString(args, "url", 2048), originOnly: false);
            var transferRoot = OptionalString(args, "transferRoot", 4096);
            var sendOrigin = OptionalString(args, "sendOrigin", 2048);
            if (transferRoot != null && !System.IO.Path.IsPathFullyQualified(transferRoot))
                throw Invalid("invalid_arguments", "Transfer folder must be an absolute local path.");
            var command = "/assist start " + Quote(url);
            if (!string.IsNullOrWhiteSpace(transferRoot)) command += " --transfer-root " + Quote(transferRoot);
            if (!string.IsNullOrWhiteSpace(sendOrigin)) command += " --send-origin " + Quote(RequireLoopbackUrl(sendOrigin, originOnly: true));
            return new(id, command, ExpectedRunId: runId);
        }

        Only(args, "action", "runId");
        var text = action switch
        {
            "takeover" => "/assist takeover",
            "release" => "/assist release",
            "reconnect" => "/assist reconnect",
            "observe" => "/assist observe",
            "capture" => "/assist capture",
            "stop" => "/assist stop",
            _ => throw Invalid("invalid_arguments", "Choose one of the supported browser assistance actions.")
        };
        return new(id, text, ExpectedRunId: runId);
    }

    private static ProjectContext? ReadProject(JsonElement args, string scope)
    {
        if (scope == "application")
        {
            if (args.TryGetProperty("project", out var unexpected) && unexpected.ValueKind != JsonValueKind.Null)
                throw Invalid("invalid_arguments", "Application profile updates do not take a project context.");
            return null;
        }
        if (scope != "project") throw Invalid("invalid_arguments", "Model scope must be project or application.");
        var value = RequiredObject(args, "project");
        Only(value, "root", "baseCommit", "hasLocalEdits");
        var root = RequiredString(value, "root", 4096);
        var baseCommit = RequiredString(value, "baseCommit", 128);
        if (!System.IO.Path.IsPathFullyQualified(root) || !IsHex(baseCommit, 7, 64) ||
            !value.TryGetProperty("hasLocalEdits", out var edits) || edits.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw Invalid("invalid_arguments", "Project context must include an absolute root, commit ID, and edit state.");
        return new ProjectContext(root, baseCommit, edits.GetBoolean());
    }

    private static ProjectModelProfile ReadProfile(JsonElement value)
    {
        Only(value, "planner", "workers", "reviewer", "fallbacks");
        var planner = ReadOptionalRoute(value, "planner");
        var reviewer = ReadOptionalRoute(value, "reviewer");
        ModelRoute[]? workers = null;
        if (value.TryGetProperty("workers", out var workerElement) && workerElement.ValueKind != JsonValueKind.Null)
        {
            if (workerElement.ValueKind != JsonValueKind.Array || workerElement.GetArrayLength() > 20)
                throw Invalid("invalid_arguments", "Worker routes must be an array of at most 20 routes.");
            workers = workerElement.EnumerateArray().Select(ReadRoute).ToArray();
        }
        ModelFallbackProfile? fallbacks = null;
        if (value.TryGetProperty("fallbacks", out var fallbackElement) && fallbackElement.ValueKind != JsonValueKind.Null)
        {
            if (fallbackElement.ValueKind != JsonValueKind.Object) throw Invalid("invalid_arguments", "Model fallbacks must be an object.");
            Only(fallbackElement, "planner", "worker", "reviewer");
            fallbacks = new(ReadOptionalRoute(fallbackElement, "planner"), ReadOptionalRoute(fallbackElement, "worker"),
                ReadOptionalRoute(fallbackElement, "reviewer"));
        }
        return new ProjectModelProfile(planner, workers, reviewer, Fallbacks: fallbacks);
    }

    private static ModelRoute? ReadOptionalRoute(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return ReadRoute(value);
    }

    private static ModelRoute ReadRoute(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) throw Invalid("invalid_arguments", "Model route must be an object.");
        Only(value, "connectionId", "modelId");
        var connection = RequiredString(value, "connectionId", 128);
        var model = RequiredString(value, "modelId", 256);
        if (!IsRoutePart(connection) || !IsModelPart(model))
            throw Invalid("invalid_arguments", "Model route fields must be non-empty values without whitespace or invalid path characters.");
        return new(connection, model);
    }

    private static string RequireLoopbackUrl(string value, bool originOnly)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp || !uri.IsLoopback ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment) ||
            originOnly && (uri.AbsolutePath is not ("" or "/") || !string.IsNullOrEmpty(uri.Query)))
            throw Invalid("invalid_arguments", "Browser assistance accepts only local loopback HTTP URLs without credentials.");
        return originOnly ? uri.GetLeftPart(UriPartial.Authority) : uri.AbsoluteUri;
    }

    private static bool TryUsageInstant(string text, TimeZoneInfo zone, out DateTimeOffset instant)
    {
        if (HasExplicitOffset(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces, out var offset))
        {
            instant = offset.ToUniversalTime();
            return true;
        }
        if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var local))
        {
            instant = default;
            return false;
        }
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local))
        {
            instant = default;
            return false;
        }
        instant = new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
        return true;
    }

    private static bool HasExplicitOffset(string text) => text.EndsWith('Z') || text.EndsWith('z') ||
        Math.Max(text.LastIndexOf('+'), text.LastIndexOf('-')) > Math.Max(text.IndexOf('T'), text.IndexOf(' '));

    private static string RequiredString(JsonElement args, string name, int maximum, bool allowNewlines = false)
    {
        if (!args.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String || value.GetString() is not { } text ||
            text.Length == 0 || text.Length > maximum || text.Any(character => character == '\0' ||
                !allowNewlines && char.IsControl(character)))
            throw Invalid("invalid_arguments", $"Argument '{name}' is missing or invalid.");
        return text;
    }

    private static string? OptionalString(JsonElement args, string name, int maximum)
    {
        if (!args.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { } text || text.Length > maximum ||
            text.Any(character => character == '\0' || char.IsControl(character)))
            throw Invalid("invalid_arguments", $"Argument '{name}' is invalid.");
        return text;
    }

    private static JsonElement RequiredObject(JsonElement args, string name) =>
        args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
            ? value : throw Invalid("invalid_arguments", $"Argument '{name}' must be an object.");

    private static Guid RequiredGuid(JsonElement args, string name) =>
        Guid.TryParse(RequiredString(args, name, 64), out var value) && value != Guid.Empty
            ? value : throw Invalid("invalid_arguments", $"Argument '{name}' must be a non-empty GUID.");

    private static bool TryInt(JsonElement args, string name, out int value)
    {
        value = 0;
        return args.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value);
    }

    private static void Only(JsonElement value, params string[] allowed)
    {
        if (value.ValueKind != JsonValueKind.Object || value.EnumerateObject().Any(property => !allowed.Contains(property.Name, StringComparer.Ordinal)))
            throw Invalid("unexpected_argument", "Utility request contains an unknown argument.");
    }

    private static bool IsSimpleIdentifier(string value) => value.Length is > 0 and <= 100 && value.All(character =>
        char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');

    private static bool IsRoutePart(string value) => value.Length > 0 && value.All(character =>
        !char.IsWhiteSpace(character) && !char.IsControl(character) && character != '/' && character != '\\');

    private static bool IsModelPart(string value) => value.Length > 0 && value.All(character =>
        !char.IsWhiteSpace(character) && !char.IsControl(character) && character != '\\');

    private static bool IsHex(string value, int minimum, int maximum) => value.Length >= minimum && value.Length <= maximum &&
        value.All(character => Uri.IsHexDigit(character));

    private static string Quote(string value)
    {
        if (value.Contains('"') || value.Contains('\'') || value.Any(character => char.IsControl(character)))
            throw Invalid("invalid_arguments", "This value contains characters that cannot be safely passed to the Coordinator.");
        return "\"" + value + "\"";
    }

    private static InvalidUtilityRequestException Invalid(string code, string message) => new(code, message);
}