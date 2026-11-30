namespace Harness.Core;

/// <summary>
/// Read-only Git change inspection schema (S13). One query describes one checkout's identity, its
/// changed paths with staging classification, and one bounded unified diff. The patch compares the
/// whole worktree against HEAD and says so; untracked paths are listed but not part of the diff.
/// Results are bounded: entries beyond <see cref="GitChangesLimits.MaxEntries"/> and diffs beyond
/// <see cref="GitChangesLimits.MaxDiffBytes"/> are truncated with an explicit note.
/// </summary>
public static class GitChangesLimits
{
    public const int MaxEntries = 200;
    public const int MaxDiffBytes = 64 * 1024;
}

/// <summary>Identity of the inspected checkout and the labelled comparison scope.</summary>
public sealed record GitChangesScope(string Root, string Branch, string HeadCommit,
    string ComparisonLabel = GitChangesScope.WholeWorktreeLabel)
{
    public const string WholeWorktreeLabel = "whole worktree vs HEAD";
}

/// <summary>One changed path. <paramref name="IndexStatus"/> and <paramref name="WorkingTreeStatus"/>
/// carry the raw porcelain letters ("M", "A", "D", "R", "C", " ", "?"); <paramref name="Staging"/>
/// classifies the change as staged, unstaged, or untracked. Binary content and truncated patches are
/// identified instead of being silently included.</summary>
public sealed record GitChangesEntry(string Path, string Staging, string IndexStatus, string WorkingTreeStatus,
    bool Binary = false, string? OldPath = null);

/// <summary>The bounded result of one inspection. <paramref name="DiffTruncated"/> marks an
/// abbreviated patch; <paramref name="EntriesTruncated"/> marks a path list over the cap; a clean
/// tree reports zero entries and an empty diff.</summary>
public sealed record GitChangesReport(GitChangesScope Scope, GitChangesEntry[] Entries, string UnifiedDiff,
    bool DiffTruncated, bool EntriesTruncated, string[] Notes);
