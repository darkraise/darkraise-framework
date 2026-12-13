using System.Globalization;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Git.Diff;

// Commit and range diffs use the diff-tree plumbing command, which ignores the user's diff.* settings
// (noprefix, external drivers, textconv, submodule=log) that would change the patch format.
// Patches are parsed as git writes them. A single-file read stops git once the file passes MaxLines or MaxBytes; a
// commit or range read runs to the end but keeps no file's text past those limits.
public static class GitDiff
{
    // Receives each patch run's result. Set only by tests; AsyncLocal, so tests running in parallel never share it.
    internal static readonly AsyncLocal<Action<GitRunResult>?> PatchRunForTest = new();

    public static async Task<FileDiff?> ReadCommitFileAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CommitInfo commit,
        string path,
        DiffOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);

        // Rename detection needs both sides inside the pathspec, so find the change (and its old path) first.
        var changes = await RunAsync(
                runner,
                layout,
                ["diff-tree", "-r", "-z", "--name-status", "-M", .. CommitRange(commit)],
                cancellationToken
            )
            .ConfigureAwait(false);
        var change = FindChange(changes, path, matchRenameSource: true);
        if (change is null)
            return null;

        var (files, stopped) = await ReadPatchAsync(
                runner,
                layout,
                [.. PatchArguments(options), .. CommitRange(commit), .. Literal(change)],
                options,
                singleFile: true,
                differIsSuccess: false,
                cancellationToken
            )
            .ConfigureAwait(false);
        if (stopped)
            return TruncatedDiff(change, files);
        foreach (var diff in files)
        {
            if ((diff.NewPath ?? diff.OldPath) == change.Path)
                return diff;
        }

        // With IgnoreWhitespace, diff-tree prints nothing at all for a whitespace-only change.
        return HunklessDiff(change);
    }

    public static async Task<IReadOnlyList<FileDiff>> ReadCommitAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CommitInfo commit,
        DiffOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(options);

        var (files, _) = await ReadPatchAsync(
                runner,
                layout,
                [.. PatchArguments(options), .. CommitRange(commit)],
                options,
                singleFile: false,
                differIsSuccess: false,
                cancellationToken
            )
            .ConfigureAwait(false);
        return files;
    }

    public static async Task<IReadOnlyList<FileDiff>> ReadRangeAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string fromRevision,
        string toRevision,
        DiffOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(fromRevision);
        ArgumentNullException.ThrowIfNull(toRevision);
        ArgumentNullException.ThrowIfNull(options);

        var (files, _) = await ReadPatchAsync(
                runner,
                layout,
                [.. PatchArguments(options), "--end-of-options", fromRevision, toRevision, "--"],
                options,
                singleFile: false,
                differIsSuccess: false,
                cancellationToken
            )
            .ConfigureAwait(false);
        return files;
    }

    // One page of a commit's patch. Name in changes the files not returned yet, from GitCommitDetails, and read pages until
    // Complete; null reads the whole commit up to the budget. Every page holds a file or is complete. A change git prints
    // nothing for (whitespace only, with IgnoreWhitespace) is in no page.
    public static Task<DiffPage> ReadCommitPageAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CommitInfo commit,
        DiffOptions options,
        DiffPageBudget budget,
        IReadOnlyList<FileChange>? changes,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(budget);

        return ReadPageAsync(runner, layout, CommitRange(commit), options, budget, changes, cancellationToken);
    }

    // ReadCommitPageAsync between two revisions.
    public static Task<DiffPage> ReadRangePageAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string fromRevision,
        string toRevision,
        DiffOptions options,
        DiffPageBudget budget,
        IReadOnlyList<FileChange>? changes,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(fromRevision);
        ArgumentNullException.ThrowIfNull(toRevision);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(budget);

        string[] range = ["--end-of-options", fromRevision, toRevision];
        return ReadPageAsync(runner, layout, range, options, budget, changes, cancellationToken);
    }

    private static async Task<DiffPage> ReadPageAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> range,
        DiffOptions options,
        DiffPageBudget budget,
        IReadOnlyList<FileChange>? changes,
        CancellationToken cancellationToken
    )
    {
        string[] patch = PatchArguments(options);
        var (runs, allPlanned) = changes is null
            ? ([new DiffRun(false, [], [])], true)
            : DiffPageRuns.Plan(changes, [.. patch, "--no-renames", .. range]);
        var tally = new DiffPageTally(budget);
        var files = new List<FileDiff>();
        string? stop = null;
        try
        {
            var stopped = false;
            foreach (var run in runs)
            {
                var reader = new UnifiedDiffReader(options, tally, TextDecoding.DefaultFallbackCodePage);
                string[] renames = run.NoRenames ? ["--no-renames"] : [];
                var result = await runner
                    .RunStreamingAsync(
                        new GitInvocation(layout.CommandDirectory, [.. patch, .. renames, .. range, "--", .. run.Pathspecs]),
                        chunk => reader.Write(chunk.Span),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                PatchRunForTest.Value?.Invoke(result);
                if (!result.Success)
                    throw new GitCommandException(result);
                files.AddRange(reader.Complete());
                stopped = reader.PageStopped;
                if (stopped)
                    break;
            }
            var complete = !stopped && allPlanned;
            stop = complete ? "complete" : "budget";
            return new DiffPage(files, complete);
        }
        catch (OperationCanceledException)
        {
            stop = "cancelled";
            files.Clear();
            throw;
        }
        finally
        {
            // A failed run returns no page, and its own completion reports the failure.
            if (stop is not null)
                GitTrace.Information(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"diff page: requested {(changes is null ? "all" : changes.Count)} files, returned {files.Count}, kept {tally.KeptLines} lines and {tally.KeptBytes} bytes, stop {stop}"
                    )
                );
        }
    }

    // Unstaged: index against work tree (diff-files). Staged: HEAD, or the empty tree on an unborn branch, against
    // the index (diff-index --cached), with rename detection. Both are plumbing, so the user's diff.* settings do not
    // change the patch. Null for a path without changes and for a conflicted path.
    public static async Task<FileDiff?> ReadWorkTreeAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        bool staged,
        DiffOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);

        var found = await FindWorkTreeChangeAsync(runner, layout, path, staged, options, cancellationToken).ConfigureAwait(false);
        if (found is not var (change, patch))
            return null;

        var (files, stopped) = await ReadPatchAsync(
                runner,
                layout,
                patch,
                options,
                singleFile: true,
                differIsSuccess: false,
                cancellationToken
            )
            .ConfigureAwait(false);
        if (stopped)
            return TruncatedDiff(change, files);
        foreach (var diff in files)
        {
            if ((diff.NewPath ?? diff.OldPath) == change.Path)
                return diff;
        }

        // -w prints nothing for a whitespace-only change; without -w an empty patch means the file only looked
        // modified because its stat data changed. With -w the two cannot be told apart, so a stat-only change also
        // reads as a hunk-less entry; git status (which refreshes the stat data) does not list such a file.
        return options.IgnoreWhitespace ? HunklessDiff(change) : null;
    }

    // The change ReadWorkTreeAsync and WriteWorkTreePatchAsync show for a path, with the command that prints its patch. Null
    // for a path without changes and for a conflicted path, whose stages the conflict resolver reads instead.
    private static async Task<(FileChange Change, string[] PatchArguments)?> FindWorkTreeChangeAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        bool staged,
        DiffOptions options,
        CancellationToken cancellationToken
    )
    {
        string[] command = staged ? ["diff-index", "--cached", "--ita-invisible-in-index", "-M"] : ["diff-files"];
        string[] baseTree = staged ? [await StagedBaseAsync(runner, layout, cancellationToken).ConfigureAwait(false)] : [];
        var changes = await RunAsync(
                runner,
                layout,
                [.. command, "-r", "-z", "--name-status", .. baseTree, "--"],
                cancellationToken
            )
            .ConfigureAwait(false);
        var change = FindChange(changes, path);
        if (change is null || change.Kind == ChangeKind.Unmerged)
            return null;
        return (change, [.. command, .. WorkTreePatchArguments(options), .. baseTree, .. Literal(change)]);
    }

    // Writes one file's patch exactly as git prints it, with no size limit. options gives the context and whitespace
    // arguments; its limits do not apply. The destination stays open, and holds a partial patch after a failure or a cancel.
    public static async Task WriteCommitFilePatchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CommitInfo commit,
        FileChange change,
        DiffOptions options,
        Stream destination,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(destination);

        await WritePatchAsync(
                runner,
                layout,
                [.. PatchArguments(options), .. CommitRange(commit), .. Literal(change)],
                destination,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    // WriteCommitFilePatchAsync for the change ReadWorkTreeAsync reads. False, writing nothing, where that returns null.
    public static async Task<bool> WriteWorkTreePatchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        bool staged,
        DiffOptions options,
        Stream destination,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(destination);

        var found = await FindWorkTreeChangeAsync(runner, layout, path, staged, options, cancellationToken).ConfigureAwait(false);
        if (found is not var (_, patch))
            return false;
        var written = await WritePatchAsync(runner, layout, patch, destination, cancellationToken).ConfigureAwait(false);
        return written > 0 || options.IgnoreWhitespace;
    }

    private static async Task<long> WritePatchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        Stream destination,
        CancellationToken cancellationToken
    )
    {
        var result = await runner
            .RunStreamingAsync(
                new GitInvocation(layout.CommandDirectory, arguments),
                chunk =>
                {
                    destination.Write(chunk.Span);
                    return true;
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return result.StandardOutputBytesRead;
    }

    // An untracked file as an all-added diff. diff --no-index is porcelain, so the prefixes, external drivers and
    // textconv are pinned explicitly; it exits 1 when the files differ.
    public static async Task<FileDiff?> ReadUntrackedAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        DiffOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);

        var workTree = layout.WorkTree ?? throw new InvalidOperationException("A bare repository has no untracked files.");
        var root = Path.GetFullPath(workTree);
        if (!Path.EndsInDirectorySeparator(root))
            root += Path.DirectorySeparatorChar;
        // Path.Combine takes an absolute path as is, and ".." can climb out, so a caller's path could name any file.
        var fullPath = Path.GetFullPath(Path.Combine(root, path));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!fullPath.StartsWith(root, comparison))
            return null;
        if (!StaysInWorkTree(root, fullPath))
            return null;
        var file = new FileInfo(fullPath);
        if (!file.Exists)
            return null;
        // A link's size is its target's on Unix, and the probe would read the target; git shows a link as its target path.
        if (file.LinkTarget is null && file.Length > options.MaxBytes)
        {
            return await StartsBinaryAsync(fullPath, cancellationToken).ConfigureAwait(false)
                ? TruncatedUntracked(path) with
                {
                    IsBinary = true,
                    IsTruncated = false,
                }
                : TruncatedUntracked(path);
        }

        var (files, stopped) = await ReadPatchAsync(
                runner,
                layout,
                [
                    "diff",
                    "--no-index",
                    "--no-color",
                    "--no-ext-diff",
                    "--no-textconv",
                    "--src-prefix=a/",
                    "--dst-prefix=b/",
                    .. ContextArguments(options),
                    "--",
                    "/dev/null",
                    path,
                ],
                options,
                singleFile: true,
                differIsSuccess: true,
                cancellationToken
            )
            .ConfigureAwait(false);
        foreach (var diff in files)
        {
            if (diff.NewPath == path)
                return diff;
        }
        return stopped ? TruncatedUntracked(path) : null;
    }

    // Git's own rule: a NUL in the first 8,000 bytes makes a file binary. A file that cannot be read counts as text, so it
    // still reads as truncated.
    private static async Task<bool> StartsBinaryAsync(string file, CancellationToken cancellationToken)
    {
        var head = new byte[8000];
        try
        {
            var stream = new FileStream(
                file,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 0,
                useAsync: true
            );
            await using (stream.ConfigureAwait(false))
            {
                var read = await stream
                    .ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, cancellationToken)
                    .ConfigureAwait(false);
                return head.AsSpan(0, read).Contains((byte)0);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // The repository's own files are not untracked content, and a linked directory below the work tree can lead
    // anywhere. The work tree itself and its ancestors may be links, so only the directories under it are checked; a
    // link as the file itself is left to git, which shows its target path rather than the file it points to.
    // A nested repository's .git is refused too, and in any letter case since macOS and Windows volumes usually ignore
    // case. On Windows Path.GetFullPath has already expanded an 8.3 short name such as GIT~1 and trimmed trailing dots,
    // but ".git::$INDEX_ALLOCATION" still opens the directory, so no segment may name an NTFS stream.
    private static bool StaysInWorkTree(string root, string fullPath)
    {
        var segments = fullPath[root.Length..]
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            return false;
        foreach (var segment in segments)
        {
            if (string.Equals(segment, ".git", StringComparison.OrdinalIgnoreCase))
                return false;
            if (OperatingSystem.IsWindows() && segment.Contains(':'))
                return false;
        }
        var directory = root;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            directory = Path.Combine(directory, segments[i]);
            var info = new DirectoryInfo(directory);
            if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return false;
        }
        return true;
    }

    // A change is found by its path; with matchRenameSource a rename is also found by its old path, so a caller
    // holding the name from before the rename still gets the rename's diff. An exact path match wins.
    private static FileChange? FindChange(ReadOnlySpan<byte> nameStatus, string path, bool matchRenameSource = false)
    {
        FileChange? renameSource = null;
        foreach (var candidate in NameStatusParser.Parse(nameStatus))
        {
            if (candidate.Path == path)
                return candidate;
            if (matchRenameSource && candidate.Kind == ChangeKind.Renamed && candidate.OldPath == path)
                renameSource ??= candidate;
        }
        return renameSource;
    }

    private static FileDiff HunklessDiff(FileChange change) =>
        new(
            change.Kind == ChangeKind.Added ? null : change.OldPath ?? change.Path,
            change.Kind == ChangeKind.Deleted ? null : change.Path,
            change.Kind,
            false,
            null,
            null,
            change.Similarity,
            [],
            false
        );

    // A read stopped at the limits can end inside the first half of a type change, so the change itself names the
    // kind and the paths; the parsed sections give what they read of the modes.
    private static FileDiff TruncatedDiff(FileChange change, IReadOnlyList<FileDiff> parsed) =>
        HunklessDiff(change) with
        {
            IsBinary = parsed.Any(diff => diff.IsBinary),
            OldMode = parsed.Count > 0 ? parsed[0].OldMode : null,
            NewMode = parsed.Count > 0 ? parsed[^1].NewMode : null,
            IsTruncated = true,
        };

    private static FileDiff TruncatedUntracked(string path) =>
        new(null, path, ChangeKind.Added, false, null, null, null, [], true);

    private static string[] WorkTreePatchArguments(DiffOptions options) => ["-p", "--no-color", .. ContextArguments(options)];

    private static string[] ContextArguments(DiffOptions options)
    {
        var context = "-U" + Math.Max(0, options.ContextLines).ToString(CultureInfo.InvariantCulture);
        return options.IgnoreWhitespace ? [context, "-w"] : [context];
    }

    private static async Task<string> StagedBaseAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken
    )
    {
        var head = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["rev-parse", "-q", "--verify", "HEAD^{commit}"]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (head.Success)
            return head.OutputText.Trim();
        if (head.ExitCode != 1)
            throw new GitCommandException(head);
        return layout.ObjectFormat == ObjectFormat.Sha256 ? EmptyTreeSha256 : EmptyTreeSha1;
    }

    private const string EmptyTreeSha1 = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";
    private const string EmptyTreeSha256 = "6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321";

    internal static string[] PatchArguments(DiffOptions options) =>
        ["diff-tree", "-r", "-p", "-M", "--no-color", .. ContextArguments(options)];

    // Changes are against the first parent, and a root commit against the empty tree, as in GitCommitDetails.
    private static string[] CommitRange(CommitInfo commit) =>
        commit.Parents.Count == 0 ? ["--root", "--no-commit-id", commit.Sha] : [commit.Parents[0], commit.Sha];

    // Both sides of a rename, because rename detection sees only what the pathspecs name.
    private static string[] Literal(FileChange change) =>
        change.OldPath is { } oldPath
            ? ["--", ":(literal)" + oldPath, ":(literal)" + change.Path]
            : ["--", ":(literal)" + change.Path];

    private static async Task<byte[]> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        var result = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments), cancellationToken)
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return result.StandardOutput;
    }

    // Parses the patch as git writes it. A single-file read stops git once the reader passes the limits, and Stopped
    // then says the files were cut short. differIsSuccess accepts diff --no-index's exit code 1.
    private static async Task<(IReadOnlyList<FileDiff> Files, bool Stopped)> ReadPatchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        DiffOptions options,
        bool singleFile,
        bool differIsSuccess,
        CancellationToken cancellationToken
    )
    {
        var reader = new UnifiedDiffReader(options, singleFile, TextDecoding.DefaultFallbackCodePage);
        var result = await runner
            .RunStreamingAsync(
                new GitInvocation(layout.CommandDirectory, arguments),
                chunk => reader.Write(chunk.Span),
                cancellationToken
            )
            .ConfigureAwait(false);
        PatchRunForTest.Value?.Invoke(result);
        if (!result.Success && !(differIsSuccess && result.ExitCode == 1))
            throw new GitCommandException(result);
        return (reader.Complete(), result.IsTruncated);
    }
}
