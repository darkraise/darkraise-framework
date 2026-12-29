using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Status;

namespace Darkraise.Git.Staging;

public static class GitStaging
{
    // git add records modifications, deletions and new files of the given paths alike.
    public static Task<GitOperationResult> StageAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default
    ) => RunWithPathsAsync(runner, layout, ["add"], paths, cancellationToken);

    // Stage All without the paths a caller must not stage, such as conflicted ones: git add would mark them resolved.
    public static Task<GitOperationResult> StageAllExceptAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> excluded,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        var (pathspec, input) = PathspecArguments.BuildAllExcept(excluded);
        return RunAsync(runner, layout, ["add", "--all", .. pathspec], input, cancellationToken);
    }

    // reset rather than restore --staged: restore needs a HEAD commit, reset also works on an unborn branch.
    public static Task<GitOperationResult> UnstageAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default
    ) => RunWithPathsAsync(runner, layout, ["reset", "-q"], paths, cancellationToken);

    // Discards work-tree changes, keeping staged ones. Untracked and intent-to-add files are deleted only with
    // includeUntracked: git restore would empty an intent-to-add file rather than remove it, so no intent-to-add
    // path ever reaches restore. Intent-to-add is recognised from the status shape (a work-tree add, or a
    // work-tree rename or copy, which only intent-to-add pairing produces) or, for a work-tree deletion, from the
    // path's absence in HEAD. Conflicted paths and paths without changes are left alone. When nothing needed
    // discarding, Run is a synthetic success with no arguments.
    public static async Task<GitOperationResult> DiscardAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> paths,
        bool includeUntracked,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(paths);

        var status = await GitStatus.ReadAsync(runner, layout, new StatusOptions(), cancellationToken).ConfigureAwait(false);
        var entries = new Dictionary<string, StatusEntry>(StringComparer.Ordinal);
        foreach (var entry in status.Entries)
            entries[entry.Path] = entry;
        foreach (var entry in status.Entries)
        {
            if (IsWorkTreePairing(entry))
                entries[entry.OriginalPath!] = entry;
        }

        var tracked = new List<string>();
        var intentToAdd = new List<string>();
        var newFiles = new List<string>();
        var deletedCandidates = new List<string>();
        foreach (var path in paths.Distinct(StringComparer.Ordinal))
        {
            if (!entries.TryGetValue(path, out var entry) || entry.IsConflicted)
                continue;
            if (entry.IsUntracked)
            {
                newFiles.Add(path);
                continue;
            }
            if (IsWorkTreePairing(entry))
            {
                // Restoring the paired deletion brings back the HEAD file, which cannot lose data.
                if (!tracked.Contains(entry.OriginalPath!, StringComparer.Ordinal))
                    tracked.Add(entry.OriginalPath!);
                if (path == entry.OriginalPath)
                    continue;
            }

            if (entry.Index == FileState.None && (entry.WorkTree & WorkTreeIntentToAdd) != FileState.None)
            {
                intentToAdd.Add(path);
                newFiles.Add(path);
            }
            else if (entry is { Index: FileState.None, WorkTree: FileState.Deleted })
            {
                deletedCandidates.Add(path);
            }
            else if (entry.WorkTree != FileState.None)
            {
                tracked.Add(path);
            }
        }

        if (deletedCandidates.Count > 0)
        {
            var notInHead = await PathsNotInHeadAsync(runner, layout, cancellationToken).ConfigureAwait(false);
            foreach (var path in deletedCandidates)
            {
                // A deleted intent-to-add file is already gone, so it is unindexed but never passed to clean.
                if (notInHead is null || notInHead.Contains(path))
                    intentToAdd.Add(path);
                else
                    tracked.Add(path);
            }
        }

        GitOperationResult? last = null;
        if (tracked.Count > 0)
        {
            // Under a user's submodule.recurse=true, restore would also revert the files inside a submodule path.
            last = await RunWithPathsAsync(
                    runner,
                    layout,
                    ["restore", "--worktree", "--no-recurse-submodules"],
                    tracked,
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (!last.Success)
                return last;
        }

        if (includeUntracked)
        {
            if (intentToAdd.Count > 0)
            {
                last = await RunWithPathsAsync(runner, layout, ["rm", "--cached", "-q"], intentToAdd, cancellationToken)
                    .ConfigureAwait(false);
                if (!last.Success)
                    return last;
            }

            // git clean has no --pathspec-from-file, so a long list goes in several inline runs.
            foreach (var pathspec in InlinePathspecs(newFiles))
            {
                last = await RunAsync(runner, layout, ["clean", "-f", "-q", .. pathspec], null, cancellationToken)
                    .ConfigureAwait(false);
                if (!last.Success)
                    return last;
            }
        }

        return last ?? new GitOperationResult(new GitRunResult([], 0, [], "", TimeSpan.Zero), GitErrorKind.None);
    }

    private const FileState WorkTreeIntentToAdd = FileState.Added | FileState.Renamed | FileState.Copied;

    // git status pairs an intent-to-add file with a deleted tracked file into a work-tree rename (or copy).
    private static bool IsWorkTreePairing(StatusEntry entry) =>
        entry is { IsConflicted: false, IsUntracked: false, Index: FileState.None, OriginalPath: not null }
        && (entry.WorkTree & (FileState.Renamed | FileState.Copied)) != FileState.None;

    // The paths the index has and HEAD does not, intent-to-add ones included; null when HEAD is unborn.
    private static async Task<HashSet<string>?> PathsNotInHeadAsync(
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
        if (head.ExitCode == 1)
            return null;
        if (!head.Success)
            throw new GitCommandException(head);

        string[] arguments =
        [
            "diff-index",
            "--cached",
            "--ita-visible-in-index",
            "--no-renames",
            "--diff-filter=A",
            "--name-only",
            "-z",
            "HEAD",
        ];
        var added = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments), cancellationToken)
            .ConfigureAwait(false);
        if (!added.Success)
            throw new GitCommandException(added);
        return new HashSet<string>(added.OutputText.Split('\0', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
    }

    // The patch comes from PartialPatchBuilder for the same mode and is fed on stdin from the work-tree root.
    public static async Task<GitOperationResult> ApplyPatchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        byte[] patch,
        ApplyMode mode,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(patch);
        if (patch.Length == 0)
            throw new ArgumentException("The patch is empty.", nameof(patch));

        // PartialPatchBuilder writes text as UTF-8. Lines of a file that is not UTF-8 were decoded with a fallback
        // code page, and git would store the lines a patch writes transcoded (it only checks the lines it matches),
        // so such a file is refused before git runs.
        if (
            patch.AsSpan().ContainsAnyInRange((byte)0x80, (byte)0xFF)
            && await FindNonUtf8FileAsync(runner, layout, patch, mode, cancellationToken).ConfigureAwait(false) is { } path
        )
        {
            var message =
                $"'{path}' is not UTF-8 text, so its lines cannot be applied one by one; stage, unstage or discard the whole file.";
            return new GitOperationResult(new GitRunResult([], 1, [], message, TimeSpan.Zero), GitErrorKind.Unknown);
        }

        var arguments = new List<string> { "apply", "--whitespace=nowarn" };
        if (mode != ApplyMode.DiscardWorkTree)
            arguments.Add("--cached");
        if (mode != ApplyMode.Stage)
            arguments.Add("--reverse");
        // Spec 6.1: patches carry LF lines, so a discard on a core.autocrlf work tree also ignores whitespace.
        if (mode == ApplyMode.DiscardWorkTree && await IsAutoCrlfAsync(runner, layout, cancellationToken).ConfigureAwait(false))
            arguments.Add("--ignore-whitespace");
        arguments.Add("-");

        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false, StandardInput = patch },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }

    // A stash commit holding the index and the tracked work-tree changes, for the host's discard backups. It is not
    // added to the stash list. Untracked files are not in it. Null when nothing is changed or HEAD is unborn.
    // indexFile, when given, is the index the snapshot is taken from instead of the repository's (a host's copy with
    // intent-to-add entries added for real, which stash create refuses); it is written with core.splitIndex off, so
    // a split index writes no shared index into the real git dir and expires none the real index needs.
    public static async Task<string?> CreateSnapshotAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string? indexFile = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var head = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["rev-parse", "-q", "--verify", "HEAD^{commit}"]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (head.ExitCode == 1)
            return null;
        if (!head.Success)
            throw new GitCommandException(head);

        string[] arguments = indexFile is null ? ["stash", "create"] : ["-c", "core.splitIndex=false", "stash", "create"];
        var stash = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false, IndexFile = indexFile },
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!stash.Success)
            throw new GitCommandException(stash);
        var sha = stash.OutputText.Trim();
        return sha.Length == 0 ? null : sha;
    }

    private static async Task<GitOperationResult> RunWithPathsAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string[] command,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        var (pathspec, input) = PathspecArguments.Build(paths);
        return await RunAsync(runner, layout, [.. command, .. pathspec], input, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<GitOperationResult> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte>? input,
        CancellationToken cancellationToken
    )
    {
        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false, StandardInput = input },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }

    // Both sides of the diff a patch was built from must be UTF-8: Stage and DiscardWorkTree diff the index against
    // the work tree, Unstage diffs HEAD against the index. A side that does not hold the file has no lines.
    private static async Task<string?> FindNonUtf8FileAsync(
        GitRunner runner,
        RepositoryLayout layout,
        byte[] patch,
        ApplyMode mode,
        CancellationToken cancellationToken
    )
    {
        var path = PatchPath(patch);
        if (path is null)
            return null;

        // ":0:" names the stage explicitly: a bare ":" before a path such as "1:a.txt" would read as stage 1.
        string[] blobs = mode == ApplyMode.Unstage ? ["HEAD:" + path, ":0:" + path] : [":0:" + path];
        foreach (var blob in blobs)
        {
            // One validator per blob: a shared one would join the end of one blob to the start of the next.
            var validator = new Utf8Validator();
            var result = await runner
                .RunStreamingAsync(
                    new GitInvocation(layout.CommandDirectory, ["cat-file", "blob", blob]),
                    chunk => validator.Append(chunk.Span),
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (result.Success && (result.IsTruncated || !validator.Complete()))
                return path;
        }

        if (mode != ApplyMode.Unstage && layout.WorkTree is { } workTree)
        {
            var file = Path.Combine(workTree, path);
            if (File.Exists(file) && !await IsUtf8FileAsync(file, cancellationToken).ConfigureAwait(false))
                return path;
        }
        return null;
    }

    private static async Task<bool> IsUtf8FileAsync(string file, CancellationToken cancellationToken)
    {
        var validator = new Utf8Validator();
        var buffer = new byte[GitRunner.StreamChunkBytes];
        var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, useAsync: true);
        await using (stream.ConfigureAwait(false))
        {
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (!validator.Append(buffer.AsSpan(0, read)))
                    return false;
            }
        }
        return validator.Complete();
    }

    // The file a PartialPatchBuilder patch changes: its "+++" name, or its "---" name for a deletion.
    private static string? PatchPath(byte[] patch)
    {
        string? minus = null;
        string? plus = null;
        foreach (var line in Encoding.UTF8.GetString(patch).Split('\n'))
        {
            if (line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                plus = line[4..];
                break;
            }
            if (minus is null && line.StartsWith("--- ", StringComparison.Ordinal))
                minus = line[4..];
        }

        var name = plus is not null and not "/dev/null" ? plus : minus;
        if (name is null or "/dev/null")
            return null;
        name = GitQuotedPath.Read(Encoding.UTF8.GetBytes(name.TrimEnd('\t')));
        return name.Length > 2 && name[1] == '/' ? name[2..] : name;
    }

    // "--" and ":(literal)<path>" arguments, at most PathspecArguments' inline limits per run.
    internal static IEnumerable<List<string>> InlinePathspecs(List<string> paths)
    {
        var pathspec = new List<string> { "--" };
        var characters = 0;
        foreach (var path in paths)
        {
            var argument = ":(literal)" + path;
            if (
                pathspec.Count > 1
                && (
                    pathspec.Count > PathspecArguments.InlineLimit
                    || characters + argument.Length + 1 > PathspecArguments.InlineCharacterLimit
                )
            )
            {
                yield return pathspec;
                pathspec = ["--"];
                characters = 0;
            }
            pathspec.Add(argument);
            characters += argument.Length + 1;
        }
        if (pathspec.Count > 1)
            yield return pathspec;
    }

    private static async Task<bool> IsAutoCrlfAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken
    )
    {
        var result = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, ["config", "--get", "core.autocrlf"]), cancellationToken)
            .ConfigureAwait(false);
        if (result.ExitCode == 1)
            return false;
        if (!result.Success)
            throw new GitCommandException(result);
        return result.OutputText.Trim().ToLowerInvariant() is "true" or "yes" or "on" or "1";
    }
}
