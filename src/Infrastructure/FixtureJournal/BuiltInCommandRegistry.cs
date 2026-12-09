using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    private enum SlowCommandKind { Doctor, Changes, Handoff, FixtureComparison }

    private sealed record BuiltInCommand(
        string Name,
        string Domain,
        Func<FixtureJournal, string, bool> Matches,
        Func<FixtureJournal, Guid, string, FixtureRun?, Reply>? FastHandler = null,
        SlowCommandKind? SlowKind = null)
    {
        public bool IsSlow => SlowKind != null;
    }

    private sealed class BuiltInCommandRegistry
    {
        private readonly List<BuiltInCommand> commands = [];

        public void Register(BuiltInCommand command)
        {
            ArgumentNullException.ThrowIfNull(command);
            if (commands.Any(existing => existing.Name == command.Name))
                throw new InvalidOperationException($"Built-in command '{command.Name}' is already registered.");
            commands.Add(command);
        }

        public bool TryMatch(FixtureJournal journal, string text, out BuiltInCommand? matched)
        {
            foreach (var command in commands)
            {
                if (command.Matches(journal, text))
                {
                    matched = command;
                    return true;
                }
            }
            matched = null;
            return false;
        }

        public static BuiltInCommandRegistry CreateDefault()
        {
            var registry = new BuiltInCommandRegistry();
            RegisterSlowCommands(registry);
            RegisterRunCommands(registry);
            RegisterProjectAndPlanCommands(registry);
            RegisterStaffingCommands(registry);
            RegisterModelAndUsageCommands(registry);
            RegisterReviewAndHistoryCommands(registry);
            return registry;
        }
    }

    /// <summary>Registers a built-in text command through the registry seam without adding dispatch branches.</summary>
    public void RegisterBuiltIn(string name, string domain, Func<string, bool> matches,
        Func<Guid, string, FixtureRun?, Reply> handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        ArgumentNullException.ThrowIfNull(matches);
        ArgumentNullException.ThrowIfNull(handler);
        lock (gate)
        {
            builtInCommands.Register(new BuiltInCommand(
                name,
                domain,
                (_, text) => matches(text),
                (_, commandId, text, run) => handler(commandId, text, run)));
        }
    }
}
