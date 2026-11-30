using System.Text;
using Harness.Core;
using Harness.Infrastructure;

internal static class GitChangesContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        directory = Path.GetFullPath(Path.Combine(directory, Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(directory);
        var repo = Path.Combine(directory, "repo");
        Directory.CreateDirectory(repo);
        // "aaa/format.txt" sorts first so its staged edit survives diff truncation in the assertions.
        Write(repo, "aaa/format.txt", "header\n");
        Write(repo, "notes/keep.txt", "kept\n");
        Write(repo, "notes/big.txt", new string('O', 30_000));
        Git(repo, "init");
        Git(repo, "add", ".");
        Git(repo, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid", "commit", "-m", "base");
        var baseCommit = Git(repo, "rev-parse", "HEAD").RequireSuccess();
        var worktreeA = Path.Combine(directory, "changes-a");
        var worktreeB = Path.Combine(directory, "changes-b");
        Git(repo, "worktree", "add", "-b", "changes-a", worktreeA).RequireSuccess();
        Git(repo, "worktree", "add", "-b", "changes-b", worktreeB).RequireSuccess();

        // A clean worktree reports zero changes before any edit is made.
        var clean = WorktreeChanges.Query(worktreeB);
        check(clean.Entries.Length == 0 && clean.UnifiedDiff.Length == 0 && !clean.DiffTruncated &&
            clean.Scope.Branch == "changes-b" && clean.Scope.HeadCommit == baseCommit &&
            Path.GetFullPath(clean.Scope.Root) == Path.GetFullPath(worktreeB),
            "a clean worktree reports its identity with an empty bounded diff");

        // Worktree A receives distinct staged, unstaged, untracked, binary, and oversized edits.
        Write(worktreeA, "aaa/format.txt", "header edited\n");
        Git(worktreeA, "add", "aaa/format.txt");
        Write(worktreeA, "notes/keep.txt", "kept\nalso amended unstaged\n");
        Write(worktreeA, "drafts/new.txt", "untracked draft\n");
        File.WriteAllBytes(Path.Combine(worktreeA, "blob.bin"), [0x01, 0x00, 0x02, 0x00]);
        Git(worktreeA, "add", "blob.bin");
        Write(worktreeA, "notes/big.txt", new string('N', 70_000));
        Write(worktreeB, "notes/keep.txt", "kept\nworktree B note\n");

        var reportA = WorktreeChanges.Query(worktreeA);
        check(reportA.Scope.Branch == "changes-a" && reportA.Scope.HeadCommit == baseCommit &&
            reportA.Scope.ComparisonLabel == GitChangesScope.WholeWorktreeLabel,
            "each query names its own worktree, branch, base commit, and labelled whole-worktree comparison");
        check(Entry(reportA, "aaa/format.txt", "staged") is { } staged && staged.IndexStatus == "M" &&
            Entry(reportA, "notes/keep.txt", "unstaged") is { } unstaged && unstaged.WorkingTreeStatus == "M" &&
            Entry(reportA, "drafts/new.txt", "untracked") is { } untracked && untracked.IndexStatus == "?" &&
            Entry(reportA, "blob.bin", "staged") is { } binary && binary.Binary,
            "staged, unstaged, untracked, and binary content are classified per path");
        check(reportA.DiffTruncated && reportA.Notes.Any(note => note.Contains("abbreviated", StringComparison.Ordinal)) &&
            Encoding.UTF8.GetByteCount(reportA.UnifiedDiff) <= GitChangesLimits.MaxDiffBytes &&
            reportA.UnifiedDiff.Contains("header edited", StringComparison.Ordinal),
            "an oversized diff is abbreviated with an explicit note and still shows the early edits");
        check(reportA.Notes.Any(note => note.Contains("untracked", StringComparison.Ordinal)),
            "the report explains that untracked paths sit outside the diff");

        var reportB = WorktreeChanges.Query(worktreeB);
        check(Entry(reportB, "notes/keep.txt", "unstaged") is { } bEdit &&
            !reportB.Entries.Any(entry => entry.Path == "aaa/format.txt" || entry.Path == "drafts/new.txt" ||
                entry.Path == "blob.bin") && !reportB.DiffTruncated,
            "reopening the other worktree shows its own edit and none of the first worktree's changes");

        // A missing checkout and a plain directory are refused without crashing.
        try
        {
            WorktreeChanges.Query(Path.Combine(directory, "absent"));
            throw new Exception("Expected the absent checkout to be refused.");
        }
        catch (InvalidDataException error)
        {
            check(error.Message.Contains("does not exist", StringComparison.Ordinal),
                "an absent checkout is refused with a usable message");
        }
        var plain = Path.Combine(directory, "plain");
        Directory.CreateDirectory(plain);
        try
        {
            WorktreeChanges.Query(plain);
            throw new Exception("Expected the non-Git directory to be refused.");
        }
        catch (InvalidDataException error)
        {
            check(error.Message.Contains("not a Git checkout root", StringComparison.Ordinal),
                "a directory without its own Git checkout is refused");
        }

        // Inspection is read-only: refs, index bytes, listing output, and worktree files all match.
        var before = Fingerprint(worktreeA);
        WorktreeChanges.Query(worktreeA);
        var after = Fingerprint(worktreeA);
        check(after.Count == before.Count && before.All(pair => after.TryGetValue(pair.Key, out var value) && value == pair.Value),
            "inspection leaves refs, index bytes, the listing, and worktree files unchanged");

        // The command surface resolves the selected project and names unsupported scopes.
        var reader = new FixtureJournal(Path.Combine(directory, "reader-state"));
        var withoutProject = reader.Execute(new(Guid.NewGuid(), "/changes"));
        check(withoutProject.Message.Contains("Select a Git project", StringComparison.Ordinal),
            "changes inspection without a selected project explains what is needed");
        var unsupported = reader.Execute(new(Guid.NewGuid(), "/changes task:export"));
        check(unsupported.Message.Contains("unsupported", StringComparison.OrdinalIgnoreCase) &&
            unsupported.Message.Contains("desktop integration", StringComparison.Ordinal),
            "task scopes are named unsupported rather than silently ignored");
        var selection = reader.Execute(new(Guid.NewGuid(), "", SelectProject: new ProjectSelection(worktreeA, baseCommit)),
            resolvedProject: new ProjectContext(worktreeA, baseCommit, HasLocalEdits: true));
        check(selection.Message == "Project selected.", "the fixture selects the worktree as a project");
        var selected = reader.Execute(new(Guid.NewGuid(), "/changes"));
        check(selected.Changes != null && selected.Changes.Scope.Branch == "changes-a" &&
            selected.Message.Contains("whole worktree vs HEAD", StringComparison.Ordinal) &&
            selected.Message.Contains("abbreviated", StringComparison.Ordinal),
            "the selected project's worktree is inspected through the command surface");
        var gonePath = Path.Combine(directory, "gone");
        var goneSelection = reader.Execute(new(Guid.NewGuid(), "", SelectProject: new ProjectSelection(gonePath, baseCommit)),
            resolvedProject: new ProjectContext(gonePath, baseCommit, HasLocalEdits: false));
        check(goneSelection.Message == "Project selected.", "the fixture selects the missing checkout");
        var missing = reader.Execute(new(Guid.NewGuid(), "/changes"));
        check(missing.Message.Contains("Changes inspection failed", StringComparison.Ordinal) &&
            missing.Message.Contains("does not exist", StringComparison.Ordinal),
            "a missing checkout is reported as a command failure");
    }

    private static GitChangesEntry? Entry(GitChangesReport report, string path, string staging) =>
        report.Entries.FirstOrDefault(entry => entry.Path == path && entry.Staging == staging);

    private static void Write(string root, string relativePath, string content)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static GitResult Git(string directory, params string[] arguments) =>
        GitIntegration.RunAsync(directory, arguments).Result;

    private static Dictionary<string, string> Fingerprint(string worktree)
    {
        // A linked worktree has a .git file pointing at its real git directory.
        var gitLink = Path.Combine(worktree, ".git");
        string gitDirectory;
        if (File.Exists(gitLink))
        {
            var link = File.ReadAllLines(gitLink)[0];
            var target = link["gitdir:".Length..].Trim();
            gitDirectory = Path.IsPathRooted(target) ? target : Path.GetFullPath(Path.Combine(worktree, target));
        }
        else gitDirectory = gitLink;
        var fingerprint = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in new[] { "HEAD", "index" })
        {
            var path = Path.Combine(gitDirectory, file);
            fingerprint[file] = File.Exists(path)
                ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)))
                : "absent";
        }
        fingerprint["listing"] = Git(worktree, "ls-files", "-s").RequireSuccess();
        foreach (var file in Directory.EnumerateFiles(worktree, "*", SearchOption.AllDirectories))
            fingerprint[file] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
        return fingerprint;
    }
}
