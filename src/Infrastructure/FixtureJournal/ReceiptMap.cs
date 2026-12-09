using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Harness.Core;

namespace Harness.Infrastructure;

[CollectionBuilder(typeof(FixtureReceiptMapBuilder), nameof(FixtureReceiptMapBuilder.Create))]
[JsonConverter(typeof(FixtureReceiptMapJsonConverter))]
public sealed class FixtureReceiptMap : IReadOnlyDictionary<Guid, Reply>
{
    private static readonly string[] ProjectionPaths = ["Comments", "ProfileHistory", "Plan", "Run.Events"];
    private readonly Dictionary<Guid, ReceiptRow> rows;
    private readonly Dictionary<Guid, WeakReference<Reply>> materialized;
    private readonly ReceiptArraySpine arrays;

    public FixtureReceiptMap() : this(new(), new(), new()) { }

    public FixtureReceiptMap(FixtureReceiptMap source)
    {
        ArgumentNullException.ThrowIfNull(source);
        rows = new(source.rows);
        materialized = new(source.materialized);
        arrays = source.arrays;
    }

    public FixtureReceiptMap(Dictionary<Guid, Reply> source) : this()
    {
        ArgumentNullException.ThrowIfNull(source);
        foreach (var (id, reply) in source) Add(id, reply);
    }

    private FixtureReceiptMap(Dictionary<Guid, ReceiptRow> rows,
        Dictionary<Guid, WeakReference<Reply>> materialized, ReceiptArraySpine arrays)
    {
        this.rows = rows;
        this.materialized = materialized;
        this.arrays = arrays;
    }

    public static implicit operator FixtureReceiptMap(Dictionary<Guid, Reply> source) => new(source);

    public Reply this[Guid key]
    {
        get => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();
        set => AddOrReplace(key, value);
    }

    public IEnumerable<Guid> Keys => rows.Keys;
    public IEnumerable<Reply> Values
    {
        get
        {
            foreach (var id in rows.Keys) yield return this[id];
        }
    }
    public int Count => rows.Count;

    public void Add(Guid key, Reply value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (rows.ContainsKey(key)) throw new ArgumentException("A receipt with this command ID already exists.", nameof(key));
        AddOrReplace(key, value);
    }

    public bool ContainsKey(Guid key) => rows.ContainsKey(key);

    public bool TryGetValue(Guid key, out Reply value)
    {
        if (!rows.TryGetValue(key, out var row))
        {
            value = null!;
            return false;
        }
        if (materialized.TryGetValue(key, out var weak) && weak.TryGetTarget(out value!)) return true;
        value = Materialize(row, arrays);
        materialized[key] = new(value);
        return true;
    }

