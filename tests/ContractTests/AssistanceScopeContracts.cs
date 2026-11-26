internal static class AssistanceScopeContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        var root = Path.GetFullPath(Path.Combine(directory, "transfers"));
        var inside = Path.Combine(root, "upload.txt");
        check(AssistanceScopePolicy.RequireTransferPath(root, inside) == Path.GetFullPath(inside),
            "an explicitly scoped local transfer path is accepted");

        var outsideRefused = false;
        try { _ = AssistanceScopePolicy.RequireTransferPath(root, Path.Combine(directory, "outside.txt")); }
        catch (InvalidOperationException error) when (error.Message.Contains("outside the session's explicit local transfer root", StringComparison.Ordinal))
        { outsideRefused = true; }
        check(outsideRefused, "an out-of-scope transfer path is refused");

        var noRootRefused = false;
        try { _ = AssistanceScopePolicy.RequireTransferPath(null, inside); }
        catch (InvalidOperationException error) when (error.Message.Contains("explicitly scoped", StringComparison.Ordinal))
        { noRootRefused = true; }
        check(noRootRefused, "a transfer is refused when the run has no explicit transfer root");

        var localOrigin = "http://127.0.0.1:17770";
        check(AssistanceScopePolicy.RequireSendDestination(localOrigin + "/receive", [localOrigin]).AbsolutePath == "/receive",
            "a local send is accepted only for its explicitly scoped origin");

        var otherOriginRefused = false;
        try { _ = AssistanceScopePolicy.RequireSendDestination("http://127.0.0.1:17771/receive", [localOrigin]); }
        catch (InvalidOperationException error) when (error.Message.Contains("not in the session's explicit send scope", StringComparison.Ordinal))
        { otherOriginRefused = true; }
        check(otherOriginRefused, "a send to an origin outside the explicit scope is refused");

        var externalRefused = false;
        try { _ = AssistanceScopePolicy.RequireSendDestination("https://example.com/receive", ["https://example.com"]); }
        catch (InvalidOperationException error) when (error.Message.Contains("local loopback origin", StringComparison.Ordinal))
        { externalRefused = true; }
        check(externalRefused, "external sends stay refused in the local fixture adapter");

        var urlScope = "http://127.0.0.1:17770/ui/*";
        check(AssistanceScopePolicy.RequireAllowedUrl("http://127.0.0.1:17770/ui/next", urlScope).AbsolutePath == "/ui/next",
            "navigation stays inside the explicit local browser scope");
        var outsideUrlRefused = false;
        try { _ = AssistanceScopePolicy.RequireAllowedUrl("http://127.0.0.1:17770/outside", urlScope); }
        catch (InvalidOperationException error) when (error.Message.Contains("outside the session's explicit browser scope", StringComparison.Ordinal))
        { outsideUrlRefused = true; }
        check(outsideUrlRefused, "navigation outside the explicit browser scope is refused");
    }
}
