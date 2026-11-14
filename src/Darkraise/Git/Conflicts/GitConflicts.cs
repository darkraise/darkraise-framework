using System.Globalization;
using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Status;

namespace Darkraise.Git.Conflicts;

public static class GitConflicts
{
    // The conflicted entries of git status, in its order. Which stages exist follows from the two sides' codes:
    // AA has no base, DU and UA no ours, UD and AU no theirs, DD only a base.
    public static async Task<IReadOnlyList<ConflictFile>> ListAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var status = await GitStatus
            .ReadAsync(runner, layout, new StatusOptions { IncludeUntracked = false }, cancellationToken)
            .ConfigureAwait(false);
        var files = new List<ConflictFile>();
        foreach (var entry in status.Entries)
        {
            if (!entry.IsConflicted)
                continue;
            var ours = entry.Index & ~FileState.Unmerged;
            var theirs = entry.WorkTree & ~FileState.Unmerged;
            files.Add(
                new ConflictFile(
                    entry.Path,
                    HasBase: ours != FileState.Added && theirs != FileState.Added,
                    HasOurs: ours == FileState.Added || (ours == FileState.None && theirs != FileState.Added),
                    HasTheirs: theirs == FileState.Added || (theirs == FileState.None && ours != FileState.Added)
                )
            );
        }
        return files;
    }

    // The raw blob of each index stage. Throws InvalidOperationException when the path is not conflicted.
    public static async Task<ConflictStages> ReadStagesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrEmpty(path);

        var stages = await ReadIndexStagesAsync(runner, layout, path, cancellationToken).ConfigureAwait(false);
        if (stages.Count == 0)
            throw new InvalidOperationException($"'{path}' is not conflicted.");
        return await ReadBlobsAsync(runner, layout, stages, cancellationToken).ConfigureAwait(false);
    }

    // Regions come from `git merge-file --diff3` over the three stages, so the user's merge.conflictStyle and any
    // edits to the conflicted file do not matter. A missing stage gives one whole-file conflict. The line ending is
    // the one the conflicted work-tree file uses (git wrote it through core.autocrlf and eol attributes), else the
    // stages'. Throws BinaryConflictException for binary content and for a symbolic link, whose blob is its target
    // path rather than text to merge.
    public static async Task<ConflictDocument> BuildDocumentAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrEmpty(path);

        var index = await ReadIndexStagesAsync(runner, layout, path, cancellationToken).ConfigureAwait(false);
        if (index.Count == 0)
            throw new InvalidOperationException($"'{path}' is not conflicted.");
        if (index.Values.Any(stage => stage.Mode == SymbolicLinkMode))
        {
            throw new BinaryConflictException(
                path,
                $"'{path}' is a symbolic link, so its conflict cannot be shown as text; take one side instead."
            );
        }

        var stages = await ReadBlobsAsync(runner, layout, index, cancellationToken).ConfigureAwait(false);
        if (ConflictDocumentBuilder.IsBinary(stages))
            throw new BinaryConflictException(path);

        var regions = stages is { Base: not null, Ours: not null, Theirs: not null }
            ? await MergeAsync(runner, layout, path, stages, cancellationToken).ConfigureAwait(false)
            : ConflictDocumentBuilder.WholeFile(stages);
        var sample =
            await ReadWorkTreeFileAsync(layout, path, cancellationToken).ConfigureAwait(false)
            ?? [.. stages.Ours ?? [], .. stages.Theirs ?? [], .. stages.Base ?? []];
        return new ConflictDocument(path, regions, ConflictDocumentBuilder.DetectLineEnding(sample));
    }

    // Writes the resolved content to the work tree as given (the host joins lines with the document's LineEnding)
    // and stages it, which ends the conflict for that path.
    public static async Task<GitOperationResult> ResolveAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        byte[] content,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(content);
        var workTree = layout.WorkTree ?? throw new InvalidOperationException("A bare repository has no work tree.");

        // Only an exact conflicted index path is written. Index paths are relative and never contain "..", so this
        // also keeps a rooted or escaping path from overwriting a file outside the work tree.
        var stages = await ReadIndexStagesAsync(runner, layout, path, cancellationToken).ConfigureAwait(false);
        if (stages.Count == 0)
            throw new InvalidOperationException($"'{path}' is not conflicted.");

        var file = Path.Combine(workTree, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        // git leaves a conflicted symbolic link in place, and a write would follow it to its target: another tracked
        // file, or a file outside the work tree. The resolution replaces the link itself.
        if (new FileInfo(file).LinkTarget is not null)
            File.Delete(file);
        await File.WriteAllBytesAsync(file, content, cancellationToken).ConfigureAwait(false);
        return await RunWithPathAsync(runner, layout, ["add"], path, cancellationToken).ConfigureAwait(false);
    }

    // Keeps one side's version: checkout --ours/--theirs, then add. When that side deleted the file, the
    // resolution is the deletion (git rm), since git has no version to check out.
    public static async Task<GitOperationResult> TakeSideAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        bool ours,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrEmpty(path);

        var stages = await ReadIndexStagesAsync(runner, layout, path, cancellationToken).ConfigureAwait(false);
        if (stages.Count == 0)
            throw new InvalidOperationException($"'{path}' is not conflicted.");
        if (!stages.ContainsKey(ours ? 2 : 3))
            return await RunWithPathAsync(runner, layout, ["rm", "-q"], path, cancellationToken).ConfigureAwait(false);

        var checkout = await RunWithPathAsync(runner, layout, ["checkout", ours ? "--ours" : "--theirs"], path, cancellationToken)
            .ConfigureAwait(false);
        if (!checkout.Success)
            return checkout;
        return await RunWithPathAsync(runner, layout, ["add"], path, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<GitOperationResult> RunWithPathAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string[] command,
        string path,
        CancellationToken cancellationToken
    )
    {
        var (pathspec, input) = PathspecArguments.Build([path]);
        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, [.. command, .. pathspec]) { IsRead = false, StandardInput = input },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }

    private const string SymbolicLinkMode = "120000";

    private readonly record struct IndexStage(string Mode, string Sha);

    // ls-files -u prints "<mode> <sha> <stage>\t<path>" per stage; a literal pathspec still matches files below a
    // directory of that name, so only the exact path counts.
    private static async Task<Dictionary<int, IndexStage>> ReadIndexStagesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        CancellationToken cancellationToken
    )
    {
        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["ls-files", "-u", "-z", "--", ":(literal)" + path]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!run.Success)
            throw new GitCommandException(run);

        var stages = new Dictionary<int, IndexStage>();
        foreach (var record in Encoding.UTF8.GetString(run.StandardOutput).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = record.IndexOf('\t');
            if (tab < 0 || record[(tab + 1)..] != path)
                continue;
            var fields = record[..tab].Split(' ');
            if (fields.Length == 3 && int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var stage))
                stages[stage] = new IndexStage(fields[0], fields[1]);
        }
        return stages;
    }

    private static async Task<ConflictStages> ReadBlobsAsync(
        GitRunner runner,
        RepositoryLayout layout,
        Dictionary<int, IndexStage> stages,
        CancellationToken cancellationToken
    ) =>
        new(
            await ReadStageAsync(runner, layout, stages, 1, cancellationToken).ConfigureAwait(false),
            await ReadStageAsync(runner, layout, stages, 2, cancellationToken).ConfigureAwait(false),
            await ReadStageAsync(runner, layout, stages, 3, cancellationToken).ConfigureAwait(false)
        );

    private static async Task<byte[]?> ReadStageAsync(
        GitRunner runner,
        RepositoryLayout layout,
        Dictionary<int, IndexStage> stages,
        int stage,
        CancellationToken cancellationToken
    )
    {
        if (!stages.TryGetValue(stage, out var entry))
            return null;
        var run = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, ["cat-file", "blob", entry.Sha]), cancellationToken)
            .ConfigureAwait(false);
        return run.Success ? run.StandardOutput : throw new GitCommandException(run);
    }

    // git merge-file needs files; they go to a private temporary directory that is removed afterwards.
    private static async Task<IReadOnlyList<ConflictRegion>> MergeAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        ConflictStages stages,
        CancellationToken cancellationToken
    )
    {
        var directory = Directory.CreateTempSubdirectory("darkraise-merge-").FullName;
        try
        {
            var ours = Path.Combine(directory, "ours");
            var @base = Path.Combine(directory, "base");
            var theirs = Path.Combine(directory, "theirs");
            await File.WriteAllBytesAsync(ours, stages.Ours!, cancellationToken).ConfigureAwait(false);
            await File.WriteAllBytesAsync(@base, stages.Base!, cancellationToken).ConfigureAwait(false);
            await File.WriteAllBytesAsync(theirs, stages.Theirs!, cancellationToken).ConfigureAwait(false);

            var markerSize = ConflictDocumentBuilder.MarkerSize(stages);
            string[] arguments =
            [
                "merge-file",
                "-p",
                "--diff3",
                "--marker-size=" + markerSize.ToString(CultureInfo.InvariantCulture),
                "-L",
                ConflictDocumentBuilder.OursLabel,
                "-L",
                ConflictDocumentBuilder.BaseLabel,
                "-L",
                ConflictDocumentBuilder.TheirsLabel,
                "--end-of-options",
                ours,
                @base,
                theirs,
            ];
            var run = await runner
                .RunAsync(new GitInvocation(layout.CommandDirectory, arguments), cancellationToken)
                .ConfigureAwait(false);
            // The exit code counts conflicts (0 when clean); a negative result, such as refusing binary content
            // that LooksBinary let through (UTF-16 text), comes back as 255.
            if (run.ExitCode is < 0 or > 127)
            {
                throw run.StandardError.Contains("Cannot merge binary files", StringComparison.Ordinal)
                    ? new BinaryConflictException(path)
                    : new GitCommandException(run);
            }
            return ConflictDocumentBuilder.ParseMerged(TextDecoding.Decode(run.StandardOutput), markerSize);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A scanner or indexer holding a file open must not turn a finished merge into a failure; the
                // directory is in the temp folder and holds only copies of index blobs.
            }
        }
    }

    private static async Task<byte[]?> ReadWorkTreeFileAsync(
        RepositoryLayout layout,
        string path,
        CancellationToken cancellationToken
    )
    {
        if (layout.WorkTree is null)
            return null;
        // Never through a symbolic link (its target could be a device or a huge file), and not a directory that
        // replaced the file: both fall back to the stages.
        var file = new FileInfo(Path.Combine(layout.WorkTree, path));
        if (!file.Exists || file.LinkTarget is not null)
            return null;
        try
        {
            return await File.ReadAllBytesAsync(file.FullName, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
