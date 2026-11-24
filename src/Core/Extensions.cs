using System.Text.Json;

namespace Harness.Core;

/// <summary>Host API that extension manifests declare compatibility with. Minor additions stay compatible.</summary>
public static class ExtensionContract
{
    public const string HostApiVersion = "1.0";

    public static bool IsCompatible(string? hostApiVersion) =>
        Version.TryParse(hostApiVersion, out var declared) && Version.TryParse(HostApiVersion, out var host) &&
        declared.Major == host.Major && declared.Minor <= host.Minor;
}
public enum ExtensionContributionKind { Provider, Tool, Command, Skill, Hook, Panel }

/// <summary>Privileges an extension may request. "process" is required by any manifest that names an executable.</summary>
public static class ExtensionPrivileges
{
    public const string Process = "process";
    public const string Network = "network";
    public const string Credentials = "credentials";
    public const string FileSystem = "filesystem";

    public static bool IsKnown(string? privilege) => privilege is Process or Network or Credentials or FileSystem;
}
public sealed record ExtensionContribution(string Id, ExtensionContributionKind Kind, string Name, string? Description = null,
    string? ToolName = null, JsonElement? ToolSchema = null);

/// <summary>A model-originated tool call resolved to the exact extension contribution pinned for its run.</summary>
public sealed record ExtensionToolIntentBinding(string ExtensionId, string ExtensionVersion, string ContributionId,
    string ToolName, ModelToolCall Call);

public sealed record ExtensionManifest(string Id, string Version, string HostApiVersion,
    IReadOnlyList<ExtensionContribution> Contributions, IReadOnlyList<string>? RequiredPrivileges = null,
    string? Executable = null, IReadOnlyList<string>? Arguments = null,
    IReadOnlyDictionary<string, string>? Configuration = null);

public enum ExtensionState { Active, Disabled }
public sealed record ExtensionStatus(string Id, Version Version, ExtensionState State, bool Trusted);
public sealed record ExtensionRecord(ExtensionManifest Manifest, bool Enabled, bool Trusted);
public sealed record ExtensionRegistration(bool Accepted, string? Message);
public enum ExtensionChangeKind { Disabled, Removed, Upgraded }
public sealed record ExtensionChange(string Id, Version PinnedVersion, Version? CurrentVersion, ExtensionChangeKind Kind);

/// <summary>
/// Versioned registration for extensions. Validation happens before activation: duplicate IDs, incompatible
/// host API versions, missing privileges and colliding contribution IDs are refused. Runs pin the enabled
/// extension versions so a later upgrade, removal or disable is reported instead of silently changing a run.
/// The coordinator owns this registry; extensions only receive the scoped operations it grants.
/// </summary>
public sealed class ExtensionRegistry
{
    private sealed record Entry(ExtensionManifest Manifest, bool Enabled, bool Trusted);

    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> owners = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyDictionary<string, Version>> pins = new(StringComparer.Ordinal);

    public ExtensionRegistry() { }

    public ExtensionRegistry(IEnumerable<ExtensionRecord> saved)
    {
        foreach (var record in saved)
            if (Add(record.Manifest, upgrade: false).Accepted)
                entries[record.Manifest.Id] = entries[record.Manifest.Id] with { Enabled = record.Enabled, Trusted = record.Trusted };
    }

    public ExtensionStatus? Status(string id) => entries.TryGetValue(id, out var entry)
        ? new(id, Version.Parse(entry.Manifest.Version), entry.Enabled ? ExtensionState.Active : ExtensionState.Disabled,
            entry.Trusted) : null;

    public IReadOnlyList<ExtensionRecord> Snapshot() => entries.Keys.Order(StringComparer.Ordinal)
        .Select(id => entries[id]).Select(entry => new ExtensionRecord(entry.Manifest, entry.Enabled, entry.Trusted)).ToArray();

    public ExtensionManifest? Manifest(string id) => entries.TryGetValue(id, out var entry) ? entry.Manifest : null;

    public ExtensionRegistration Register(ExtensionManifest manifest) => Add(manifest, upgrade: false);

    public ExtensionRegistration Upgrade(ExtensionManifest manifest) => Add(manifest, upgrade: true);

    public ExtensionRegistration DenyPrivilege(string id, string privilege)
    {
        if (!entries.TryGetValue(id, out var entry)) return new(false, $"Extension {id} is not registered.");
        if (!(entry.Manifest.RequiredPrivileges ?? []).Contains(privilege, StringComparer.Ordinal))
            return new(false, $"Extension {id} does not hold the '{privilege}' privilege.");
        if (privilege == ExtensionPrivileges.Process && entry.Manifest.Executable != null)
            return new(false, $"The '{privilege}' privilege is required to run extension {id}.");
        entries[id] = entry with
        {
            Manifest = entry.Manifest with
            {
                RequiredPrivileges = [.. (entry.Manifest.RequiredPrivileges ?? []).Where(item => item != privilege)]
            }
        };
        return new(true, null);
    }

