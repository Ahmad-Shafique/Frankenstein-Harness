namespace Harness.Core;

public enum ProviderFailureKind { Authentication, RateLimited, Balance, InvalidRequest, Temporary, InvalidResponse }

public sealed class ProviderFailure(ProviderFailureKind kind, int? status = null)
    : IOException(status is null ? $"Provider {kind}." : $"Provider {kind} (HTTP {status}).")
{
    public ProviderFailureKind Kind => kind;
}
