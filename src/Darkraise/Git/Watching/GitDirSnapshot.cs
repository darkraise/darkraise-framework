using Darkraise.Git.Layout;

namespace Darkraise.Git.Watching;

// Polling mode compares two snapshots of the files that carry repository state: one fingerprint per change
// kind, built from each file's path, length, last write time and, for files of at most 4 KiB, content. The
// work tree is not fingerprinted.
internal sealed class GitDirSnapshot
{
    private const int ContentHashLimit = 4 * 1024;

    private static readonly RepositoryChangeKind[] Kinds =
    [
        RepositoryChangeKind.Head,
        RepositoryChangeKind.Index,
        RepositoryChangeKind.Config,
        RepositoryChangeKind.Refs,
        RepositoryChangeKind.OperationState,
        RepositoryChangeKind.Objects,
    ];

    private static readonly string[] OperationFiles =
    [
        "MERGE_HEAD",
        "CHERRY_PICK_HEAD",
        "REVERT_HEAD",
        "REBASE_HEAD",
        "BISECT_LOG",
        "BISECT_START",
        Path.Combine("rebase-merge", "msgnum"),
        Path.Combine("rebase-merge", "stopped-sha"),
        Path.Combine("rebase-apply", "next"),
        Path.Combine("sequencer", "todo"),
    ];

    private readonly Dictionary<RepositoryChangeKind, int> _fingerprints;

    private GitDirSnapshot(Dictionary<RepositoryChangeKind, int> fingerprints) => _fingerprints = fingerprints;

    public static GitDirSnapshot Capture(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var gitDir = layout.GitDir;
        var commonDir = layout.CommonDir;
        var fingerprints = new Dictionary<RepositoryChangeKind, int>
        {
            // Under reftable HEAD lives in the tables, whose list changes with every ref update; a files
            // repository has no tables.list, so only its HEAD file counts.
            [RepositoryChangeKind.Head] = Fingerprint(
                Path.Combine(gitDir, "HEAD"),
                Path.Combine(gitDir, "reftable", "tables.list")
            ),
            [RepositoryChangeKind.Index] = Fingerprint(Path.Combine(gitDir, "index")),
            [RepositoryChangeKind.Config] = Fingerprint(
                Path.Combine(commonDir, "config"),
                Path.Combine(gitDir, "config.worktree")
            ),
            [RepositoryChangeKind.OperationState] = Fingerprint(OperationFiles.Select(file => Path.Combine(gitDir, file))),
            // A pack being written is named tmp_* until it is complete, as in the watcher's ignore list.
            [RepositoryChangeKind.Objects] = Fingerprint(
                Files(Path.Combine(commonDir, "objects", "pack"), recursive: false)
                    .Where(file => !Path.GetFileName(file).StartsWith("tmp_", StringComparison.OrdinalIgnoreCase))
            ),
        };

        var refs = new List<string>
        {
            Path.Combine(commonDir, "packed-refs"),
            Path.Combine(gitDir, "FETCH_HEAD"),
            Path.Combine(gitDir, "ORIG_HEAD"),
            // Dropping an older stash and moving HEAD change only these reflogs.
            Path.Combine(commonDir, "logs", "refs", "stash"),
            Path.Combine(gitDir, "logs", "HEAD"),
        };
        refs.AddRange(Files(Path.Combine(commonDir, "refs"), recursive: true));
        refs.AddRange(Files(Path.Combine(commonDir, "reftable"), recursive: false));
        if (layout.IsLinkedWorktree)
        {
            refs.Add(Path.Combine(commonDir, "HEAD"));
            refs.AddRange(Files(Path.Combine(gitDir, "refs"), recursive: true));
        }
        // Adding, removing, moving, locking or switching a worktree, as the watcher classifies it.
        foreach (var worktree in Directories(Path.Combine(commonDir, "worktrees")))
            refs.AddRange([Path.Combine(worktree, "HEAD"), Path.Combine(worktree, "locked"), Path.Combine(worktree, "gitdir")]);
        fingerprints[RepositoryChangeKind.Refs] = Fingerprint(refs);

        return new GitDirSnapshot(fingerprints);
    }

    public RepositoryChangeKind Compare(GitDirSnapshot newer)
    {
        ArgumentNullException.ThrowIfNull(newer);

        var changed = RepositoryChangeKind.None;
        foreach (var kind in Kinds)
        {
            if (_fingerprints[kind] != newer._fingerprints[kind])
                changed |= kind;
        }
        return changed;
    }

    private static int Fingerprint(params string[] paths) => Fingerprint((IEnumerable<string>)paths);

    private static int Fingerprint(IEnumerable<string> paths)
    {
        var hash = new HashCode();
        foreach (var path in paths.Order(StringComparer.OrdinalIgnoreCase))
        {
            var info = new FileInfo(path);
            hash.Add(path, StringComparer.OrdinalIgnoreCase);
            if (!info.Exists)
                continue;
            hash.Add(info.Length);
            hash.Add(info.LastWriteTimeUtc.Ticks);
            if (info.Length <= ContentHashLimit)
                AddContent(ref hash, path);
        }
        return hash.ToHashCode();
    }

    // HEAD and loose refs keep one length, and a coarse timestamp can give two writes in one tick the same last
    // write time; their content still differs.
    private static void AddContent(ref HashCode hash, string path)
    {
        try
        {
            hash.AddBytes(File.ReadAllBytes(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Git replaces these files by rename, so one can vanish or be locked between the stat and the read;
            // the next poll sees the settled file.
        }
    }

    private static IEnumerable<string> Files(string directory, bool recursive)
    {
        try
        {
            // Lock files exist only while git is writing, as in the watcher's ignore list.
            return Directory.Exists(directory)
                ? Directory
                    .GetFiles(directory, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                    .Where(file => !file.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
                : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string[] Directories(string directory)
    {
        try
        {
            return Directory.Exists(directory) ? Directory.GetDirectories(directory) : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