    public IEnumerator<KeyValuePair<Guid, Reply>> GetEnumerator()
    {
        foreach (var id in rows.Keys) yield return new(id, this[id]);
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    internal IEnumerable<KeyValuePair<Guid, ReceiptRow>> StoredRows => rows;
    internal IReadOnlyDictionary<int, int> ReachableRemap(IEnumerable<ReceiptRow> sourceRows) => arrays.ReachableRemap(sourceRows);
    internal IEnumerable<ReceiptArrayNode> RemappedNodes(IReadOnlyDictionary<int, int> remap) => arrays.RemappedNodes(remap);
    internal int Remap(int id, IReadOnlyDictionary<int, int> remap) => arrays.Remap(id, remap);

    internal static FixtureReceiptMap CreateEmpty(ReceiptArraySpine arrays) =>
        new(new(), new(), arrays);

    internal void AddStored(Guid id, ReceiptRow row)
    {
        if (rows.ContainsKey(id)) throw new InvalidDataException("Duplicate command receipt ID.");
        ValidateRow(row, arrays);
        rows.Add(id, row);
    }

    private void AddOrReplace(Guid key, Reply value)
    {
        var root = JsonNode.Parse(JsonSerializer.SerializeToUtf8Bytes(value))?.AsObject()
            ?? throw new InvalidDataException("A receipt did not serialize as a JSON object.");
        var references = new Dictionary<string, ReceiptArrayReference>(StringComparer.Ordinal);
        var run = root["Run"] as JsonObject;
        if (run != null)
        {
            var runId = ReadGuid(run["Id"], "receipt run ID");
            ExtractArrays(run, ["Events"], path => $"{path}:{runId:D}", references);
        }
        ExtractArrays(root, ["Comments", "ProfileHistory", "Plan"], path => path, references);

        var header = JsonSerializer.SerializeToElement(root);
        var row = new ReceiptRow(header, references);
        ValidateRow(row, arrays);
        rows[key] = row;
        materialized[key] = new(value);
    }

    private void ExtractArrays(JsonObject owner, string[] propertyNames, Func<string, string> scopeFor,
        Dictionary<string, ReceiptArrayReference> references)
    {
        var properties = owner.ToList();
        for (var index = 0; index < properties.Count; index++)
        {
            var property = properties[index];
            if (!propertyNames.Contains(property.Key, StringComparer.Ordinal) || property.Value is not JsonArray array)
                continue;
            var path = owner.ContainsKey("Id") && property.Key == "Events" ? "Run.Events" : property.Key;
            references.Add(path, new(index, arrays.Intern(scopeFor(path), array)));
            owner.Remove(property.Key);
        }
    }

    private static Reply Materialize(ReceiptRow row, ReceiptArraySpine arrays)
    {
        var root = JsonNode.Parse(row.Header.GetRawText())?.AsObject()
            ?? throw new InvalidDataException("A stored receipt header is not a JSON object.");
        var runEvents = row.Arrays.Where(item => item.Key == "Run.Events").ToArray();
        if (runEvents.Length != 0)
        {
            if (root["Run"] is not JsonObject run)
                throw new InvalidDataException("A stored run event history has no run header.");
            root["Run"] = InsertArrays(run, runEvents, arrays,
                path => ExpectedScope(root, path == "Events" ? "Run.Events" : path));
        }
        var rootArrays = row.Arrays.Where(item => item.Key != "Run.Events").ToArray();
        if (rootArrays.Length != 0)
            root = InsertArrays(root, rootArrays, arrays, path => ExpectedScope(root, path));
        return JsonSerializer.Deserialize<Reply>(root.ToJsonString())
            ?? throw new InvalidDataException("Unable to reconstruct a stored command reply.");
    }

    private static JsonObject InsertArrays(JsonObject source,
        KeyValuePair<string, ReceiptArrayReference>[] references, ReceiptArraySpine arrays,
        Func<string, string> scopeFor)
    {
        var properties = source.ToList();
        var insertions = new Dictionary<int, KeyValuePair<string, ReceiptArrayReference>>();
        foreach (var reference in references)
        {
            var propertyName = reference.Key == "Run.Events" ? "Events" : reference.Key;
            if (reference.Value.Index < 0 || reference.Value.Index >= properties.Count + references.Length ||
                !insertions.TryAdd(reference.Value.Index, new(propertyName, reference.Value)))
                throw new InvalidDataException("A stored receipt has an invalid array position.");
            if (properties.Any(property => property.Key == propertyName))
                throw new InvalidDataException("A stored receipt repeats a normalized array.");
        }

        var rebuilt = new JsonObject();
        var sourceIndex = 0;
        var total = properties.Count + references.Length;
        for (var index = 0; index < total; index++)
        {
            if (insertions.TryGetValue(index, out var insertion))
            {
                var values = arrays.Materialize(insertion.Value.NodeId, scopeFor(insertion.Key));
                rebuilt.Add(insertion.Key, values);
            }
            else
            {
                if (sourceIndex >= properties.Count)
                    throw new InvalidDataException("A stored receipt has an incomplete array ordering.");
                var property = properties[sourceIndex++];
                rebuilt.Add(property.Key, property.Value?.DeepClone());
            }
        }
        return rebuilt;
    }

    private static void ValidateRow(ReceiptRow row, ReceiptArraySpine arrays)
    {
        var root = JsonNode.Parse(row.Header.GetRawText())?.AsObject()
            ?? throw new InvalidDataException("A stored receipt header is not a JSON object.");
        var run = root["Run"] as JsonObject;
        foreach (var (path, reference) in row.Arrays)
        {
            if (!ProjectionPaths.Contains(path, StringComparer.Ordinal))
                throw new InvalidDataException("A stored receipt names an unsupported projection array.");
            JsonObject owner;
            var property = path;
            if (path == "Run.Events")
            {
                owner = run ?? throw new InvalidDataException("A stored run event history has no run header.");
                property = "Events";
            }
            else owner = root;
            if (owner.ContainsKey(property))
                throw new InvalidDataException("A normalized receipt array also appears in its header.");
            var totalLength = owner.Count + row.Arrays.Count(item => (item.Key == "Run.Events") == (path == "Run.Events"));
            if (reference.Index < 0 || reference.Index >= totalLength)
                throw new InvalidDataException("A stored receipt has an invalid array position.");
            if (reference.NodeId is { } nodeId)
                arrays.ValidateReference(nodeId, ExpectedScope(root, path));
        }
        foreach (var group in row.Arrays.GroupBy(item => item.Key == "Run.Events"))
            if (group.Select(item => item.Value.Index).Distinct().Count() != group.Count())
                throw new InvalidDataException("A stored receipt has overlapping array positions.");
    }

    private static string ExpectedScope(JsonObject root, string path)
    {
        if (path != "Run.Events") return path;
        if (root["Run"] is not JsonObject run) throw new InvalidDataException("A stored run event history has no run header.");
        return $"Run.Events:{ReadGuid(run["Id"], "receipt run ID"):D}";
    }

    private static Guid ReadGuid(JsonNode? node, string description)
    {
        if (node is JsonValue value && value.TryGetValue<string>(out var text) && Guid.TryParse(text, out var id)) return id;
        throw new InvalidDataException($"A stored receipt has an invalid {description}.");
    }

    internal sealed record ReceiptRow(JsonElement Header, Dictionary<string, ReceiptArrayReference> Arrays);
    internal sealed record ReceiptArrayReference(int Index, int? NodeId);
}

public static class FixtureReceiptMapBuilder
{
    public static FixtureReceiptMap Create(ReadOnlySpan<KeyValuePair<Guid, Reply>> items)
    {
        var receipts = new FixtureReceiptMap();
        foreach (var item in items) receipts.Add(item.Key, item.Value);
        return receipts;
    }
}

internal sealed class ReceiptArraySpine
{
    private readonly Dictionary<int, ReceiptArrayNode> nodes = [];
    private readonly Dictionary<(string Scope, int Count, string Hash), int> index = [];
    private readonly Dictionary<int, string> validatedReferences = [];
    private int nextId;

