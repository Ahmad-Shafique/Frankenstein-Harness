using System.Text;
using System.Text.Json;

namespace Harness.Core;

public static class ModelToolProtocol
{
    public const int MaximumDefinitions = 64;
    public const int MaximumDefinitionBytes = 65_536;
    public const int MaximumCalls = 32;
    public const int MaximumNameLength = 64;
    public const int MaximumIdLength = 128;
    public const int MaximumDescriptionBytes = 4_096;
    public const int MaximumArgumentBytes = 32_768;

    public static int DefinitionBytes(IReadOnlyList<ModelToolDefinition>? definitions)
    {
        if (definitions == null) return 0;
        if (definitions.Count is < 1 or > MaximumDefinitions)
            throw new ArgumentException($"Provide between 1 and {MaximumDefinitions} function definitions.", nameof(definitions));
        var names = new HashSet<string>(StringComparer.Ordinal);
        var total = 0;
        foreach (var definition in definitions)
        {
            if (definition == null || !IsValidName(definition.Name) || !names.Add(definition.Name))
                throw new ArgumentException("Function names must be unique identifiers of at most 64 letters, digits, underscores, or hyphens.", nameof(definitions));
            if (definition.Description == null || Encoding.UTF8.GetByteCount(definition.Description) > MaximumDescriptionBytes)
                throw new ArgumentException("Function descriptions must be present and bounded.", nameof(definitions));
            if (definition.Parameters.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("Function parameters must be a JSON Schema object.", nameof(definitions));
            var bytes = Encoding.UTF8.GetByteCount(definition.Name) + Encoding.UTF8.GetByteCount(definition.Description) +
                Encoding.UTF8.GetByteCount(definition.Parameters.GetRawText()) + 96;
            total = checked(total + bytes);
            if (total > MaximumDefinitionBytes)
                throw new ArgumentException("Serialized function definitions exceed the 64 KiB limit.", nameof(definitions));
        }
        return total;
    }

    public static object[] ToOpenAiDefinitions(IReadOnlyList<ModelToolDefinition> definitions)
    {
        _ = DefinitionBytes(definitions);
        return definitions.Select(definition => (object)new
        {
            type = "function",
            function = new { name = definition.Name, description = definition.Description, parameters = definition.Parameters }
        }).ToArray();
    }

    public static ModelToolCall[]? ReadCalls(JsonElement message)
    {
        if (!message.TryGetProperty("tool_calls", out var calls)) return null;
        if (calls.ValueKind != JsonValueKind.Array || calls.GetArrayLength() > MaximumCalls)
            throw new InvalidDataException("The provider returned an invalid function-call list.");
        if (calls.GetArrayLength() == 0) return null;
        var result = new List<ModelToolCall>(calls.GetArrayLength());
        foreach (var call in calls.EnumerateArray())
        {
            if (call.ValueKind != JsonValueKind.Object ||
                !call.TryGetProperty("function", out var function) || function.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("The provider returned an invalid function call.");
            var id = RequiredString(call, "id");
            if (call.TryGetProperty("type", out var type) &&
                (type.ValueKind != JsonValueKind.String || type.GetString() != "function"))
                throw new InvalidDataException("The provider returned an unsupported tool-call type.");
            result.Add(new ModelToolCall(id, RequiredString(function, "name"), RequiredString(function, "arguments")));
        }
        ValidateCalls(result);
        return result.ToArray();
    }

    public static void ValidateCalls(IReadOnlyList<ModelToolCall>? calls)
    {
        if (calls == null) return;
        if (calls.Count is < 1 or > MaximumCalls)
            throw new InvalidDataException("The provider returned too many or no function calls.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var call in calls)
        {
            if (call == null || call.Id == null || call.Name == null || call.ArgumentsJson == null ||
                call.Id.Length is < 1 or > MaximumIdLength ||
                call.Id.Any(char.IsControl) || !ids.Add(call.Id) || !IsValidName(call.Name) ||
                Encoding.UTF8.GetByteCount(call.ArgumentsJson) > MaximumArgumentBytes)
                throw new InvalidDataException("The provider returned an invalid or oversized function call.");
            try
            {
                using var arguments = JsonDocument.Parse(call.ArgumentsJson, new JsonDocumentOptions { MaxDepth = 32 });
                if (arguments.RootElement.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Function arguments must be a JSON object.");
            }
            catch (JsonException error)
            {
                throw new InvalidDataException("Function arguments are not valid JSON.", error);
            }
        }
    }

    public static bool IsValidName(string? name) => name is { Length: > 0 and <= MaximumNameLength } &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');

    internal static string RequiredString(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? throw new InvalidDataException($"Missing function-call {name}.")
            : throw new InvalidDataException($"Missing function-call {name}.");

    public sealed class StreamAccumulator
    {
        private sealed class Fragment
        {
            public StringBuilder Id { get; } = new();
            public StringBuilder Name { get; } = new();
            public StringBuilder Arguments { get; } = new();
        }

        private readonly SortedDictionary<int, Fragment> fragments = [];

        public void Append(JsonElement delta)
        {
            if (!delta.TryGetProperty("tool_calls", out var calls)) return;
            if (calls.ValueKind != JsonValueKind.Array || calls.GetArrayLength() > MaximumCalls)
                throw new InvalidDataException("The provider returned invalid streamed function-call fragments.");
            var indexes = new HashSet<int>();
            foreach (var call in calls.EnumerateArray())
            {
                if (call.ValueKind != JsonValueKind.Object || !call.TryGetProperty("index", out var indexValue) ||
                    !indexValue.TryGetInt32(out var index) || index is < 0 or >= MaximumCalls || !indexes.Add(index))
                    throw new InvalidDataException("The provider returned an invalid streamed function-call index.");
                if (!fragments.TryGetValue(index, out var fragment))
                {
                    fragment = new Fragment();
                    fragments.Add(index, fragment);
                }
                AppendString(call, "id", fragment.Id, MaximumIdLength);
                if (call.TryGetProperty("type", out var type) &&
                    (type.ValueKind != JsonValueKind.String || type.GetString() != "function"))
                    throw new InvalidDataException("The provider returned an unsupported streamed tool-call type.");
                if (!call.TryGetProperty("function", out var function)) continue;
                if (function.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("The provider returned invalid streamed function details.");
                AppendString(function, "name", fragment.Name, MaximumNameLength);
                AppendString(function, "arguments", fragment.Arguments, MaximumArgumentBytes);
            }
        }

        public ModelToolCall[]? Complete()
        {
            if (fragments.Count == 0) return null;
            var calls = fragments.Select(pair => new ModelToolCall(pair.Value.Id.ToString(), pair.Value.Name.ToString(),
                pair.Value.Arguments.ToString())).ToArray();
            ValidateCalls(calls);
            return calls;
        }

        private static void AppendString(JsonElement source, string property, StringBuilder target, int maximumLength)
        {
            if (!source.TryGetProperty(property, out var value)) return;
            if (value.ValueKind != JsonValueKind.String)
                throw new InvalidDataException($"The provider returned invalid streamed function-call {property}.");
            var piece = value.GetString() ?? "";
            if (target.Length + piece.Length > maximumLength)
                throw new InvalidDataException($"The provider returned oversized streamed function-call {property}.");
            target.Append(piece);
        }
    }
}
