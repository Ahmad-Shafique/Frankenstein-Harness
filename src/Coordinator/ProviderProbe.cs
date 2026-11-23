using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class ProviderProbe
{
    public static async Task<int> ZaiAsync(string credentialTarget, string? model)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows credentials are required.");
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(45) };
        try
        {
            var credential = WindowsCredential.ReadGenericPassword(credentialTarget);
            var connection = new ZaiConnection("zai-probe", http, () => credential);
            var selectedModel = model ?? ZaiConnection.FlashModel;
            var catalog = new ModelCatalog();
            await catalog.LoadAsync(connection, [selectedModel], default);
            var dispatch = new ModelRouter(catalog, [connection]).Bind(
                new(connection.Id, selectedModel), maxOutputTokens: 64);
            var turn = await dispatch("Reply with the single word READY.", default);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                mode = "live probe",
                requestedModel = selectedModel,
                turn.ResolvedModel,
                turn.RequestId,
                turn.FinishReason,
                turn.Usage
            }));
            return 0;
        }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        {
            Console.Error.WriteLine(error.Message);
            return 3;
        }
    }

    public static async Task<int> DeepSeekAsync(string credentialTarget, string? model)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows credentials are required.");
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(45) };
        try
        {
            var credential = WindowsCredential.ReadGenericPassword(credentialTarget);
            var connection = new DeepSeekConnection("deepseek", http, () => credential);
            var catalog = new ModelCatalog();
            var discovery = await catalog.RefreshAsync(connection);
            Console.WriteLine(JsonSerializer.Serialize(discovery));
            if (model != null)
            {
                var dispatch = new ModelRouter(catalog, [connection]).Bind(new(connection.Id, model));
                var turn = await dispatch("Reply with the single word ready.", default);
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    mode = "live probe",
                    requestedModel = model,
                    turn.ResolvedModel,
                    turn.RequestId,
                    turn.FinishReason,
                    turn.Usage
                }));
            }
            return 0;
        }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        {
            Console.Error.WriteLine(error.Message);
            return 3;
        }
    }
}