    private ExtensionRegistration Add(ExtensionManifest manifest, bool upgrade)
    {
        if (string.IsNullOrWhiteSpace(manifest.Id) || manifest.Id.Length > 64 ||
            !(char.IsAsciiLetterOrDigit(manifest.Id[0]) &&
              manifest.Id.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_')))
            return new(false, "Extension IDs start with a letter or digit and use only letters, digits, '-' and '_'.");
        if (!Version.TryParse(manifest.Version, out var version))
            return new(false, $"Extension {manifest.Id} needs a numeric version such as 1.2.0.");
        if (!ExtensionContract.IsCompatible(manifest.HostApiVersion))
            return new(false, $"Extension {manifest.Id} targets host API {manifest.HostApiVersion ?? "unspecified"}, " +
                $"which is incompatible with host API {ExtensionContract.HostApiVersion}.");
        var registered = entries.TryGetValue(manifest.Id, out var existing) ? existing : null;
        if (registered != null && !upgrade)
            return new(false, $"Extension {manifest.Id} is already registered at version {registered.Manifest.Version}.");
        if (registered != null && version <= Version.Parse(registered.Manifest.Version))
            return new(false, $"Extension {manifest.Id} version {manifest.Version} does not upgrade {registered.Manifest.Version}.");
        if (registered == null && upgrade)
            return new(false, $"Extension {manifest.Id} is not registered.");
        var contributions = manifest.Contributions ?? [];
        if (contributions.Count == 0)
            return new(false, $"Extension {manifest.Id} declares no contributions.");
        if (contributions.Any(item => item == null || !ValidId(item.Id) || string.IsNullOrWhiteSpace(item.Name) ||
                item.Name.Length > 128 || item.Name.Any(char.IsControl) ||
                item.Kind == ExtensionContributionKind.Command && !ValidCommandName(item.Name)) ||
            contributions.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != contributions.Count)
            return new(false, $"Extension {manifest.Id} needs uniquely identified, named contributions.");
        var tools = contributions.Where(item => item.Kind == ExtensionContributionKind.Tool).ToArray();
        var configuredTools = tools.Where(item => item.ToolName != null || item.ToolSchema != null).ToArray();
        if (configuredTools.Any(item => !ModelToolProtocol.IsValidName(item.ToolName) ||
                item.ToolSchema is not { ValueKind: JsonValueKind.Object } || string.IsNullOrWhiteSpace(item.Description)))
            return new(false, $"Extension {manifest.Id} callable tools need a valid toolName, description, and object toolSchema.");
        if (configuredTools.Select(item => item.ToolName).Distinct(StringComparer.Ordinal).Count() != configuredTools.Length ||
            entries.Where(item => item.Key != manifest.Id).SelectMany(item => item.Value.Manifest.Contributions)
                .Where(item => item.Kind == ExtensionContributionKind.Tool).Any(existing =>
                    existing.ToolName != null && configuredTools.Any(tool => tool.ToolName == existing.ToolName)))
            return new(false, $"Extension {manifest.Id} declares tool names that collide.");
        try
        {
            if (configuredTools.Length > 0)
                _ = ModelToolProtocol.DefinitionBytes(configuredTools.Select(item => new ModelToolDefinition(
                    item.ToolName!, item.Description!, item.ToolSchema!.Value.Clone())).ToArray());
        }
        catch (ArgumentException error)
        {
            return new(false, $"Extension {manifest.Id} declares invalid tool schemas: {error.Message}");
        }
        var privileges = manifest.RequiredPrivileges ?? [];
        if (privileges.Any(privilege => !ExtensionPrivileges.IsKnown(privilege)))
            return new(false, $"Extension {manifest.Id} requests unsupported privileges: " +
                string.Join(", ", privileges.Where(privilege => !ExtensionPrivileges.IsKnown(privilege))) + ".");
        if (manifest.Executable == null && contributions.Any(item => item.Kind != ExtensionContributionKind.Panel))
            return new(false, $"Extension {manifest.Id} needs an executable to serve its declared contributions.");
        if (manifest.Executable != null && !privileges.Contains(ExtensionPrivileges.Process))
            return new(false, $"Extension {manifest.Id} names an executable and must request the '{ExtensionPrivileges.Process}' privilege.");
        var collisions = contributions.Where(item => owners.TryGetValue(item.Id, out var owner) && owner != manifest.Id)
            .Select(item => item.Id).ToArray();
        if (collisions.Length > 0)
            return new(false, $"Contribution IDs are already registered by another extension: {string.Join(", ", collisions)}.");
        var commands = contributions.Where(item => item.Kind == ExtensionContributionKind.Command).ToArray();
        if (commands.Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != commands.Length)
            return new(false, $"Extension {manifest.Id} declares command names that collide.");
        var commandCollision = entries.Where(item => item.Key != manifest.Id)
            .SelectMany(item => item.Value.Manifest.Contributions.Where(contribution => contribution.Kind == ExtensionContributionKind.Command))
            .Join(commands, existing => existing.Name, command => command.Name, (existing, _) => existing.Name,
                StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (commandCollision != null)
            return new(false, $"Command name '{commandCollision}' is already registered by another extension.");

        entries[manifest.Id] = new(manifest, registered?.Enabled ?? true, registered?.Trusted ?? false);
        foreach (var owned in owners.Where(item => item.Value == manifest.Id).Select(item => item.Key).ToArray()) owners.Remove(owned);
        foreach (var item in contributions) owners[item.Id] = manifest.Id;
        return new(true, null);
    }

    public bool SetEnabled(string id, bool enabled)
    {
        if (!entries.TryGetValue(id, out var entry)) return false;
        entries[id] = entry with { Enabled = enabled };
        return true;
    }

    public bool SetTrust(string id, bool trusted)
    {
        if (!entries.TryGetValue(id, out var entry)) return false;
        entries[id] = entry with { Trusted = trusted };
        return true;
    }

    /// <summary>Executable hooks need explicit trust. Disabled extensions never dispatch.</summary>
    public bool CanExecute(string id, string contributionId)
    {
        if (!entries.TryGetValue(id, out var entry) || !entry.Enabled) return false;
        var contribution = entry.Manifest.Contributions.FirstOrDefault(item => item.Id == contributionId);
        return contribution != null && (contribution.Kind != ExtensionContributionKind.Hook || entry.Trusted);
    }

    public IReadOnlyList<ExtensionContribution> Active(ExtensionContributionKind kind) => entries.Values
        .Where(entry => entry.Enabled)
        .SelectMany(entry => entry.Manifest.Contributions.Where(item => item.Kind == kind && CanExecute(entry.Manifest.Id, item.Id)))
        .OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();

    /// <summary>Records the enabled extension versions for a run. An existing pin is returned unchanged.</summary>
    public IReadOnlyDictionary<string, Version> Pin(string runId)
    {
        if (pins.TryGetValue(runId, out var existing)) return existing;
        var snapshot = entries.Where(item => item.Value.Enabled)
            .ToDictionary(item => item.Key, item => Version.Parse(item.Value.Manifest.Version), StringComparer.Ordinal);
        pins[runId] = snapshot;
        return snapshot;
    }

    /// <summary>Compares a run's pinned versions with the registry to describe any migration the run must account for.</summary>
    public IReadOnlyList<ExtensionChange> Reconcile(string runId) => pins.TryGetValue(runId, out var pinned)
        ? Compare(pinned, Snapshot()) : [];

    /// <summary>The same comparison against saved registry state, for a coordinator that reopened a run's pins.</summary>
    public static IReadOnlyList<ExtensionChange> Compare(IEnumerable<KeyValuePair<string, Version>> pinned,
        IEnumerable<ExtensionRecord> current)
    {
        var records = current.ToDictionary(record => record.Manifest.Id, StringComparer.Ordinal);
        return pinned.Select(item => !records.TryGetValue(item.Key, out var record)
            ? new ExtensionChange(item.Key, item.Value, null, ExtensionChangeKind.Removed)
            : !record.Enabled ? new ExtensionChange(item.Key, item.Value, null, ExtensionChangeKind.Disabled)
            : Version.Parse(record.Manifest.Version) != item.Value
                ? new ExtensionChange(item.Key, item.Value, Version.Parse(record.Manifest.Version), ExtensionChangeKind.Upgraded)
                : null).OfType<ExtensionChange>().OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
    }

    private static bool ValidId(string? id) => id is { Length: > 0 and <= 128 } &&
        id.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');

    private static bool ValidCommandName(string? name) => name is { Length: > 0 and <= 64 } &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');
}
/// <summary>What the coordinator hands a provider factory. Credentials arrive only for factories that declare the privilege.</summary>
public sealed class ProviderFactoryContext(HttpClient http, Func<string, string>? readCredential)
{
    public HttpClient Http { get; } = http;
    public Func<string, string>? ReadCredential { get; } = readCredential;
}

public interface IProviderFactory
{
    string Id { get; }
    IReadOnlyList<string> RequiredPrivileges { get; }
    IModelConnection Create(ProviderConnection configuration, ProviderFactoryContext context);
}

/// <summary>
/// Provider construction by registration. A saved connection names a factory ID; connections saved before
/// factories existed resolve from their kind, so existing journals keep their provider.
/// </summary>
public sealed class ProviderFactories
{
    private readonly Dictionary<string, IProviderFactory> factories = new(StringComparer.Ordinal);

    public static string DefaultFactory(ProviderKind kind) => kind == ProviderKind.Zai ? "zai" : "deepseek";

    public bool Contains(string id) => factories.ContainsKey(id);

    public void Register(IProviderFactory factory)
    {
        if (!factories.TryAdd(factory.Id, factory))
            throw new InvalidOperationException($"Provider factory '{factory.Id}' is already registered.");
    }

    public IModelConnection Create(ProviderConnection configuration, ProviderFactoryContext context)
    {
        var id = configuration.Factory ?? DefaultFactory(configuration.Kind);
        if (!factories.TryGetValue(id, out var factory))
            throw new IOException($"No provider factory '{id}' is registered for connection '{configuration.Id}'.");
        return factory.Create(configuration, factory.RequiredPrivileges.Contains(ExtensionPrivileges.Credentials)
            ? context : new ProviderFactoryContext(context.Http, null));
    }
}
