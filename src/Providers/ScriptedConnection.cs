using Harness.Core;

namespace Harness.Providers;

public sealed class ScriptedConnection(string id, string modelId, Func<string, string> reply, TokenUsage? usage = null,
    long? contextWindow = null, long? maxOutputTokens = null, string[]? capabilities = null) : IBoundedModelConnection
{
    public string Id => id;

    public Task<ModelPage> ListAsync(string? cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new ModelPage([new(new(id, modelId), modelId, contextWindow, maxOutputTokens, capabilities)], null));
    }

    public Task<ModelTurn> TurnAsync(string selectedModel, string input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (selectedModel != modelId) throw new ArgumentException("Unexpected model route.", nameof(selectedModel));
        return Task.FromResult(new ModelTurn(reply(input), Guid.NewGuid().ToString("N"), usage));
    }

    public Task<ModelTurn> TurnBoundedAsync(string selectedModel, string input, int maxOutputTokens,
        CancellationToken cancellationToken)
    {
        if (maxOutputTokens <= 0) throw new ArgumentOutOfRangeException(nameof(maxOutputTokens));
        return TurnAsync(selectedModel, input, cancellationToken);
    }
}
