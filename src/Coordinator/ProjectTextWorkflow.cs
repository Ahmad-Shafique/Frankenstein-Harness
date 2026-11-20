using System.Text;
using Harness.Core;
using Harness.Infrastructure;

internal static class ProjectTextWorkflow
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static async Task<bool> RunAsync(ProjectContext project, Guid runId, ProjectTextEdit edit, string scratch,
        FixtureJournal journal, CancellationToken cancellationToken)
    {
        var path = edit.Path.Replace('\\', '/');
        var segments = path.Split('/');
        if (segments.Any(segment => string.IsNullOrEmpty(segment) || segment is "." or ".." ||
            segment.Equals(".git", StringComparison.OrdinalIgnoreCase) || segment.EndsWith('.') ||
            segment.EndsWith(' ') || segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new InvalidDataException("Expected a project-relative file path.");

        var gitPath = ":(literal)" + path;
        var entry = await CodingRun.Git(project.Root, "ls-tree", project.BaseCommit, "--", gitPath);
        if (!(entry.StartsWith("100644 blob ", StringComparison.Ordinal) ||
              entry.StartsWith("100755 blob ", StringComparison.Ordinal)))
            throw new InvalidDataException("Choose a regular tracked file at the selected commit.");

        var integrationRef = $"refs/heads/harness/run-{runId:N}";
        var checkpoint = journal.IntegrationCheckpoint();
        if (checkpoint.Intent != null)
            throw new InvalidOperationException("This edit already reached its integration checkpoint.");
        await journal.WaitUntilRunningAsync(cancellationToken);
        await CodingRun.Git(project.Root, "update-ref", integrationRef, project.BaseCommit, new string('0', project.BaseCommit.Length));
        Directory.CreateDirectory(scratch);
        var runner = new CodingRun(project.Root, scratch, integrationRef, 1);
        string? expected = null;
        var task = new CodingTask(new("edit", $"Edit {path}", [], "Verify the exact replacement in the candidate"),
            async tree =>
            {
                var target = ResolveFile(tree, segments);
                var bytes = await File.ReadAllBytesAsync(target, cancellationToken);
                string original;
                try { original = Utf8.GetString(bytes); }
                catch (DecoderFallbackException) { throw new InvalidDataException("Choose a UTF-8 text file."); }
                var index = original.IndexOf(edit.Before, StringComparison.Ordinal);
                if (index < 0 || original.IndexOf(edit.Before, index + 1, StringComparison.Ordinal) >= 0 ||
                    original.Contains('\0'))
                    throw new InvalidDataException("The selected text must occur exactly once in the UTF-8 source.");
                expected = original[..index] + edit.After + original[(index + edit.Before.Length)..];
                await File.WriteAllBytesAsync(target, Utf8.GetBytes(expected), cancellationToken);
            },
            async tree => expected != null &&
                (await File.ReadAllBytesAsync(ResolveFile(tree, segments), cancellationToken)).AsSpan()
                    .SequenceEqual(Utf8.GetBytes(expected)));

        return await runner.ExecuteAsync([task], message => journal.RecordCodingEvent(message),
            beforeFinalPublish: intent =>
            {
                journal.RecordIntegrationIntent(intent);
                return Task.CompletedTask;
            },
            afterFinalPublish: intent =>
            {
                journal.MarkIntegrationPublished(intent.Candidate);
                return Task.CompletedTask;
            },
            checkpoint: () => journal.WaitUntilRunningAsync(cancellationToken), journal: journal);
    }

    private static string ResolveFile(string tree, string[] segments)
    {
        var current = tree;
        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("The selected file traverses a link.");
        }
        return current;
    }
}
