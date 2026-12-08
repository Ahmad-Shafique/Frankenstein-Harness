using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;

internal static class HandoffContracts
{
    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        directory = Path.GetFullPath(Path.Combine(directory, Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(directory);

        // An interrupted run: a paused goal with a plan, one candidate whose worktree is gone, one live
        // dirty worktree, a pending publication, review-reopened work, and saved artifact evidence.
        var stateA = Path.Combine(directory, "interrupted-state");
        var journal = new FixtureJournal(stateA, coding: true);
        var handoffClient = journal.RegisterClient("handoff-client");
        journal.StartCoding();
        journal.ConfigureBudget(new(10_000, 100));
        const string formatAcceptance = "format.schema matches the quoted public header.";
        const string exportAcceptance = "the CSV round trip preserves quoted fields.";
        journal.SavePlan(
        [
            new PlannedTask("format", "Write the format schema", [], formatAcceptance),
            new PlannedTask("export", "Write the export path", ["format"], exportAcceptance),
        ]);
        var missingWorktree = Path.Combine(directory, "gone-worktree");
        var candidate = "c".PadRight(40, '7');
        var missingBase = "b".PadRight(40, '3');
        journal.RecordWorkerCandidate(new("format", missingBase, candidate, missingWorktree));

        var worktree = Path.Combine(directory, "live-worktree");
        Directory.CreateDirectory(Path.Combine(worktree, "notes"));
        var draftPath = Path.Combine(worktree, "notes", "draft.txt");
        File.WriteAllText(draftPath, "draft");
        (await GitIntegration.RunAsync(worktree, "init")).RequireSuccess();
        (await GitIntegration.RunAsync(worktree, "add", ".")).RequireSuccess();
        (await GitIntegration.RunAsync(worktree, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid",
            "commit", "-m", "base")).RequireSuccess();
        var baseCommit = (await GitIntegration.RunAsync(worktree, "rev-parse", "HEAD")).RequireSuccess();
        File.WriteAllText(draftPath, "draft with an uncommitted correction");
        var exportCandidate = "e".PadRight(40, '9');
        journal.RecordWorkerCandidate(new("export", baseCommit, exportCandidate, worktree));
        journal.RecordTaskPublication("format", new VerifiedIntegration("refs/heads/harness/project",
            "p".PadRight(40, '1'), candidate, Path.Combine(directory, "tree")));
        var artifact = journal.SaveArtifact("build-log",
            $"row 412 malformed{Environment.NewLine}build log {new string('L', 400)}",
            "full worker log preserved as evidence");
        // A judge attempted "complete" without citing every criterion: the review downgrades to
        // "continue" and reopens the uncited task — exactly the evidence a handoff must carry.
        journal.RecordGoalVerdict("complete", "export fails the round trip at row 412",
            "resume export from its checkpoint", candidate,
            [new GoalCitation(formatAcceptance, "format.schema bytes verified", candidate)]);
        var paused = journal.Execute(new(Guid.NewGuid(), "/pause"));
        check(paused.Message == "Paused", "the interrupted run pauses before export");

        var preview = journal.Execute(new(Guid.NewGuid(), "/handoff preview"));
        check(preview.Message.Contains("preview", StringComparison.Ordinal) &&
            preview.Message.Contains("1 artifacts", StringComparison.Ordinal) &&
            preview.Message.Contains("host file paths", StringComparison.Ordinal),
            "the preview names the run contents and redactions without writing anything");

        // Simulate the interruption window after the bundle is promoted but before fixture.json can
        // durably record its command receipt. Preserve and inspect that complete bundle; a retry must
        // refuse the now-nonempty destination instead of overwriting or deleting it.
        var interruptedBundle = Path.Combine(directory, "receipt-interruption-handoff");
        var interruptedCommand = new Command(Guid.NewGuid(), $"/handoff export {interruptedBundle}");
        var fixturePath = Path.Combine(stateA, "fixture.json");
        var fixtureBackup = fixturePath + ".interruption-backup";
        File.Move(fixturePath, fixtureBackup);
        Directory.CreateDirectory(fixturePath);
        Reply interruptedExport;
        try
        {
            interruptedExport = journal.Execute(interruptedCommand);
        }
        finally
        {
            Directory.Delete(fixturePath);
            File.Move(fixtureBackup, fixturePath);
        }
        var interruptedReport = RunHandoff.Inspect(interruptedBundle);
        check(interruptedExport.Message.Contains("complete and inspectable", StringComparison.Ordinal) &&
              interruptedReport.HashesVerified && journal.FindReceipt(interruptedCommand.Id) == null,
            "a promoted bundle remains inspectable when saving its journal receipt fails");
        var refusedRetry = journal.Execute(interruptedCommand);
        check(refusedRetry.Message.Contains("not empty", StringComparison.Ordinal) &&
              Directory.Exists(interruptedBundle) && journal.FindReceipt(interruptedCommand.Id) == null &&
              RunHandoff.Inspect(interruptedBundle).HashesVerified,
            "a retry after receipt interruption preserves the existing bundle and does not repeat export effects");

        var stoppedBundle = Path.Combine(directory, "stopped-handoff");
        var exported = journal.Execute(new(Guid.NewGuid(), $"/handoff export {stoppedBundle}"));
        check(exported.Message.Contains("Handoff exported", StringComparison.Ordinal) &&
            Directory.Exists(Path.Combine(stoppedBundle, "journal")),
            "export writes a bundle directory for the stopped run");
        var replay = journal.Execute(new(Guid.NewGuid(), "/handoff export"));
        check(replay.Message.Contains("Use /handoff export <directory>", StringComparison.Ordinal),
            "export without a target explains the usage");
        var failedExport = journal.Execute(new(Guid.NewGuid(), $"/handoff export {stoppedBundle}"));
        check(failedExport.Message.Contains("Handoff export failed", StringComparison.Ordinal),
            "export refuses to overwrite a non-empty target");

        var stoppedManifest = JsonSerializer.Deserialize<HandoffManifest>(
            File.ReadAllBytes(Path.Combine(stoppedBundle, "handoff.json")))!;
        var runId = journal.Snapshot()!.Id;
        check(stoppedManifest.Protocol == HandoffProtocol.Version && stoppedManifest.RunId == runId &&
            stoppedManifest.Lifecycle == "Paused" && stoppedManifest.ExportedAt != default &&
            stoppedManifest.Files.Length == 2 && stoppedManifest.Artifacts.Length == 1 &&
            stoppedManifest.Artifacts[0].Id == artifact.Id &&
            stoppedManifest.Artifacts[0].Sha256 == artifact.Sha256 &&
            stoppedManifest.Artifacts[0].Path.StartsWith("journal/", StringComparison.Ordinal) &&
            !stoppedManifest.Files.Any(file => Path.IsPathRooted(file.Path)),
            "the stopped manifest is versioned, relative, and lists its journal plus one artifact");

        var stoppedReport = RunHandoff.Inspect(stoppedBundle);
        check(stoppedReport.HashesVerified && stoppedReport.Damage.Length == 0 &&
            stoppedReport.TestedCommit == null && stoppedReport.IntegratedCommit == null,
            "the fresh bundle verifies its own hashes and reports integration as unknown when none is recorded");
        var formatOutcome = stoppedReport.WorkerOutcomes.Single(entry => entry.Task == "format");
        var exportOutcome = stoppedReport.WorkerOutcomes.Single(entry => entry.Task == "export");
        check(formatOutcome.Note!.Contains("worktree missing", StringComparison.Ordinal) &&
            formatOutcome.Note.Contains(missingBase, StringComparison.Ordinal) &&
            !formatOutcome.Published && !exportOutcome.Published &&
            exportOutcome.BaseCommit == baseCommit &&
            exportOutcome.ReviewableChanges.Contains("notes/draft.txt"),
            "worker outcomes record the recoverable reference and the uncommitted changes");
        check(stoppedReport.Blockers.Any(line => line.Contains("awaits publication", StringComparison.Ordinal)) &&
            stoppedReport.Blockers.Any(line => line.Contains("reopened task export", StringComparison.Ordinal)) &&
            stoppedReport.Blockers.Any(line => line.Contains("paused", StringComparison.Ordinal)),
            "blockers name the pending publication, the reopened task, and the pause");
        check(stoppedReport.ResumeStep.Contains("Resume reopened task(s) export", StringComparison.Ordinal),
            "the resume step names the reopened task and its checkpoints");
        check(stoppedReport.Criteria.Length == 2 &&
            stoppedReport.Criteria.Single(entry => entry.Acceptance == formatAcceptance).Verdict == "continue" &&
            stoppedReport.Criteria.Single(entry => entry.Acceptance == formatAcceptance).EvidenceCommit == candidate &&
            stoppedReport.Criteria.Single(entry => entry.Acceptance == exportAcceptance).Verdict == null,
            "criteria carry their review citations, and uncited criteria show no verdict");

        var bundleJournalText = File.ReadAllText(Path.Combine(stoppedBundle, "journal", "fixture.json"));
        check(bundleJournalText.Contains(HandoffProtocol.RedactedHostPath, StringComparison.Ordinal) &&
            !bundleJournalText.Contains(stateA, StringComparison.Ordinal) &&
            !bundleJournalText.Contains(worktree, StringComparison.Ordinal) &&
            bundleJournalText.Contains(artifact.Id.ToString("D"), StringComparison.Ordinal),
            "the exported journal copy redacts host paths while keeping artifact references");
        using (var bundleState = JsonDocument.Parse(bundleJournalText))
        {
            var exportedHash = bundleState.RootElement.GetProperty("Clients")[0].GetProperty("TokenHash").GetString();
            check(exportedHash == HandoffProtocol.RedactedCredentialTarget &&
                  !bundleJournalText.Contains(handoffClient.TokenHash, StringComparison.Ordinal) &&
                  journal.ClientEvents(handoffClient.Token, 0).Cursor >= 0,
                "the handoff redacts client token hashes while the source client token remains usable");
        }

        // A completed run: the fixture finishes its twenty checkpoints and the manifest reports completion.
        var stateB = Path.Combine(directory, "completed-state");
        var completed = new FixtureJournal(stateB, coding: true);
        completed.StartCoding();
        completed.SavePlan([new PlannedTask("format", "Write the format schema", [], formatAcceptance)]);
        for (var steps = 0; steps < 30 && completed.Snapshot()!.Lifecycle != RunLifecycle.Completed; steps++)
            completed.Advance();
        check(completed.Snapshot()!.Lifecycle == RunLifecycle.Completed, "the completed run finishes its fixture");
        var completedBundle = Path.Combine(directory, "completed-handoff");
        var completedExport = completed.Execute(new(Guid.NewGuid(), $"/handoff export {completedBundle}"));
        check(completedExport.Message.Contains("Handoff exported", StringComparison.Ordinal),
            "export writes a bundle for the completed run");

        // The original workspaces disappear; the bundles move to a different filesystem path.
        Directory.Delete(stateA, recursive: true);
        Directory.Delete(stateB, recursive: true);
        var movedRoot = Path.Combine(directory, "moved", "elsewhere");
        Directory.CreateDirectory(movedRoot);
        var movedStopped = Path.Combine(movedRoot, "stopped-bundle");
        var movedCompleted = Path.Combine(movedRoot, "completed-bundle");
        Directory.Move(stoppedBundle, movedStopped);
        Directory.Move(completedBundle, movedCompleted);
        check(!Directory.Exists(stoppedBundle) && !Directory.Exists(completedBundle),
            "the bundles no longer live at their export paths");

        // A fresh journal on another path reads both bundles offline without writing anywhere.
        var readerState = Path.Combine(directory, "reader-state");
        var reader = new FixtureJournal(readerState);
        var before = Snapshot(movedStopped);
        var inspected = reader.Execute(new(Guid.NewGuid(), $"/handoff inspect {movedStopped}"));
        check(inspected.Handoff != null && inspected.Handoff.HashesVerified && inspected.Handoff.Damage.Length == 0 &&
            inspected.Handoff.RunId == runId && inspected.Handoff.Lifecycle == "Paused" &&
            inspected.Handoff.ResumeStep.Length > 0 &&
            inspected.Message.Contains("Handoff run", StringComparison.Ordinal) &&
            inspected.Message.Contains("Resume:", StringComparison.Ordinal),
            "the moved stopped bundle reads intact from a fresh workspace");
        var completedInspected = reader.Execute(new(Guid.NewGuid(), $"/handoff inspect {movedCompleted}"));
        check(completedInspected.Handoff != null && completedInspected.Handoff.Lifecycle == "Completed" &&
            completedInspected.Handoff.ResumeStep.Contains("no resume step", StringComparison.Ordinal) &&
            completedInspected.Handoff.HashesVerified &&
            completedInspected.Handoff.IntegrationRef == null &&
            completedInspected.Message.Contains("integrated unknown", StringComparison.Ordinal),
            "the moved completed bundle reports completion with an unknown integration");
        var after = Snapshot(movedStopped);
        check(after.Count == before.Count && before.All(entry => after.TryGetValue(entry.Key, out var value) && value == entry.Value),
            "inspection writes nothing inside the bundle");
        check(!File.Exists(Path.Combine(readerState, "fixture.json")) && reader.Snapshot() == null &&
            reader.FindReceipt(Guid.NewGuid()) == null,
            "inspection leaves the reader journal empty and saves no receipts");

        // Reading grants no execution authority: plain text still cannot steer the exported run.
        var stranger = reader.Execute(new(Guid.NewGuid(), "continue the exported run"));
        check(stranger.Message == "Start an active run with /goal." && stranger.Run == null,
            "reading a handoff grants no authority over the exported run");
        var freshGoal = reader.Execute(new(Guid.NewGuid(), "/goal New scope after the handoff."));
        check(freshGoal.Run != null && freshGoal.Run.Id != runId,
            "a goal on the reader host starts a new run instead of adopting the handoff");

        // Damage handling: a modified artifact, a missing artifact, a tampered journal copy, an
        // unsupported protocol, and an absent bundle are each reported rather than accepted.
        var artifactPath = inspected.Handoff!.Artifacts[0].Path.Replace('/', Path.DirectorySeparatorChar);
        var tamperedArtifact = Path.Combine(movedRoot, "tampered-artifact");
        CopyDirectory(movedStopped, tamperedArtifact);
        File.AppendAllText(Path.Combine(tamperedArtifact, artifactPath), "X");
        var tamperedReply = reader.Execute(new(Guid.NewGuid(), $"/handoff inspect {tamperedArtifact}"));
        check(tamperedReply.Handoff != null && !tamperedReply.Handoff.HashesVerified &&
            tamperedReply.Handoff.Damage.Length == 1 && tamperedReply.Handoff.Damage[0] == $"modified: {inspected.Handoff.Artifacts[0].Path}" &&
            tamperedReply.Message.Contains("damaged", StringComparison.Ordinal),
            "a modified bundle artifact is reported as damaged during inspection");
        var missingArtifact = Path.Combine(movedRoot, "missing-artifact");
        CopyDirectory(movedStopped, missingArtifact);
        File.Delete(Path.Combine(missingArtifact, artifactPath));
        var missingReply = reader.Execute(new(Guid.NewGuid(), $"/handoff inspect {missingArtifact}"));
        check(missingReply.Handoff != null && missingReply.Handoff.Damage.Length == 1 &&
            missingReply.Handoff.Damage[0] == $"missing: {inspected.Handoff.Artifacts[0].Path}",
            "a missing bundle artifact is flagged by path");
        var tamperedJournal = Path.Combine(movedRoot, "tampered-journal");
        CopyDirectory(movedStopped, tamperedJournal);
        File.AppendAllText(Path.Combine(tamperedJournal, "journal", "fixture.json"), " ");
        var journalReply = reader.Execute(new(Guid.NewGuid(), $"/handoff inspect {tamperedJournal}"));
        check(journalReply.Handoff != null && journalReply.Handoff.Damage.Single() == "modified: journal/fixture.json",
            "a modified journal copy inside the bundle is flagged");
        var unsupported = Path.Combine(movedRoot, "unsupported");
        CopyDirectory(movedStopped, unsupported);
        File.WriteAllText(Path.Combine(unsupported, "handoff.json"), "{\"Protocol\":\"Handoff/0\"}");
        var unsupportedReply = reader.Execute(new(Guid.NewGuid(), $"/handoff inspect {unsupported}"));
        check(unsupportedReply.Message.Contains("Unsupported handoff protocol", StringComparison.Ordinal) &&
            unsupportedReply.Message.Contains(HandoffProtocol.Version, StringComparison.Ordinal),
            "an unsupported protocol version is refused with the readable version");
        var absent = reader.Execute(new(Guid.NewGuid(), $"/handoff inspect {Path.Combine(movedRoot, "absent")}"));
        check(absent.Message.Contains("Handoff inspect failed", StringComparison.Ordinal) &&
            absent.Message.Contains("not found", StringComparison.Ordinal),
            "an absent bundle is a command failure, not a crash");
    }

    private static void CopyDirectory(string source, string target)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }
    }

    private static Dictionary<string, (long Length, DateTime Written)> Snapshot(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(root, file),
                file => (new FileInfo(file).Length, File.GetLastWriteTimeUtc(file)));
}
