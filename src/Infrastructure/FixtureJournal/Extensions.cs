using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    private string Announced() => announcedCommands.Count == 0 ? "" : " Extension commands: " +
        string.Join(", ", announcedCommands.Select(item => $"/{item.Name} ({item.Description})")) + ".";

    public void SetExtensionCommands(IEnumerable<ExtensionContribution> commands)
    {
        static string Clean(string value) => string.Concat(value.Where(character => !char.IsControl(character)).Take(256)).Trim();
        lock (gate)
        {
            announcedCommands.Clear();
            announcedCommands.AddRange(commands.Select(command =>
                (Clean(command.Name), Clean(command.Description ?? $"extension command {command.Name}"))));
        }
    }

    public ExtensionRecord[] Extensions()
    {
        lock (gate) return state.Extensions ?? [];
    }

    public IReadOnlyDictionary<string, Version> PinnedExtensions(Guid runId)
    {
        lock (gate)
        {
            if (!(state.ExtensionPins ?? []).TryGetValue(runId.ToString("N"), out var saved))
                return new Dictionary<string, Version>(StringComparer.Ordinal);
            return saved.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Select(item => item.Split('=', 2))
                .Where(item => item.Length == 2)
                .ToDictionary(item => item[0], item => Version.Parse(item[1]), StringComparer.Ordinal);
        }
    }

    public ModelAttempt? FindAttempt(Guid id)
    {
        lock (gate) return (state.Attempts ?? []).SingleOrDefault(attempt => attempt.Id == id);
    }

    public void SaveExtensions(IReadOnlyList<ExtensionRecord> records)
    {
        lock (gate) Save(state with { Extensions = records.ToArray() });
    }

    public void NoteExtension(string note)
    {
        lock (gate)
        {
            var run = state.Run;
            Save(run == null ? state : state with { Run = Append(run, "Extensions changed", note) });
        }
    }

    /// <summary>Stores an extension command's reply as a durable receipt, so a replayed command ID returns the same reply.</summary>
    public Reply SaveExtensionReceipt(Guid commandId, Reply reply, string? note)
    {
        lock (gate)
        {
            var run = state.Run;
            if (run != null && note != null) run = Append(run, "Extension command", note);
            reply = reply with { Run = run };
            Save(state with { Run = run, Receipts = new(state.Receipts) { [commandId] = reply } });
            return reply;
        }
    }

    /// <summary>Records which enabled extension versions a run started with. An existing record is returned unchanged.</summary>
    public IReadOnlyDictionary<string, Version> PinExtensions(Guid runId)
    {
        lock (gate)
        {
            var pins = new Dictionary<string, string>(state.ExtensionPins ?? [], StringComparer.Ordinal);
            static IReadOnlyDictionary<string, Version> Parse(string saved) => saved.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Select(item => item.Split('=')).ToDictionary(item => item[0], item => Version.Parse(item[1]), StringComparer.Ordinal);
            if (pins.TryGetValue(runId.ToString("N"), out var existing)) return Parse(existing);
            var enabled = Parse(string.Join(';', (state.Extensions ?? []).Where(record => record.Enabled)
                .Select(record => $"{record.Manifest.Id}={record.Manifest.Version}")));
            pins[runId.ToString("N")] = string.Join(';', enabled.Select(item => $"{item.Key}={item.Value}"));
            Save(state with { ExtensionPins = pins });
            return enabled;
        }
    }

    /// <summary>Claims one trusted hook delivery before dispatch, preventing a restart from replaying its side effect.</summary>
    public bool TryClaimExtensionHook(Guid runId, string extensionId, string contributionId, string eventName)
    {
        lock (gate)
        {
            var key = $"{runId:N}:{extensionId}:{contributionId}:{eventName}";
            var receipts = new HashSet<string>(state.ExtensionHookReceipts ?? [], StringComparer.Ordinal);
            if (!receipts.Add(key)) return false;
            Save(state with { ExtensionHookReceipts = [.. receipts.Order(StringComparer.Ordinal)] });
            return true;
        }
    }

}
