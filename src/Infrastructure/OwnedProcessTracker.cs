using System.Diagnostics;
using Harness.Core;

namespace Harness.Infrastructure;

/// <summary>
/// Tracks and cleans up run-owned OS processes using PID + creation-time verification (S09).
/// Refuses to terminate any process marked non-run-owned or whose start time does not match.
/// </summary>
public static class OwnedProcessTracker
{
    public static OwnedProcessIdentity CaptureIdentity(Process process, string appName, bool runOwned)
    {
        var startedAt = new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
        return new OwnedProcessIdentity(process.Id, startedAt, appName, runOwned);
    }

    public static (bool Terminated, string Outcome) CleanupOwnedProcess(OwnedProcessIdentity identity)
    {
        if (!identity.RunOwned)
            return (false, $"skipped user-owned process {identity.ProcessId} ({identity.AppName})");

        Process? live;
        try
        {
            live = Process.GetProcessById(identity.ProcessId);
        }
        catch (ArgumentException)
        {
            return (true, $"run-owned process {identity.ProcessId} ({identity.AppName}) already exited");
        }

        using (live)
        {
            if (live.HasExited)
                return (true, $"run-owned process {identity.ProcessId} ({identity.AppName}) already exited");

            DateTimeOffset actualStart;
            try
            {
                actualStart = new DateTimeOffset(live.StartTime.ToUniversalTime(), TimeSpan.Zero);
            }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                return (false, $"could not verify start time for process {identity.ProcessId}; skipped cleanup");
            }

            if (!OwnedProcessGuard.MatchesOwnedProcess(identity, live.Id, actualStart))
                return (false, $"PID {identity.ProcessId} creation time mismatch; refused cleanup to protect unrelated process");

            live.Kill(entireProcessTree: true);
            live.WaitForExit(5000);
            return (true, $"terminated run-owned process {identity.ProcessId} ({identity.AppName})");
        }
    }
}
