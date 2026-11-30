namespace Harness.Core;

/// <summary>
/// Portable run handoff schema (S05). The manifest travels inside a bundle directory with relative
/// paths only; every listed file carries its byte count and SHA-256 so a reader on another host can
/// verify it offline. Inspection is read-only and grants no execution authority over the exported run.
/// </summary>
public static class HandoffProtocol
{
    public const string Version = "Handoff/1";
    public const string ManifestFileName = "handoff.json";
    public const string JournalDirectoryName = "journal";
    public const string RedactedCredentialTarget = "[redacted-credential-target]";
    public const string RedactedHostPath = "[host-path]";
}

/// <summary>One journal artifact copied into the bundle, addressed by a bundle-relative path.</summary>
public sealed record HandoffArtifactEntry(string Name, Guid Id, string Path, long Bytes, string Sha256, string? Note = null);

/// <summary>Any file inside the bundle (the redacted journal snapshot and every artifact payload).</summary>
public sealed record HandoffFileEntry(string Path, long Bytes, string Sha256);

/// <summary>One plan acceptance criterion with the review evidence that cites it, when recorded.</summary>
public sealed record HandoffCriterion(string Acceptance, string? Verdict, string? EvidenceCommit, string[] EvidenceNotes);

/// <summary>What a worker produced for one task: candidate, integration state, and uncommitted work.</summary>
public sealed record HandoffWorkerOutcome(string Task, string? BaseCommit, string? CandidateCommit, bool Published,
    string[] ReviewableChanges, string? Note = null);

/// <summary>The versioned manifest written to the bundle root as handoff.json.</summary>
public sealed record HandoffManifest(string Protocol, Guid RunId, string Goal, string Lifecycle, DateTimeOffset ExportedAt,
    string? IntegrationRef, string? TestedCommit, string? IntegratedCommit,
    HandoffCriterion[] Criteria, HandoffWorkerOutcome[] WorkerOutcomes, string[] Blockers, string ResumeStep,
    HandoffArtifactEntry[] Artifacts, HandoffFileEntry[] Files, string[] Redactions);

/// <summary>What the offline reader reports for one inspected bundle.</summary>
public sealed record HandoffReport(Guid RunId, string Goal, string Lifecycle, string? IntegrationRef,
    string? TestedCommit, string? IntegratedCommit, HandoffCriterion[] Criteria,
    HandoffWorkerOutcome[] WorkerOutcomes, string[] Blockers, string ResumeStep,
    HandoffArtifactEntry[] Artifacts, bool HashesVerified, string[] Damage, DateTimeOffset ExportedAt);
