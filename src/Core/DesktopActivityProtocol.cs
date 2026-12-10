namespace Harness.Core;

/// <summary>
/// Process ownership identity bound by both PID and UTC creation time (S09 / M3-09).
/// Matching both fields ensures cleanup terminates only run-owned processes and never
/// touches a user-owned process or a reused PID.
/// </summary>
public sealed record OwnedProcessIdentity(
    int ProcessId,
    DateTimeOffset StartedAtUtc,
    string AppName,
    bool RunOwned);

/// <summary>
/// Visible desktop activity record shown before and during worker UI testing (S09 / M3-09).
/// Distinguishes announced/feature-testing phases from cleanup, tracks control owner and
/// authority scope, links optional redacted playback, and records cleanup outcomes.
/// </summary>
public sealed record DesktopActivityEntry(
    Guid Id,
    Guid RunId,
    string Worker,
    string Requirement,
    string App,
    string Reason,
    string Phase,
    string ControlOwner,
    string AuthorityScope,
    bool PlaybackEnabled,
    Guid? RedactedPlaybackArtifactId = null,
    OwnedProcessIdentity? OwnedProcess = null,
    string? CleanupOutcome = null,
    DateTimeOffset? AnnouncedAt = null,
    DateTimeOffset? ClosedAt = null);

/// <summary>Pure-policy guard verifying process ownership before terminating any target.</summary>
public static class OwnedProcessGuard
{
    public static bool MatchesOwnedProcess(OwnedProcessIdentity expected, int actualPid, DateTimeOffset actualStartedAtUtc)
    {
        if (!expected.RunOwned) return false;
        if (expected.ProcessId <= 0 || expected.ProcessId != actualPid) return false;
        return Math.Abs((expected.StartedAtUtc - actualStartedAtUtc).TotalMilliseconds) <= 500;
    }

    public static string RedactPlayback(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        var redacted = System.Text.RegularExpressions.Regex.Replace(
            raw, @"(?i)(bearer\s+[a-z0-9._\-]+|api[_-]?key\s*[:=]\s*\S+|password\s*[:=]\s*\S+)", "[redacted-secret]");
        redacted = System.Text.RegularExpressions.Regex.Replace(
            redacted, @"[A-Za-z]:\\[^\s""']+", "[host-path]");
        redacted = System.Text.RegularExpressions.Regex.Replace(
            redacted, @"(?<![A-Za-z0-9_])/(?:home|Users|tmp|var|etc|opt|srv|mnt)/[^\s""'<>]+", "[host-path]");
        return redacted;
    }
}
