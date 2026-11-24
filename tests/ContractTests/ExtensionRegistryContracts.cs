using Harness.Core;

internal static class ExtensionRegistryContracts
{
    private static readonly ExtensionManifest Echo = new("echo", "1.2.0", "1.0",
        [new("echo.command", ExtensionContributionKind.Command, "Echo")],
        RequiredPrivileges: [ExtensionPrivileges.Process], Executable: "run.cmd");

    public static void Run(Action<bool, string> check)
    {
        var registry = new ExtensionRegistry();
        var version = new Version("1.2.0");
        var accepted = registry.Register(Echo);
        var active = registry.Status("echo");
        check(accepted.Accepted && active is { State: ExtensionState.Active } && active.Version == version,
            "a compatible manifest with declared privileges activates");

        var duplicate = registry.Register(Echo with { Version = "2.0.0" });
        check(!duplicate.Accepted && duplicate.Message?.Contains("already registered", StringComparison.Ordinal) == true &&
            registry.Status("echo")?.Version == version,
            "a duplicate extension ID is rejected before activation and keeps the registered version");

        var incompatible = registry.Register(Echo with { Id = "future", HostApiVersion = "2.0" });
        var newerMinor = registry.Register(Echo with { Id = "newer-minor", HostApiVersion = "1.1" });
        var olderMinor = registry.Register(Echo with { Id = "older-minor", HostApiVersion = "1.0",
            Contributions = [new("older-minor.command", ExtensionContributionKind.Command, "Older")],
            RequiredPrivileges = [ExtensionPrivileges.Process], Executable = "run.cmd" });
        registry.SetEnabled("older-minor", false);
        check(!incompatible.Accepted && incompatible.Message?.Contains("host API 2.0", StringComparison.Ordinal) == true &&
            incompatible.Message.Contains(ExtensionContract.HostApiVersion, StringComparison.Ordinal) &&
            registry.Status("future") == null && !newerMinor.Accepted && olderMinor.Accepted,
            "an incompatible host API version is rejected with the host version named");

        var missing = registry.Register(new("missing", "1.0.0", "1.0",
            [new("missing.hook", ExtensionContributionKind.Hook, "Notify")], Executable: "run.cmd"));
        var missingExecutable = registry.Register(new("no-executable", "1.0.0", "1.0",
            [new("no-executable.command", ExtensionContributionKind.Command, "Command")]));
        check(!missing.Accepted && missing.Message?.Contains(ExtensionPrivileges.Process, StringComparison.Ordinal) == true &&
            registry.Status("missing") == null && !missingExecutable.Accepted &&
            missingExecutable.Message?.Contains("needs an executable", StringComparison.Ordinal) == true,
            "a manifest is rejected when its executable privilege or contribution host is missing");

        var collision = registry.Register(Echo with { Id = "other" });
        check(!collision.Accepted && collision.Message?.Contains("echo.command", StringComparison.Ordinal) == true,
            "a contribution ID already owned by another extension is rejected");

        var duplicateCommand = registry.Register(Echo with { Id = "duplicate-command",
            Contributions = [new("duplicate-command.cmd", ExtensionContributionKind.Command, "eChO")] });
        var malformedCommand = registry.Register(Echo with { Id = "malformed-command",
            Contributions = [new("malformed-command.cmd", ExtensionContributionKind.Command, "bad command")] });
        check(!duplicateCommand.Accepted && duplicateCommand.Message?.Contains("already registered", StringComparison.Ordinal) == true &&
            !malformedCommand.Accepted,
            "extension command names are unique and safe to publish in /help");

        var malformed = registry.Register(Echo with { Id = "bad id!" });
        var unnamed = registry.Register(Echo with { Contributions = [new("x.tool", ExtensionContributionKind.Tool, " ")] });
        check(!malformed.Accepted && !unnamed.Accepted,
            "invalid extension IDs and unnamed contributions are rejected");

        using var schema = System.Text.Json.JsonDocument.Parse("""{"type":"object","properties":{"key":{"type":"string"}}}""");
        var firstTool = new ExtensionManifest("first-tool", "1.0.0", "1.0",
            [new("first-tool.lookup", ExtensionContributionKind.Tool, "Lookup", "Read one value", "lookup_value", schema.RootElement.Clone())],
            [ExtensionPrivileges.Process], "run.cmd");
        var secondTool = firstTool with { Id = "second-tool", Contributions =
            [new("second-tool.lookup", ExtensionContributionKind.Tool, "Lookup", "Read one value", "lookup_value", schema.RootElement.Clone())] };
        var toolRegistry = new ExtensionRegistry();
        var registeredTool = toolRegistry.Register(firstTool);
        var duplicateToolName = toolRegistry.Register(secondTool);
        var legacyImportedTool = new ExtensionManifest("legacy-mcp", "1.0.0", "1.0",
            [new("legacy-mcp.tools", ExtensionContributionKind.Tool, "MCP server legacy")],
            [ExtensionPrivileges.Process], "mcp.cmd");
        var reopenedLegacy = new ExtensionRegistry([new ExtensionRecord(legacyImportedTool, false, false)]);
        check(registeredTool.Accepted && !duplicateToolName.Accepted && reopenedLegacy.Status("legacy-mcp") is
                { State: ExtensionState.Disabled } && reopenedLegacy.Manifest("legacy-mcp")?.Contributions.Count == 1,
            "tool function names are unique across extensions while legacy schema-less MCP registrations remain readable");

        var hook = new ExtensionManifest("notify", "1.0.0", "1.0",
            [new("notify.hook", ExtensionContributionKind.Hook, "Run finished"), new("notify.cmd", ExtensionContributionKind.Command, "Ping")],
            RequiredPrivileges: [ExtensionPrivileges.Process], Executable: "run.cmd");
        check(registry.Register(hook).Accepted && !registry.CanExecute("notify", "notify.hook") &&
            registry.CanExecute("notify", "notify.cmd") && registry.SetTrust("notify", true) &&
            registry.CanExecute("notify", "notify.hook"),
            "a manifest-triggered executable hook requires explicit trust while its command runs");

        var pins = registry.Pin("run-a");
        check(registry.SetEnabled("echo", false) && !registry.CanExecute("echo", "echo.command") &&
            pins["echo"] == version && !registry.SetEnabled("missing", false) && !registry.SetTrust("missing", true),
            "disabling stops dispatch without changing a run's pinned versions, and unknown IDs are refused");

        var changes = registry.Reconcile("run-a");
        check(changes.SequenceEqual([new ExtensionChange("echo", version, null, ExtensionChangeKind.Disabled)]) &&
            registry.Active(ExtensionContributionKind.Command).Select(item => item.Id).ToHashSet().SetEquals(["notify.cmd"]),
            "a pinned run reports an extension disabled after it was pinned");

        registry.SetEnabled("echo", true);
        var upgraded = registry.Upgrade(Echo with { Version = "1.3.0" });
        var downgraded = registry.Upgrade(Echo with { Version = "1.2.0" });
        var current = registry.Status("echo");
        check(upgraded.Accepted && registry.Reconcile("run-a").SequenceEqual(
            [new ExtensionChange("echo", version, new Version("1.3.0"), ExtensionChangeKind.Upgraded)]) &&
            !downgraded.Accepted && current?.Version == new Version("1.3.0"),
            "an upgrade is reported as a migration for pinned runs and a downgrade is refused");

        var reopened = new ExtensionRegistry(registry.Snapshot());
        var restored = reopened.Status("echo");
        var pinnedAgain = reopened.Pin("run-b");
        check(reopened.Status("notify") is { Trusted: true } && restored?.Version == new Version("1.3.0") &&
            reopened.CanExecute("notify", "notify.hook") && reopened.Reconcile("run-b").Count == 0 &&
            pinnedAgain["echo"] == new Version("1.3.0"),
            "registry state reconstructs from its saved snapshot with versions and trust intact");
    }
}