    public IEnumerable<ReceiptArrayNode> Nodes => nodes.Values;

    public int? Intern(string scope, JsonArray values)
    {
        int? previousId = null;
        string? previousHash = null;
        var count = 0;
        foreach (var item in values)
        {
            count++;
            var value = JsonSerializer.SerializeToElement(item);
            var hash = ReceiptArrayNode.CalculateHash(scope, previousHash, value);
            var key = (scope, count, hash);
            if (index.TryGetValue(key, out var existing))
            {
                previousId = existing;
                previousHash = hash;
                continue;
            }
            var id = nextId++;
            nodes.Add(id, new(id, scope, count, previousId, hash, value.Clone()));
            index.Add(key, id);
            previousId = id;
            previousHash = hash;
        }
        return previousId;
    }

    public JsonArray Materialize(int? nodeId, string expectedScope)
    {
        var result = new JsonArray();
        if (nodeId == null) return result;
        var chain = new List<ReceiptArrayNode>();
        var current = nodeId.Value;
        while (true)
        {
            if (!nodes.TryGetValue(current, out var node) || node.Scope != expectedScope)
                throw new InvalidDataException("A stored receipt refers to a missing or mismatched projection node.");
            chain.Add(node);
            if (node.PreviousId is not { } previous) break;
            current = previous;
        }
        chain.Reverse();
        foreach (var node in chain) result.Add(JsonNode.Parse(node.Value.GetRawText()));
        return result;
    }

