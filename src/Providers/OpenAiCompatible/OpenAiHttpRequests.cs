using System.Net.Http.Headers;
using System.Text.Json;
using Harness.Core;

namespace Harness.Providers;

/// <summary>Shared buffered JSON and SSE response-header transport for OpenAI-compatible providers.
/// Provider adapters retain ownership of endpoints, payloads, body parsing, stream cancellation policy,
/// and provider-specific usage interpretation.</summary>
internal static class OpenAiHttpRequests
{
    public static HttpRequestMessage CreateRequest(HttpMethod method, Uri uri, string credential, string? accept = null)
    {
        if (string.IsNullOrWhiteSpace(credential) || credential.Any(char.IsWhiteSpace))
            throw new ProviderFailure(ProviderFailureKind.Authentication);
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        if (accept != null) request.Headers.Accept.ParseAdd(accept);
        return request;
    }

    public static async Task<JsonDocument> SendJsonAsync(HttpClient client, HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                throw new ProviderFailure(FailureKind(status), status);
            }
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        }
        catch (HttpRequestException)
        {
            throw new ProviderFailure(ProviderFailureKind.Temporary);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ProviderFailure(ProviderFailureKind.Temporary);
        }
        catch (JsonException)
        {
            throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
        }
    }

    public static async Task<HttpResponseMessage> SendEventStreamAsync(HttpClient client, HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                response.Dispose();
                throw new ProviderFailure(FailureKind(status), status);
            }
            if (response.Content.Headers.ContentType?.MediaType != "text/event-stream")
            {
                response.Dispose();
                throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
            }
            return response;
        }
        catch (HttpRequestException)
        {
            throw new ProviderFailure(ProviderFailureKind.Temporary);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ProviderFailure(ProviderFailureKind.Temporary);
        }
    }

    private static ProviderFailureKind FailureKind(int status) => status switch
    {
        401 or 403 => ProviderFailureKind.Authentication,
        402 => ProviderFailureKind.Balance,
        429 => ProviderFailureKind.RateLimited,
        408 or >= 500 => ProviderFailureKind.Temporary,
        _ => ProviderFailureKind.InvalidRequest
    };
}
