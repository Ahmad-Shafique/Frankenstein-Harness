using System.Text;
using System.Text.Json;
using Harness.Core;

namespace Harness.Infrastructure;

/// <summary>
/// Portable run handoff (S05): exports one run's journal evidence into a self-verifying bundle that an
/// offline reader can inspect from any other path without the original workspace. The bundle is a
/// directory: handoff.json (the versioned manifest), journal/&lt;journal file&gt; (a redacted snapshot
/// copy) and journal/&lt;journal file&gt;.artifact-&lt;id&gt; payloads. Manifest paths are relative and
/// slash-separated; every listed file carries its byte count and SHA-256. Inspection is read-only and
/// grants no execution authority over the exported run.
/// </summary>
internal sealed record HandoffExportStage(HandoffManifest Manifest, string TargetDirectory,
    string StagingDirectory, bool DestinationWasEmpty);

public static class RunHandoff
{
    /// <summary>Writes the bundle for the run recorded in the journal state and returns its manifest.</summary>
    public static HandoffManifest Export(FixtureJournal.State state, string journalPath, string targetDirectory)
    {
        if (Directory.Exists(targetDirectory) && Directory.EnumerateFileSystemEntries(targetDirectory).Any())
            throw new IOException($"Handoff target {Path.GetFullPath(targetDirectory)} exists and is not empty.");
        var (manifest, redactedJournal, payloads) = Compose(state, journalPath);
        var journalFile = Path.Combine(targetDirectory, HandoffProtocol.JournalDirectoryName,
            Path.GetFileName(journalPath));
        Directory.CreateDirectory(Path.GetDirectoryName(journalFile)!);
        File.WriteAllBytes(journalFile, redactedJournal);
        foreach (var (relativePath, content) in payloads)
            File.WriteAllBytes(Path.Combine(targetDirectory, relativePath), content);
        File.WriteAllBytes(Path.Combine(targetDirectory, HandoffProtocol.ManifestFileName),
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(manifest)));
        return manifest;
    }

    /// <summary>Captures and writes a complete bundle in a unique sibling directory for later CAS promotion.</summary>
    internal static async Task<HandoffExportStage> PrepareExportAsync(FixtureJournal.State state, string journalPath,
        string targetDirectory, CancellationToken cancellationToken)
    {
        var target = Path.GetFullPath(targetDirectory);
        var parent = Path.GetDirectoryName(target) ?? throw new IOException("Handoff target has no parent directory.");
        Directory.CreateDirectory(parent);
        var destinationWasEmpty = CheckDestination(target);
        var staging = target + ".staging-" + Guid.NewGuid().ToString("N");
        try
        {
            var (manifest, redactedJournal, payloads) = await ComposeAsync(state, journalPath, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(staging);
            var journalFile = Path.Combine(staging, HandoffProtocol.JournalDirectoryName, Path.GetFileName(journalPath));
            Directory.CreateDirectory(Path.GetDirectoryName(journalFile)!);
            await File.WriteAllBytesAsync(journalFile, redactedJournal, cancellationToken);
            foreach (var (relativePath, content) in payloads)
                await File.WriteAllBytesAsync(Path.Combine(staging, relativePath), content, cancellationToken);
            var manifestPath = Path.Combine(staging, HandoffProtocol.ManifestFileName);
            await File.WriteAllBytesAsync(manifestPath, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(manifest)), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return new(manifest, target, staging, destinationWasEmpty);
        }
        catch
        {
            DiscardExportStage(staging);
            throw;
        }
    }

    /// <summary>Revalidates the original destination condition and promotes the completed sibling staging directory.</summary>
    internal static HandoffManifest PromoteExport(HandoffExportStage stage)
    {
        var destinationIsEmpty = CheckDestination(stage.TargetDirectory);
        if (destinationIsEmpty != stage.DestinationWasEmpty)
            throw new IOException("Handoff target changed while the bundle was being prepared; retry with an empty target.");

        if (!stage.DestinationWasEmpty)
        {
            Directory.Move(stage.StagingDirectory, stage.TargetDirectory);
            return stage.Manifest;
        }

        var backup = stage.TargetDirectory + ".empty-" + Guid.NewGuid().ToString("N");
        Directory.Move(stage.TargetDirectory, backup);
        try
        {
            Directory.Move(stage.StagingDirectory, stage.TargetDirectory);
        }
        catch
        {
            if (!Directory.Exists(stage.TargetDirectory) && Directory.Exists(backup))
                Directory.Move(backup, stage.TargetDirectory);
            throw;
        }
        try { Directory.Delete(backup); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return stage.Manifest;
    }

    internal static void DiscardExportStage(string stagingDirectory)
    {
        try { if (Directory.Exists(stagingDirectory)) Directory.Delete(stagingDirectory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static bool CheckDestination(string target)
    {
        if (File.Exists(target)) throw new IOException($"Handoff target {target} exists and is not an empty directory.");
        if (!Directory.Exists(target)) return false;
        if (Directory.EnumerateFileSystemEntries(target).Any())
            throw new IOException($"Handoff target {target} exists and is not empty.");
        return true;
    }

    /// <summary>Builds the manifest without writing anything, so the user can preview the export asynchronously.</summary>
    internal static async Task<HandoffManifest> PreviewAsync(FixtureJournal.State state, string journalPath,
        CancellationToken cancellationToken) =>
        (await ComposeAsync(state, journalPath, cancellationToken)).Manifest;

    internal static async Task<HandoffReport> InspectAsync(string bundleDirectory, CancellationToken cancellationToken)
    {
        var manifestPath = Path.Combine(bundleDirectory, HandoffProtocol.ManifestFileName);
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException($"Handoff manifest not found at {Path.GetFullPath(manifestPath)}.");
        var manifest = JsonSerializer.Deserialize<HandoffManifest>(await File.ReadAllBytesAsync(manifestPath, cancellationToken))
            ?? throw new InvalidDataException("The handoff manifest is empty.");
        if (manifest.Protocol != HandoffProtocol.Version)
            throw new InvalidDataException($"Unsupported handoff protocol '{manifest.Protocol}'; this reader reads {HandoffProtocol.Version}.");
        var damage = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in manifest.Files ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsSafeRelativePath(file.Path)) { damage.Add($"unsafe path: {file.Path}"); continue; }
            if (!seen.Add(file.Path)) { damage.Add($"duplicate path: {file.Path}"); continue; }
            var full = Path.Combine(bundleDirectory, file.Path);
            if (!File.Exists(full)) { damage.Add($"missing: {file.Path}"); continue; }
            var content = await File.ReadAllBytesAsync(full, cancellationToken);
            var actualSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content));
            if (file.Bytes != content.Length || file.Sha256 != actualSha) damage.Add($"modified: {file.Path}");
        }
        foreach (var artifact in manifest.Artifacts ?? [])
            if (!(manifest.Files ?? []).Any(file => file.Path == artifact.Path && file.Bytes == artifact.Bytes && file.Sha256 == artifact.Sha256))
                damage.Add($"artifact manifest mismatch: {artifact.Path}");
        return new HandoffReport(manifest.RunId, manifest.Goal, manifest.Lifecycle, manifest.IntegrationRef,
            manifest.TestedCommit, manifest.IntegratedCommit, manifest.Criteria ?? [], manifest.WorkerOutcomes ?? [],
            manifest.Blockers ?? [], manifest.ResumeStep, manifest.Artifacts ?? [],
            HashesVerified: damage.Count == 0, Damage: damage.ToArray(), ExportedAt: manifest.ExportedAt);
    }

    /// <summary>Builds the manifest without writing anything, so the user can preview the export.</summary>
    public static HandoffManifest Preview(FixtureJournal.State state, string journalPath) =>
        Compose(state, journalPath).Manifest;

    /// <summary>
    /// Reads one exported bundle offline and read-only: verifies every listed file against the manifest's
    /// byte count and SHA-256, flags missing, modified, duplicated or unsafe paths as damage, and returns
    /// the recorded commits, criteria, worker outcomes, blockers and resume step. Missing or unreadable
    /// manifests and unsupported protocol versions throw; the caller reports them as command failures.
    /// </summary>
    public static HandoffReport Inspect(string bundleDirectory)
    {
        var manifestPath = Path.Combine(bundleDirectory, HandoffProtocol.ManifestFileName);
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException($"Handoff manifest not found at {Path.GetFullPath(manifestPath)}.");
        var manifest = JsonSerializer.Deserialize<HandoffManifest>(File.ReadAllBytes(manifestPath))
            ?? throw new InvalidDataException("The handoff manifest is empty.");
        if (manifest.Protocol != HandoffProtocol.Version)
            throw new InvalidDataException($"Unsupported handoff protocol '{manifest.Protocol}'; this reader reads {HandoffProtocol.Version}.");
        var damage = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in manifest.Files ?? [])
        {
            if (!IsSafeRelativePath(file.Path)) { damage.Add($"unsafe path: {file.Path}"); continue; }
            if (!seen.Add(file.Path)) { damage.Add($"duplicate path: {file.Path}"); continue; }
            var full = Path.Combine(bundleDirectory, file.Path);
            if (!File.Exists(full)) { damage.Add($"missing: {file.Path}"); continue; }
            var content = File.ReadAllBytes(full);
            var actualSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content));
            if (file.Bytes != content.Length || file.Sha256 != actualSha) damage.Add($"modified: {file.Path}");
        }
        foreach (var artifact in manifest.Artifacts ?? [])
            if (!(manifest.Files ?? []).Any(file => file.Path == artifact.Path && file.Bytes == artifact.Bytes && file.Sha256 == artifact.Sha256))
                damage.Add($"artifact manifest mismatch: {artifact.Path}");
        return new HandoffReport(manifest.RunId, manifest.Goal, manifest.Lifecycle, manifest.IntegrationRef,
            manifest.TestedCommit, manifest.IntegratedCommit, manifest.Criteria ?? [], manifest.WorkerOutcomes ?? [],
            manifest.Blockers ?? [], manifest.ResumeStep, manifest.Artifacts ?? [],
            HashesVerified: damage.Count == 0, Damage: damage.ToArray(), ExportedAt: manifest.ExportedAt);
    }

    /// <summary>
    /// Builds the full manifest plus the exact bytes to write: the redacted journal snapshot and each
    /// artifact payload. Hashes are computed over these bytes, so what is verified matches what ships.
    /// </summary>
    private static async Task<(HandoffManifest Manifest, byte[] RedactedJournal, (string RelativePath, byte[] Content)[] Payloads)>
        ComposeAsync(FixtureJournal.State state, string journalPath, CancellationToken cancellationToken)
    {
        var run = state.Run ?? throw new InvalidOperationException("Handoff export requires a run.");
        var verdicts = (state.Verdicts ?? []).Where(entry => entry.RunId == run.Id).ToArray();
        var latest = verdicts.Length > 0 ? verdicts[^1] : null;
        var criteria = (state.Plan ?? []).Select(task => task.Acceptance)
            .Where(acceptance => !string.IsNullOrWhiteSpace(acceptance)).Distinct(StringComparer.Ordinal)
            .Select(acceptance =>
            {
                var citation = latest?.Citations.LastOrDefault(entry => entry.Criterion == acceptance);
                return new HandoffCriterion(acceptance, citation != null ? latest!.Verdict : null,
                    citation?.Commit, citation == null ? [] : [citation.Evidence]);
            }).ToArray();
        var publications = state.TaskPublications ?? [];
        var outcomes = new List<HandoffWorkerOutcome>();
        foreach (var candidate in (state.WorkerCandidates ?? []).GroupBy(item => item.Task, StringComparer.Ordinal)
                     .Select(group => group.Last()))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (changes, note) = await ProbeUncommittedWorkAsync(candidate.Base, candidate.Worktree, cancellationToken);
            outcomes.Add(new HandoffWorkerOutcome(candidate.Task, candidate.Base, candidate.Commit,
                publications.Any(publication => publication.Task == candidate.Task && publication.Published), changes, note));
        }
        var journalFileName = Path.GetFileName(journalPath);
        var redactedJournal = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(RedactForHandoff(state)));
        var files = new List<HandoffFileEntry>
        {
            new($"{HandoffProtocol.JournalDirectoryName}/{journalFileName}", redactedJournal.Length, Sha256(redactedJournal))
        };
        var payloads = new List<(string RelativePath, byte[] Content)>();
        var artifacts = new List<HandoffArtifactEntry>();
        foreach (var artifact in state.Artifacts ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            var content = await ReadArtifactAsync(journalPath, artifact, cancellationToken);
            var relativePath = $"{HandoffProtocol.JournalDirectoryName}/{journalFileName}.artifact-{artifact.Id.ToString("N")}";
            artifacts.Add(new(artifact.Name, artifact.Id, relativePath, content.Length, Sha256(content), artifact.Note));
            files.Add(new(relativePath, content.Length, Sha256(content)));
            payloads.Add((relativePath.Replace('/', Path.DirectorySeparatorChar), content));
        }
        var manifest = new HandoffManifest(HandoffProtocol.Version, run.Id, run.Goal, run.Lifecycle.ToString(),
            DateTimeOffset.UtcNow, state.FinalIntegration?.Ref, state.FinalIntegration?.Candidate,
            state.FinalIntegration is { } integration && state.FinalPublished ? integration.Candidate : null,
            criteria, outcomes.ToArray(), CollectBlockers(state, run, latest), DeriveResumeStep(state, run, latest),
            artifacts.ToArray(), files.ToArray(),
            ["client bearer tokens", "provider credential targets", "host file paths"]);
        return (manifest, redactedJournal, payloads.ToArray());
    }

    private static async Task<byte[]> ReadArtifactAsync(string journalPath, Artifact artifact,
        CancellationToken cancellationToken)
    {
        var source = journalPath + ".artifact-" + artifact.Id.ToString("N");
        if (!File.Exists(source))
            throw new IOException($"Artifact {artifact.Name} ({artifact.Id:D}) is missing on disk; the handoff would be incomplete.");
        var content = await File.ReadAllBytesAsync(source, cancellationToken);
        if (Sha256(content) != artifact.Sha256)
            throw new IOException($"Artifact {artifact.Name} ({artifact.Id:D}) changed on disk; fix or remove it before export.");
        return content;
    }

    private static async Task<(string[] Changes, string? Note)> ProbeUncommittedWorkAsync(string? baseCommit,
        string? worktree, CancellationToken cancellationToken)
    {
        if (worktree == null) return ([], "worktree unknown; recover the task from its recorded base");
        if (!Directory.Exists(worktree)) return ([], $"worktree missing; recoverable reference: base commit {baseCommit}");
        try
        {
            var result = await GitIntegration.RunAsync(worktree, cancellationToken, "status", "--porcelain");
            if (result.ExitCode != 0) throw new IOException(result.Error.Trim());
            var changes = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.Length > 3).Select(line => line[3..].Trim()).ToArray();
            return (changes, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            return ([], $"worktree status unavailable: {error.Message}");
        }
    }

    private static (HandoffManifest Manifest, byte[] RedactedJournal, (string RelativePath, byte[] Content)[] Payloads)
        Compose(FixtureJournal.State state, string journalPath)
    {
        var run = state.Run ?? throw new InvalidOperationException("Handoff export requires a run.");
        var verdicts = (state.Verdicts ?? []).Where(entry => entry.RunId == run.Id).ToArray();
        var latest = verdicts.Length > 0 ? verdicts[^1] : null;
        var criteria = (state.Plan ?? [])
            .Select(task => task.Acceptance)
            .Where(acceptance => !string.IsNullOrWhiteSpace(acceptance))
            .Distinct(StringComparer.Ordinal)
            .Select(acceptance =>
            {
                var citation = latest?.Citations.LastOrDefault(entry => entry.Criterion == acceptance);
                return new HandoffCriterion(acceptance, citation != null ? latest!.Verdict : null,
                    citation?.Commit, citation == null ? [] : [citation.Evidence]);
            })
            .ToArray();
        var publications = state.TaskPublications ?? [];
        var outcomes = (state.WorkerCandidates ?? [])
            .GroupBy(candidate => candidate.Task, StringComparer.Ordinal)
            .Select(group => group.Last())
            .Select(candidate =>
            {
                var (changes, note) = ProbeUncommittedWork(candidate.Base, candidate.Worktree);
                return new HandoffWorkerOutcome(candidate.Task, candidate.Base, candidate.Commit,
                    publications.Any(publication => publication.Task == candidate.Task && publication.Published),
                    changes, note);
            })
            .ToArray();
        var journalFileName = Path.GetFileName(journalPath);
        var redactedJournal = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(RedactForHandoff(state)));
        var files = new List<HandoffFileEntry>
        {
            new($"{HandoffProtocol.JournalDirectoryName}/{journalFileName}", redactedJournal.Length, Sha256(redactedJournal))
        };
        var payloads = new List<(string RelativePath, byte[] Content)>();
        var artifacts = new List<HandoffArtifactEntry>();
        foreach (var artifact in state.Artifacts ?? [])
        {
            var content = ReadArtifact(state, journalPath, artifact);
            var relativePath = $"{HandoffProtocol.JournalDirectoryName}/{journalFileName}.artifact-{artifact.Id.ToString("N")}";
            artifacts.Add(new(artifact.Name, artifact.Id, relativePath, content.Length, Sha256(content), artifact.Note));
            files.Add(new(relativePath, content.Length, Sha256(content)));
            payloads.Add((relativePath.Replace('/', Path.DirectorySeparatorChar), content));
        }
        var manifest = new HandoffManifest(HandoffProtocol.Version, run.Id, run.Goal, run.Lifecycle.ToString(),
            DateTimeOffset.UtcNow,
            state.FinalIntegration?.Ref,
            state.FinalIntegration?.Candidate,
            state.FinalIntegration is { } integration && state.FinalPublished ? integration.Candidate : null,
            criteria, outcomes, CollectBlockers(state, run, latest), DeriveResumeStep(state, run, latest),
            artifacts.ToArray(), files.ToArray(),
            ["client bearer tokens", "provider credential targets", "host file paths"]);
        return (manifest, redactedJournal, payloads.ToArray());
    }

    private static byte[] ReadArtifact(FixtureJournal.State state, string journalPath, Artifact artifact)
    {
        var source = journalPath + ".artifact-" + artifact.Id.ToString("N");
        if (!File.Exists(source))
            throw new IOException($"Artifact {artifact.Name} ({artifact.Id:D}) is missing on disk; the handoff would be incomplete.");
        var content = File.ReadAllBytes(source);
        if (Sha256(content) != artifact.Sha256)
            throw new IOException($"Artifact {artifact.Name} ({artifact.Id:D}) changed on disk; fix or remove it before export.");
        return content;
    }

    private static string Sha256(byte[] content) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content));

    /// <summary>
    /// Collects what still holds the run back: unpublished integration intents, tasks reopened by review,
    /// provider holds, and unresolved tool actions. A paused run is itself recorded as waiting.
    /// </summary>
    private static string[] CollectBlockers(FixtureJournal.State state, FixtureRun run, GoalVerdict? latest)
    {
        var blockers = new List<string>();
        if (state.FinalIntegration is { } integration && !state.FinalPublished)
            blockers.Add($"final integration {integration.Candidate} awaits publication to {integration.Ref}");
        foreach (var publication in (state.TaskPublications ?? []).Where(entry => !entry.Published))
            blockers.Add($"task {publication.Task} awaits publication of {publication.Intent.Candidate}");
        foreach (var task in latest?.ReopenedTasks ?? [])
            blockers.Add($"review reopened task {task}: {latest!.Reason}");
        foreach (var hold in state.ProviderHolds ?? [])
            blockers.Add($"provider target {hold.Key} is held: {hold.Value}");
        foreach (var action in (state.Actions ?? []).Where(FixtureJournal.UnresolvedToolAction).Take(5))
            blockers.Add($"action {action.Id:D} unresolved ({action.Operation})");
        if (run.Lifecycle == RunLifecycle.Paused) blockers.Add("the run is paused");
        return blockers.ToArray();
    }

    /// <summary>Names the single most useful next action for a host that adopts this handoff.</summary>
    private static string DeriveResumeStep(FixtureJournal.State state, FixtureRun run, GoalVerdict? latest)
    {
        if (state.FinalIntegration is { } integration && state.FinalPublished)
            return $"Run complete: integration {integration.Candidate} published to {integration.Ref}; no resume step.";
        if (state.FinalIntegration is { } pending)
            return $"Verify base {pending.Previous} then publish candidate {pending.Candidate} to {pending.Ref} using the recorded intent.";
        if (latest is { ReopenedTasks.Length: > 0 })
            return $"Resume reopened task(s) {string.Join(", ", latest.ReopenedTasks)} from their last durable checkpoints, then rerun their acceptance checks.";
        if (run.Lifecycle == RunLifecycle.Completed)
            return "The run completed without a recorded integration; no resume step.";
        if (run.Lifecycle == RunLifecycle.Paused)
            return $"Reopen this journal and resume the paused run at event {run.Events.Length} with /resume.";
        return $"Reopen this journal and continue task admission from event {run.Events.Length}.";
    }

    /// <summary>Lists uncommitted worker changes; when the worktree is gone, records the recovery reference.</summary>
    private static (string[] Changes, string? Note) ProbeUncommittedWork(string? baseCommit, string? worktree)
    {
        if (worktree == null) return ([], "worktree unknown; recover the task from its recorded base");
        if (!Directory.Exists(worktree)) return ([], $"worktree missing; recoverable reference: base commit {baseCommit}");
        try
        {
            // Porcelain lines are "XY <path>"; use the raw output — RequireSuccess would trim the
            // leading status column off the first line.
            var result = GitIntegration.RunAsync(worktree, "status", "--porcelain").Result;
            if (result.ExitCode != 0) throw new IOException(result.Error.Trim());
            var changes = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.Length > 3)
                .Select(line => line[3..].Trim())
                .ToArray();
            return (changes, null);
        }
        catch (Exception error)
        {
            return ([], $"worktree status unavailable: {error.Message}");
        }
    }

    /// <summary>
    /// Copies the journal state with secrets and host paths replaced before anything is written: bearer
    /// tokens, provider credential targets, and host-absolute directories become opaque placeholders.
    /// Manifest hashes are computed over the redacted copies, so verification stays consistent.
    /// </summary>
    private static FixtureJournal.State RedactForHandoff(FixtureJournal.State state)
    {
        var providers = (state.Providers ?? []).Select(provider => provider with
        {
            CredentialTarget = HandoffProtocol.RedactedCredentialTarget
        }).ToArray();
        var run = state.Run is { } current ? current with
        {
            Project = current.Project is { } project ? project with { Root = HandoffProtocol.RedactedHostPath } : null,
            RunProviders = current.RunProviders?.Select(provider => provider with
            {
                CredentialTarget = HandoffProtocol.RedactedCredentialTarget
            }).ToArray(),
        } : null;
        return state with
        {
            Run = run,
            Project = state.Project is { } selected ? selected with { Root = HandoffProtocol.RedactedHostPath } : null,
            Providers = providers,
            Attempts = (state.Attempts ?? []).Select(attempt => attempt with
            {
                ProjectRoot = attempt.ProjectRoot == null ? null : HandoffProtocol.RedactedHostPath
            }).ToArray(),
            WorkerCandidates = (state.WorkerCandidates ?? []).Select(candidate => candidate with
            {
                Worktree = HandoffProtocol.RedactedHostPath
            }).ToArray(),
            Clients = (state.Clients ?? []).Select(client => client with
            {
                TokenHash = HandoffProtocol.RedactedCredentialTarget
            }).ToArray(),
            AssistanceSessions = (state.AssistanceSessions ?? []).Select(session => session with
            {
                ArtifactDirectory = session.ArtifactDirectory == null ? null : HandoffProtocol.RedactedHostPath,
                TransferRoot = session.TransferRoot == null ? null : HandoffProtocol.RedactedHostPath
            }).ToArray(),
            BackgroundJobs = (state.BackgroundJobs ?? []).Select(job => job with
            {
                OutputPath = job.OutputPath == null ? null : HandoffProtocol.RedactedHostPath
            }).ToArray(),
        };
    }

    private static bool IsSafeRelativePath(string path) => !string.IsNullOrWhiteSpace(path) &&
        !Path.IsPathRooted(path) &&
        path is not [.., '/' or '\\'] &&
        path.Split('/', '\\').All(segment => segment is not ("" or "." or ".."));
}
