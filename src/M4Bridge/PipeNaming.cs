using System.Security.Cryptography;
using System.Text;

namespace Harness.M4Bridge;

/// <summary>Stable pipe names for a coordinator state directory on each host family.</summary>
public static class PipeNaming
{
    public const string DefaultLinuxSocketPathPrefix = "/tmp/CoreFxPipe_";

    /// <summary>
    /// Linux named pipes are Unix sockets. This short, path-derived name keeps the
    /// resulting <c>sun_path</c> below Linux's 107-byte limit.
    /// </summary>
    public static string ComputeLinuxSafeName(string stateDirectory)
    {
        var normalized = NormalizePath(stateDirectory, caseInsensitive: false);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))
            .ToLowerInvariant();
        return "fh-" + hash[..16];
    }

    /// <summary>Preserves the full legacy pipe name used by the Windows launcher.</summary>
    public static string ComputeLegacyWindowsName(string stateDirectory)
    {
        var normalized = NormalizePath(stateDirectory, caseInsensitive: true);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        return "FrankensteinHarness.Fixture." + hash;
    }

    public static string GetLinuxSocketPath(string pipeName) =>
        Path.Combine(Path.GetTempPath(), "CoreFxPipe_" + pipeName);

    private static string NormalizePath(string path, bool caseInsensitive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var root = Path.GetPathRoot(fullPath) ?? string.Empty;
        var trimmed = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (trimmed.Length == 0) trimmed = root;
        return caseInsensitive ? trimmed.ToUpperInvariant() : trimmed;
    }
}
