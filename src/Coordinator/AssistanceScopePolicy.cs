using Harness.Core;

internal static class AssistanceScopePolicy
{
    public static string RequireTransferPath(string? transferRoot, string path)
    {
        if (string.IsNullOrWhiteSpace(transferRoot))
            throw new InvalidOperationException("Upload and download are disabled until a local transfer root is explicitly scoped.");
        var root = Path.GetFullPath(transferRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(path);
        if (!candidate.StartsWith(root, PathComparison.Host))
            throw new InvalidOperationException("Transfer refused: the path is outside the session's explicit local transfer root.");
        return candidate;
    }

    public static Uri RequireAllowedUrl(string value, string? urlScope)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp || !uri.IsLoopback)
            throw new InvalidOperationException("F10 accepts only absolute local loopback HTTP URLs.");
        if (urlScope == null) throw new InvalidOperationException("No browser URL scope is configured.");
        var scope = new Uri(urlScope.Replace("*", "", StringComparison.Ordinal));
        if (!string.Equals(uri.GetLeftPart(UriPartial.Authority), scope.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase) ||
            !uri.AbsolutePath.StartsWith(scope.AbsolutePath, StringComparison.Ordinal))
            throw new InvalidOperationException($"Navigation refused: {SafeUrl(value)} is outside the session's explicit browser scope.");
        return uri;
    }

    public static Uri RequireSendDestination(string value, IReadOnlyCollection<string> allowedOrigins)
    {
        var uri = RequireLoopback(value);
        if (!allowedOrigins.Contains(uri.GetLeftPart(UriPartial.Authority), StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Send refused: {uri.GetLeftPart(UriPartial.Authority)} is not in the session's explicit send scope.");
        return uri;
    }

    private static Uri RequireLoopback(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp || !uri.IsLoopback)
            throw new InvalidOperationException("External sends are refused unless a local loopback origin is explicitly scoped.");
        return uri;
    }

    private static string SafeUrl(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri)
        ? new UriBuilder(uri) { Query = "", Fragment = "" }.Uri.AbsoluteUri
        : "local target";
}