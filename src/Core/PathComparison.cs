namespace Harness.Core;

/// <summary>String comparison rules for paths on the current host filesystem.</summary>
public static class PathComparison
{
    public static StringComparison Host => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;
}
