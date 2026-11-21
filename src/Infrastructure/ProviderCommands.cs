using Harness.Core;

namespace Harness.Infrastructure;

public sealed class ProviderCommands(FixtureJournal journal, Func<ProviderConnection, IModelConnection> connect)
{
    public async Task<Reply> ExecuteAsync(Command command, CancellationToken cancellationToken)
    {
        if (journal.FindReceipt(command.Id) is { } replay) return replay;
        var parts = command.Text.Trim().Split(' ', 4, StringSplitOptions.RemoveEmptyEntries);
        if (parts is ["/provider", "add-deepseek" or "add-deepseek-manual", var id, var credentialTarget] &&
            id.Length is > 0 and <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') &&
            !string.IsNullOrWhiteSpace(credentialTarget))
            return journal.SaveProvider(command.Id, new(id, credentialTarget, parts[1] == "add-deepseek-manual" ? [] : null));

        if (parts is ["/provider", "set-models", var manualId, ..])
        {
            var models = parts.Length == 4 ? parts[3].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) : [];
            if (models.Any(model => model.Any(char.IsControl)) || models.Distinct(StringComparer.Ordinal).Count() != models.Length)
                return new("Supply distinct exact model IDs.", journal.Snapshot());
            return journal.SaveManualModels(command.Id, manualId, models);
        }

        if (parts is not ["/provider", "refresh", var connectionId])
            return new("Use /provider add-deepseek|add-deepseek-manual <id> <credential-target>, /provider set-models <id> [models], or /provider refresh <id>.", journal.Snapshot());

        var connection = journal.Provider(connectionId);
        if (connection == null) return new("Provider connection not configured.", journal.Snapshot());
        if (connection.ManualModelIds != null)
            return new("This connection uses manual model IDs. Use /provider set-models " + connection.Id + " [models].", journal.Snapshot());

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
        return journal.SaveProviderRefresh(command.Id, connection, snapshot, failure);
    }
}
