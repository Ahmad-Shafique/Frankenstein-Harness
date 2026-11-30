using System.Diagnostics;
using Harness.Core;
using Harness.Infrastructure;

internal static class AssistanceScopeContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        directory = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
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

        VerifyDesktopActivityAndCleanup(Path.Combine(directory, "desktop-activity"), check);
    }

    private static void VerifyDesktopActivityAndCleanup(string journalDir, Action<bool, string> check)
    {
        var journal = new FixtureJournal(journalDir, coding: true);
        journal.StartCoding();

        // Spawn a user-owned sibling process that MUST survive both success and interrupted cleanups!
        Process? userProcess = null;
        Process? ownedSuccessProcess = null;
        Process? ownedInterruptProcess = null;
        try
        {
            userProcess = StartDisposableSleeper();
            var userIdentity = OwnedProcessTracker.CaptureIdentity(userProcess, "user-session-app", runOwned: false);

            // 1. Announce visible activity BEFORE opening the target app.
            var activity = journal.AnnounceDesktopActivity(
                worker: "task:ui-verify",
                requirement: "M3-09 verify visible dialog",
                app: "disposable-test-app",
                reason: "verify accessible control submission",
                authorityScope: "local-disposable-target",
                playbackEnabled: true);
            var announcedReply = journal.Execute(new(Guid.NewGuid(), "/activity"));
            check(activity.Phase == "announced" && activity.OwnedProcess == null &&
                  announcedReply.Message.Contains("task:ui-verify", StringComparison.Ordinal) &&
                  announcedReply.Message.Contains("M3-09 verify visible dialog", StringComparison.Ordinal) &&
                  announcedReply.Message.Contains("disposable-test-app", StringComparison.Ordinal) &&
                  announcedReply.Message.Contains("owner run", StringComparison.Ordinal) &&
                  announcedReply.Message.Contains("scope local-disposable-target", StringComparison.Ordinal),
                "visible desktop activity shows worker, requirement, app, reason, owner, and authority before opening target");

            // 2. Open run-owned target process and enter feature-testing phase.
            ownedSuccessProcess = StartDisposableSleeper();
            var ownedIdentity = OwnedProcessTracker.CaptureIdentity(ownedSuccessProcess, "disposable-test-app", runOwned: true);
            var testing = journal.BeginDesktopFeatureTesting(activity.Id, ownedIdentity);
            check(testing.Phase == "feature-testing" && testing.OwnedProcess == ownedIdentity &&
                  ownedIdentity.ProcessId != userIdentity.ProcessId,
                "feature testing phase binds run-owned PID and creation time distinctly from the user session");

            // 3. Takeover + reconnect + optional redacted playback.
            var taken = journal.SetDesktopActivityOwner(activity.Id, "user");
            var reconnected = journal.SetDesktopActivityOwner(activity.Id, "run");
            var playback = journal.RecordDesktopPlayback(activity.Id,
                "Clicked Submit with api_key=sk-secret-12345 at C:\\Users\\Alice\\secret.txt");
            var playbackBody = journal.LoadArtifact(playback.Id) ?? "";
            check(taken.ControlOwner == "user" && reconnected.ControlOwner == "run" &&
                  playbackBody.Contains("[redacted-secret]", StringComparison.Ordinal) &&
                  playbackBody.Contains("[host-path]", StringComparison.Ordinal) &&
                  !playbackBody.Contains("sk-secret-12345", StringComparison.Ordinal) &&
                  !playbackBody.Contains("Alice", StringComparison.Ordinal),
                "takeover, reconnect, and optional redacted playback mask secrets and host paths");

            // 4. Refuse cleanup on user-owned process and mismatched start time (PID reuse guard).
            var userCleanup = OwnedProcessTracker.CleanupOwnedProcess(userIdentity);
            var mismatchedStart = OwnedProcessTracker.CleanupOwnedProcess(
                ownedIdentity with { StartedAtUtc = ownedIdentity.StartedAtUtc.AddMinutes(-5) });
            check(!userCleanup.Terminated && !userProcess.HasExited &&
                  !mismatchedStart.Terminated && !ownedSuccessProcess.HasExited,
                "cleanup refuses user-owned processes and mismatched creation times");

            // 5. Success cleanup terminates run-owned process while user-owned process survives!
            var (terminatedSuccess, outcomeSuccess) = OwnedProcessTracker.CleanupOwnedProcess(ownedIdentity);
            var closedSuccess = journal.CompleteDesktopActivityCleanup(activity.Id, outcomeSuccess, interrupted: false);
            check(terminatedSuccess && ownedSuccessProcess.HasExited && !userProcess.HasExited &&
                  closedSuccess.Phase == "closed" &&
                  closedSuccess.CleanupOutcome!.Contains("cleanup:", StringComparison.Ordinal),
                "success cleanup closes only the run-owned process while the user-owned process survives");

            // 6. Interruption cleanup (playback disabled -> refused) terminates run-owned target while user survives!
            var second = journal.AnnounceDesktopActivity(
                worker: "task:ui-interrupt",
                requirement: "M3-09 interruption cleanup",
                app: "disposable-interrupt-app",
                reason: "verify cleanup after worker interruption",
                authorityScope: "local-disposable-target",
                playbackEnabled: false);
            var playbackDisabledRefused = false;
            try { journal.RecordDesktopPlayback(second.Id, "should not save"); }
            catch (InvalidOperationException error) when (error.Message.Contains("not enabled", StringComparison.Ordinal))
            { playbackDisabledRefused = true; }

            ownedInterruptProcess = StartDisposableSleeper();
            var interruptIdentity = OwnedProcessTracker.CaptureIdentity(ownedInterruptProcess, "disposable-interrupt-app", runOwned: true);
            journal.BeginDesktopFeatureTesting(second.Id, interruptIdentity);
            var (terminatedInterrupt, outcomeInterrupt) = OwnedProcessTracker.CleanupOwnedProcess(interruptIdentity);
            var closedInterrupt = journal.CompleteDesktopActivityCleanup(second.Id, outcomeInterrupt, interrupted: true);
            check(playbackDisabledRefused && terminatedInterrupt && ownedInterruptProcess.HasExited &&
                  !userProcess.HasExited && closedInterrupt.CleanupOutcome!.Contains("cleanup-interrupted:", StringComparison.Ordinal),
                "interruption cleanup terminates the run-owned target while playback stays opt-in and the user process survives");

            // 7. Reopen journal preserves desktop activity history and cleanup outcomes.
            var reopened = new FixtureJournal(journalDir, coding: true);
            var reopenedActivities = reopened.Execute(new(Guid.NewGuid(), "/activity")).DesktopActivities!;
            check(reopenedActivities.Length == 2 && reopenedActivities.All(item => item.Phase == "closed"),
                "desktop activity history and cleanup outcomes survive journal reopen");
        }
        finally
        {
            foreach (var proc in new[] { ownedSuccessProcess, ownedInterruptProcess, userProcess })
            {
                if (proc == null) continue;
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                proc.Dispose();
            }
        }
    }

    private static Process StartDisposableSleeper()
    {
        var info = new ProcessStartInfo("powershell.exe", "-NoProfile -Command \"Start-Sleep -Seconds 60\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        return Process.Start(info) ?? throw new IOException("Could not start disposable test process.");
    }
}
