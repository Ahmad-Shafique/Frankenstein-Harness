using Harness.Core;

namespace Harness.Infrastructure;

public sealed class ProviderCommands(FixtureJournal journal, Func<ProviderConnection, IModelConnection> connect)
{
    public async Task<Reply> ExecuteAsync(Command command, CancellationToken cancellationToken)
    {
        if (journal.FindReceipt(command.Id) is { } replay) return replay;
        var parts = command.Text.Trim().Split(' ', 4, StringSplitOptions.RemoveEmptyEntries);
        if (parts is ["/provider", "add-deepseek", var id, var credentialTarget] &&
            id.Length is > 0 and <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') &&
            !string.IsNullOrWhiteSpace(credentialTarget))
            return journal.SaveProvider(command.Id, new(id, credentialTarget));

        if (parts is not ["/provider", "refresh", var connectionId])
            return new("Use /provider add-deepseek <id> <credential-target> or /provider refresh <id>.", journal.Snapshot());

        var connection = journal.Provider(connectionId);
        if (connection == null) return new("Provider connection not configured.", journal.Snapshot());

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