    public void ValidateReference(int nodeId, string expectedScope)
    {
        List<int>? newlyValidated = null;
        var current = nodeId;
        while (true)
        {
            if (validatedReferences.TryGetValue(current, out var cachedScope))
            {
                if (!string.Equals(cachedScope, expectedScope, StringComparison.Ordinal))
                    throw new InvalidDataException("A stored receipt refers to a missing or mismatched projection node.");
                break;
            }
            if (!nodes.TryGetValue(current, out var node) || node.Scope != expectedScope)
                throw new InvalidDataException("A stored receipt refers to a missing or mismatched projection node.");
            newlyValidated ??= [];
            newlyValidated.Add(current);
            if (node.PreviousId is not { } previous) break;
            if (!nodes.TryGetValue(previous, out var parent) || parent.Scope != expectedScope || parent.Count != node.Count - 1)
                throw new InvalidDataException("A stored receipt refers to a broken projection chain.");
            current = previous;
        }
        if (newlyValidated == null) return;
        foreach (var id in newlyValidated) validatedReferences[id] = expectedScope;
    }

    public void ReadNodes(JsonElement serializedNodes)
    {
        if (serializedNodes.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("The versioned receipt map has no node array.");
        foreach (var item in serializedNodes.EnumerateArray())
        {
            var id = item.GetProperty("id").GetInt32();
            var scope = item.GetProperty("scope").GetString() ?? throw new InvalidDataException("A receipt node has no scope.");
            var count = item.GetProperty("count").GetInt32();
            int? previous = item.GetProperty("previous").ValueKind == JsonValueKind.Null
                ? null : item.GetProperty("previous").GetInt32();
            var hash = item.GetProperty("hash").GetString() ?? throw new InvalidDataException("A receipt node has no hash.");
            var value = item.GetProperty("value").Clone();
            if (id < 0 || count < 1 || nodes.ContainsKey(id))
                throw new InvalidDataException("A receipt node has an invalid or duplicate ID.");
            nodes.Add(id, new(id, scope, count, previous, hash, value));
            nextId = Math.Max(nextId, checked(id + 1));
        }

        foreach (var node in nodes.Values)
        {
            string? parentHash = null;
            if (node.PreviousId is { } previous)
            {
                if (!nodes.TryGetValue(previous, out var parent) || parent.Scope != node.Scope || parent.Count != node.Count - 1)
                    throw new InvalidDataException("A receipt node has a broken prefix reference.");
                parentHash = parent.Hash;
            }
            else if (node.Count != 1)
                throw new InvalidDataException("A receipt node is missing its prefix.");

            var expectedHash = ReceiptArrayNode.CalculateHash(node.Scope, parentHash, node.Value);
            if (!string.Equals(expectedHash, node.Hash, StringComparison.Ordinal))
                throw new InvalidDataException("A receipt node failed its content check.");
            if (!index.TryAdd((node.Scope, node.Count, node.Hash), node.Id))
                throw new InvalidDataException("A receipt spine contains duplicate nodes.");
        }
    }

    public IReadOnlyDictionary<int, int> ReachableRemap(IEnumerable<FixtureReceiptMap.ReceiptRow> rows)
    {
        var reachable = new HashSet<int>();
        foreach (var row in rows)
        foreach (var reference in row.Arrays.Values)
        {
            var current = reference.NodeId;
            while (current is { } id && reachable.Add(id))
            {
                if (!nodes.TryGetValue(id, out var node)) throw new InvalidDataException("A receipt refers to a missing node.");
                current = node.PreviousId;
            }
        }
        return reachable.Order().Select((id, compact) => (id, compact)).ToDictionary(pair => pair.id, pair => pair.compact);
    }

    public IEnumerable<ReceiptArrayNode> RemappedNodes(IReadOnlyDictionary<int, int> remap) =>
        remap.Keys.OrderBy(id => id).Select(id => nodes[id]);

    public int Remap(int id, IReadOnlyDictionary<int, int> remap) => remap.TryGetValue(id, out var compact)
        ? compact : throw new InvalidDataException("A receipt refers to a missing node.");
}

internal sealed record ReceiptArrayNode(int Id, string Scope, int Count, int? PreviousId, string Hash, JsonElement Value)
{
    public static string CalculateHash(string scope, string? previousHash, JsonElement value)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        if (previousHash == null) hash.AppendData(Encoding.UTF8.GetBytes(scope));
        else hash.AppendData(Convert.FromHexString(previousHash));
        hash.AppendData(Encoding.UTF8.GetBytes(value.GetRawText()));
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}

public sealed class FixtureReceiptMapJsonConverter : JsonConverter<FixtureReceiptMap>
{
    public override bool HandleNull => true;

