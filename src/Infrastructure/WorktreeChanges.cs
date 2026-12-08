using System.Text;
using Harness.Core;

namespace Harness.Infrastructure;

/// <summary>
/// Read-only Git change inspection (S13): resolves one checkout, classifies its staged, unstaged and
/// untracked paths, and produces one bounded unified diff of the whole worktree against HEAD. Every
/// git invocation runs under --no-optional-locks so inspection cannot refresh the index, update refs,
/// or write anything. Missing or non-Git paths throw InvalidDataException naming the checkout.
/// </summary>
public static class WorktreeChanges
{
    public static GitChangesReport Query(string checkoutPath) =>
        QueryAsync(checkoutPath).GetAwaiter().GetResult();

    public static async Task<GitChangesReport> QueryAsync(string checkoutPath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(checkoutPath))
            throw new InvalidDataException($"The path {Path.GetFullPath(checkoutPath)} does not exist.");
        string root;
        try
        {
            root = (await GitAsync(checkoutPath, cancellationToken, "rev-parse", "--show-toplevel")).RequireSuccess();
        }
        catch (IOException error)
        {
            throw new InvalidDataException($"{Path.GetFullPath(checkoutPath)} is not a Git checkout root or usable Git checkout: {error.Message}");
        }
        if (!string.Equals(Path.GetFullPath(root), Path.GetFullPath(checkoutPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{Path.GetFullPath(checkoutPath)} is not a Git checkout root (git resolved {root}).");
        var head = (await GitAsync(root, cancellationToken, "rev-parse", "HEAD")).RequireSuccess();
        var branch = (await GitAsync(root, cancellationToken, "rev-parse", "--abbrev-ref", "HEAD")).RequireSuccess();
        var branchLabel = branch == "HEAD" ? $"HEAD detached at {head[..Math.Min(12, head.Length)]}" : branch;
        var scope = new GitChangesScope(root, branchLabel, head);

        var statusResult = await GitAsync(root, cancellationToken, "status", "--porcelain=v1", "--untracked-files=all");
        if (statusResult.ExitCode != 0) throw new IOException(statusResult.Error.Trim());
        var status = statusResult.Output;
        var entries = new List<GitChangesEntry>();
        var notes = new List<string>();
        var entriesTruncated = false;
        foreach (var line in status.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (entries.Count >= GitChangesLimits.MaxEntries)
            {
                entriesTruncated = true;
                notes.Add($"entry list truncated at {GitChangesLimits.MaxEntries} paths");
                break;
            }
            if (line.Length < 4) continue;
            var (indexStatus, workingTreeStatus) = (line[0].ToString(), line[1].ToString());
            var rawPath = line[3..].Trim();
            if (indexStatus == "?" && workingTreeStatus == "?")
            {
                entries.Add(new GitChangesEntry(rawPath, "untracked", indexStatus, workingTreeStatus));
                continue;
            }
            var (path, oldPath) = SplitRename(rawPath);
            if (indexStatus != " ")
                entries.Add(new GitChangesEntry(path, "staged", indexStatus, workingTreeStatus, OldPath: oldPath));
            if (workingTreeStatus != " ")
                entries.Add(new GitChangesEntry(path, "unstaged", indexStatus, workingTreeStatus, OldPath: oldPath));
        }
        if (entries.Any(entry => entry.Staging == "untracked"))
            notes.Add("untracked paths are listed but not part of the diff");

        var binaryPaths = await ReadBinaryPathsAsync(root, cancellationToken);
        entries = entries.Select(entry => entry with { Binary = binaryPaths.Contains(entry.Path) }).ToList();

        var diff = (await GitAsync(root, cancellationToken, "diff", "HEAD", "--unified=3")).RequireSuccess();
        var bytes = Encoding.UTF8.GetByteCount(diff);
        var diffTruncated = false;
        if (bytes > GitChangesLimits.MaxDiffBytes)
        {
            diff = TruncateToByteLimit(diff);
            diffTruncated = true;
            notes.Add($"diff abbreviated at {GitChangesLimits.MaxDiffBytes} bytes; open the worktree for the full patch");
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new GitChangesReport(scope, entries.ToArray(), diff, diffTruncated, entriesTruncated, notes.ToArray());
    }

    private static Task<GitResult> GitAsync(string directory, CancellationToken cancellationToken, params string[] arguments) =>
        GitIntegration.RunAsync(directory, cancellationToken, ["--no-optional-locks", .. arguments]);

    /// <summary>Splits a porcelain rename "old -> new" into its two paths.</summary>
    private static (string Path, string? OldPath) SplitRename(string rawPath)
    {
        var separator = rawPath.IndexOf(" -> ", StringComparison.Ordinal);
        return separator < 0 ? (rawPath, null) : (rawPath[(separator + 4)..], rawPath[..separator]);
    }

    /// <summary>Numstat reports "-" for binary content; collect those paths.</summary>
    private static async Task<HashSet<string>> ReadBinaryPathsAsync(string root, CancellationToken cancellationToken)
    {
        var numstat = (await GitAsync(root, cancellationToken, "diff", "HEAD", "--numstat")).RequireSuccess();
        var binary = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in numstat.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var columns = line.Split('\t');
            if (columns.Length >= 3 && columns[0] == "-" && columns[1] == "-")
                binary.Add(columns[^1].Split(" => ")[^1].Trim('{', '}'));
        }
        return binary;
    }

    /// <summary>Cuts the diff under the byte limit without splitting a UTF-8 sequence.</summary>
    private static string TruncateToByteLimit(string diff)
    {
        var limit = GitChangesLimits.MaxDiffBytes;
        var characters = diff.Length;
        while (Encoding.UTF8.GetByteCount(diff[..characters]) > limit) characters--;
        return diff[..characters];
    }
}
