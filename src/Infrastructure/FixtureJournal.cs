using System.Text.Json;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed class FixtureJournal
{
    public sealed record State(FixtureRun? Run, Dictionary<Guid, Reply> Receipts);

    private readonly string path;
    private State state;
    private readonly object gate = new();

    public FixtureJournal(string directory)
    {
        Directory.CreateDirectory(directory);
        path = Path.Combine(directory, "fixture.json");
        state = File.Exists(path)
            ? JsonSerializer.Deserialize<State>(File.ReadAllBytes(path))
                ?? throw new InvalidDataException("Empty fixture journal.")
            : new(null, []);
    }

    public Reply Execute(Command command)
    {
        lock (gate)
        {
            var text = command.Text.Trim();
            var run = state.Run;
            if (state.Receipts.TryGetValue(command.Id, out var saved))
                return saved;
            if (text == "/help")
                return new("/goal <text>, /status, /help. Plain text adds direction.", run);
            if (text == "/status")
                return new(run == null ? "No fixture run." : $"Checkpoint {run.Steps}/20", run);
            if (text.Length == 0 || (text.StartsWith('/') && !text.StartsWith("/goal ", StringComparison.Ordinal)))
                return new("Use /help for available commands.", run);

            string kind;
            string detail;
            if (text.StartsWith("/goal ", StringComparison.Ordinal))
            {
                detail = text[6..].Trim();
                if (run is null || run.Steps == 20)
                    run = new(Guid.NewGuid(), detail, 0, []);
                else
                    run = run with { Goal = detail };
                kind = "Goal";
            }
            else
            {
                if (run is null || run.Steps == 20)
                    return new("Start an active run with /goal.", run);
                kind = "Direction recorded";
                detail = text;
            }

            run = Append(run, kind, detail);
            var reply = new Reply(kind, run);
            var receipts = new Dictionary<Guid, Reply>(state.Receipts) { [command.Id] = reply };
            Save(new(run, receipts));
            return reply;
        }
    }

    public void Advance()
    {
        lock (gate)
        {
            if (state.Run is not { Steps: < 20 } run) return;
            run = run with { Steps = run.Steps + 1 };
            Save(state with { Run = Append(run, "Checkpoint", $"{run.Steps}/20") });
        }
    }

    private static FixtureRun Append(FixtureRun run, string kind, string text) =>
        run with { Events = [.. run.Events, new(run.Events.Length + 1, kind, text)] };

    private void Save(State next)
    {
        var temporary = path + ".next";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, next);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
        state = next;
    }
}