    public override FixtureReceiptMap Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Null) return new();
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("FixtureJournal receipts must be a JSON object.");

        if (!root.TryGetProperty("$version", out var version))
        {
            var legacy = new FixtureReceiptMap();
            foreach (var property in root.EnumerateObject())
            {
                if (!Guid.TryParse(property.Name, out var id))
                    throw new InvalidDataException("A legacy receipt key is not a command ID.");
                var reply = JsonSerializer.Deserialize<Reply>(property.Value.GetRawText(), options)
                    ?? throw new InvalidDataException("A legacy command receipt is empty.");
                legacy.Add(id, reply);
            }
            return legacy;
        }

        if (version.GetInt32() != 1 || !root.TryGetProperty("$nodes", out var nodeValues))
            throw new InvalidDataException("Unsupported FixtureJournal receipt map version.");
        var spine = new ReceiptArraySpine();
        spine.ReadNodes(nodeValues);
        var result = FixtureReceiptMap.CreateEmpty(spine);
        foreach (var property in root.EnumerateObject())
        {
            if (property.Name is "$version" or "$nodes") continue;
            if (!Guid.TryParse(property.Name, out var id) || property.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("A versioned receipt row has an invalid command ID or value.");
            result.AddStored(id, ReadRow(property.Value));
        }
        return result;
    }

    public override void Write(Utf8JsonWriter writer, FixtureReceiptMap value, JsonSerializerOptions options)
    {
        var rows = value.StoredRows.ToArray();
        var remap = value.ReachableRemap(rows.Select(item => item.Value));
        writer.WriteStartObject();
        writer.WriteNumber("$version", 1);
        writer.WritePropertyName("$nodes");
        writer.WriteStartArray();
        foreach (var node in value.RemappedNodes(remap))
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", value.Remap(node.Id, remap));
            writer.WriteString("scope", node.Scope);
            writer.WriteNumber("count", node.Count);
            if (node.PreviousId is { } previous) writer.WriteNumber("previous", value.Remap(previous, remap));
            else writer.WriteNull("previous");
            writer.WriteString("hash", node.Hash);
            writer.WritePropertyName("value");
            node.Value.WriteTo(writer);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();

        foreach (var (id, row) in rows)
        {
            writer.WritePropertyName(id.ToString("D"));
            writer.WriteStartObject();
            foreach (var property in row.Header.EnumerateObject())
            {
                writer.WritePropertyName(property.Name);
                property.Value.WriteTo(writer);
            }
            writer.WritePropertyName("$arrays");
            writer.WriteStartObject();
            foreach (var (path, reference) in row.Arrays)
            {
                writer.WritePropertyName(path);
                writer.WriteStartObject();
                writer.WriteNumber("index", reference.Index);
                if (reference.NodeId is { } nodeId) writer.WriteNumber("node", value.Remap(nodeId, remap));
                else writer.WriteNull("node");
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }

    private static FixtureReceiptMap.ReceiptRow ReadRow(JsonElement serialized)
    {
        var node = JsonNode.Parse(serialized.GetRawText())?.AsObject()
            ?? throw new InvalidDataException("A versioned receipt row is not a JSON object.");
        if (node["$arrays"] is not JsonObject arrayMap)
            throw new InvalidDataException("A versioned receipt row has no projection map.");
        var references = new Dictionary<string, FixtureReceiptMap.ReceiptArrayReference>(StringComparer.Ordinal);
        foreach (var (path, reference) in arrayMap)
        {
            if (reference is not JsonObject spec || spec["index"] is not JsonValue indexValue ||
                !indexValue.TryGetValue<int>(out var propertyIndex))
                throw new InvalidDataException("A versioned receipt projection reference is malformed.");
            int? nodeId = null;
            if (spec["node"] is JsonValue nodeValue)
            {
                if (!nodeValue.TryGetValue<int>(out var parsedNode))
                    throw new InvalidDataException("A versioned receipt node ID is malformed.");
                nodeId = parsedNode;
            }
            else if (spec["node"] is not null)
                throw new InvalidDataException("A versioned receipt node ID is malformed.");
            references.Add(path, new(propertyIndex, nodeId));
        }
        node.Remove("$arrays");
        return new(JsonSerializer.SerializeToElement(node), references);
    }
}
