using Harness.Core;

namespace Harness.Infrastructure;

public sealed class ProviderCommands(FixtureJournal journal, Func<ProviderConnection, IModelConnection> connect,
    Func<string, bool>? factoryExists = null)
{
    private bool FactoryExists(string id) => factoryExists?.Invoke(id) ?? ProviderFactories.DefaultFactory(ProviderKind.DeepSeek) == id ||
        ProviderFactories.DefaultFactory(ProviderKind.Zai) == id;

    private static bool ValidId(string id) => id.Length is > 0 and <= 64 &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private async Task<Reply> SaveNewProviderAsync(Guid commandId, ProviderConnection configuration,
        CancellationToken cancellationToken)
    {
        var saved = journal.SaveProvider(commandId, configuration);
        if (configuration.ManualModelIds == null && journal.Provider(configuration.Id) is { ManualModelIds: null } stored &&
            stored.CredentialTarget == configuration.CredentialTarget)
            await RefreshAsync(stored, null, cancellationToken);
        return saved;
    }

    public Task RefreshConfiguredAsync(CancellationToken cancellationToken) =>
        Task.WhenAll(journal.DiscoveryConnections().Select(connection => RefreshAsync(connection, null, cancellationToken)));

    public async Task<Reply> ExecuteAsync(Command command, CancellationToken cancellationToken)
    {
        if (journal.FindReceipt(command.Id) is { } replay) return replay;
        var text = command.Text.Trim();
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var addParts = text.Split(' ', 5, StringSplitOptions.RemoveEmptyEntries);
        if (addParts is ["/provider", "add" or "add-manual", var factory, var factoryId, var factoryTarget] &&
            ValidId(factoryId) && factory.Length is > 0 and <= 64 && !string.IsNullOrWhiteSpace(factoryTarget))
        {
            if (!FactoryExists(factory))
                return new($"No provider factory '{factory}' is available. Enable its extension first.", journal.Snapshot());
            return await SaveNewProviderAsync(command.Id, new ProviderConnection(factoryId, factoryTarget,
                addParts[1] == "add-manual" ? [] : null, Factory: factory), cancellationToken);
        }

        var builtInParts = text.Split(' ', 4, StringSplitOptions.RemoveEmptyEntries);
        if (builtInParts is ["/provider", "add-deepseek" or "add-deepseek-manual" or "add-zai", var id, var credentialTarget] &&
            ValidId(id) && !string.IsNullOrWhiteSpace(credentialTarget))
        {
            var isZai = builtInParts[1] == "add-zai";
            string[]? manualModels = builtInParts[1] == "add-deepseek-manual" ? [] : isZai ? [ProviderModelIds.ZaiGlm53Flash] : null;
            return await SaveNewProviderAsync(command.Id, new ProviderConnection(id, credentialTarget, manualModels,
                Kind: isZai ? ProviderKind.Zai : ProviderKind.DeepSeek), cancellationToken);
        }

        if (parts is ["/provider", "capacity", var capacityId, var value])
        {
            int? maximum = null;
            if (value != "none" && (!int.TryParse(value, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed) || parsed is < 1 or > 20))
                return new("Use /provider capacity <id> <integer from 1 through 20|none>.", journal.Snapshot());
            else if (value != "none")
                maximum = int.Parse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture);
            return journal.SaveProviderCapacity(command.Id, capacityId, maximum);
        }

        if (parts is ["/provider", "set-models", var manualId, ..])
        {
            var models = parts.Length >= 4 ? parts.Skip(3).ToArray() : [];
            if (models.Any(model => model.Any(char.IsControl)) || models.Distinct(StringComparer.Ordinal).Count() != models.Length)
                return new("Supply distinct exact model IDs.", journal.Snapshot());
            return journal.SaveManualModels(command.Id, manualId, models);
        }

        if (parts is not ["/provider", "refresh", var connectionId])
            return new("Use /provider add-deepseek|add-deepseek-manual|add-zai <id> <credential-target>, /provider add|add-manual <factory> <id> <credential-target>, /provider set-models <id> [models], /provider capacity <id> <1..20|none>, or /provider refresh <id>.", journal.Snapshot());

        var connection = journal.Provider(connectionId);
        if (connection == null) return new("Provider connection not configured.", journal.Snapshot());
        if (connection.ManualModelIds != null)
            return new("This connection uses manual model IDs. Use /provider set-models " + connection.Id + " [models].", journal.Snapshot());

        return await RefreshAsync(connection, command.Id, cancellationToken);
    }

    private async Task<Reply> RefreshAsync(ProviderConnection connection, Guid? commandId, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        CatalogSnapshot? snapshot = null;
        string? failure = null;
        try
        {
            snapshot = await new ModelCatalog().RefreshAsync(connect(connection), timeout.Token);
        }
        catch (ProviderFailure error) { failure = error.Kind.ToString(); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { failure = "timeout"; }
        catch (IOException) { failure = "credential or transport unavailable"; }
        catch (InvalidDataException) { failure = "invalid model catalog"; }
        cancellationToken.ThrowIfCancellationRequested();
        return journal.SaveProviderRefresh(commandId, connection, snapshot, failure);
    }
}
