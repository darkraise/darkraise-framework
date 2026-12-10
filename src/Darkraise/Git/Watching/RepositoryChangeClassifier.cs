using Darkraise.Git.Layout;

namespace Darkraise.Git.Watching;

// Maps a changed path to the repository state it invalidates (spec 6.1 watcher rules).
internal static class RepositoryChangeClassifier
{
    internal static RepositoryChangeKind Classify(
        RepositoryLayout layout,
        string fullPath,
        IReadOnlyList<string>? privateRefPrefixes = null
    )
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(fullPath);

        IReadOnlyList<string> prefixes = privateRefPrefixes ?? [];
        var path = Normalize(fullPath);
        if (TryRelative(path, layout.GitDir, out var gitRelative))
            return ClassifyGitDir(gitRelative, prefixes);
        if (TryRelative(path, layout.CommonDir, out var commonRelative))
            return ClassifyCommonDir(commonRelative, prefixes);
        if (layout.WorkTree is { } workTree && TryRelative(path, workTree, out var workRelative))
            return ClassifyWorkTree(workRelative);
        return RepositoryChangeKind.None;
    }

    // The work tree first, always its own root even when it holds the git dir, so its events can be filtered apart
    // from the git dir's; then the common dir and the git dir, minus one the other contains.
    internal static IReadOnlyList<WatchRoot> WatchRoots(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var roots = new List<WatchRoot>(3);
        if (layout.WorkTree is { } workTree)
            roots.Add(new WatchRoot(Path.TrimEndingDirectorySeparator(workTree), WatchRootKind.WorkTree));
        var gitRoots = new List<string>(2);
        foreach (var candidate in new[] { layout.CommonDir, layout.GitDir })
        {
            // Roots keep the platform's own separators, because FileSystemWatcher needs a real path off Windows;
            // only the containment checks compare normalized forms.
            var root = Path.TrimEndingDirectorySeparator(candidate);
            if (gitRoots.Any(existing => TryRelative(Normalize(root), existing, out _)))
                continue;
            gitRoots.RemoveAll(existing => TryRelative(Normalize(existing), root, out _));
            gitRoots.Add(root);
        }
        roots.AddRange(gitRoots.Select(root => new WatchRoot(root, WatchRootKind.Git)));
        return roots;
    }

    // FileSystemWatcher is unreliable on UNC shares, \\wsl$ and mapped network drives.
    internal static bool RequiresPolling(RepositoryLayout layout) => WatchRoots(layout).Any(root => IsNetworkPath(root.Path));

    internal static bool IsNetworkPath(string path, Func<string, DriveType>? driveType = null)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return true;
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
            return IsNetworkPath(path[4..], driveType);
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
            return true;

        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root))
            return false;
        try
        {
            return (driveType ?? DriveTypeOf)(root) == DriveType.Network;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static DriveType DriveTypeOf(string root) => new DriveInfo(root).DriveType;

    private static RepositoryChangeKind ClassifyGitDir(string relative, IReadOnlyList<string> privateRefPrefixes)
    {
        if (relative.Length == 0 || IsIgnoredInGitDir(relative))
            return RepositoryChangeKind.None;

        var slash = relative.IndexOf('/');
        var top = slash < 0 ? relative : relative[..slash];
        if (relative.Equals("HEAD", StringComparison.OrdinalIgnoreCase))
            return RepositoryChangeKind.Head;
        if (
            relative.Equals("index", StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith("sharedindex.", StringComparison.OrdinalIgnoreCase)
        )
            return RepositoryChangeKind.Index;
        if (
            relative.Equals("config", StringComparison.OrdinalIgnoreCase)
            || relative.Equals("config.worktree", StringComparison.OrdinalIgnoreCase)
        )
            return RepositoryChangeKind.Config;
        if (IsAny(top, "refs", "logs") && IsPrivateRef(relative, privateRefPrefixes))
            return RepositoryChangeKind.PrivateRefs;
        // Under reftable the HEAD file is a fixed stub: HEAD lives in the tables beside every other ref.
        if (top.Equals("reftable", StringComparison.OrdinalIgnoreCase))
            return RepositoryChangeKind.Head | RepositoryChangeKind.Refs;
        if (IsAny(relative, "packed-refs", "FETCH_HEAD", "ORIG_HEAD") || IsAny(top, "refs", "logs"))
            return RepositoryChangeKind.Refs;
        if (
            IsAny(
                relative,
                "MERGE_HEAD",
                "MERGE_MSG",
                "MERGE_MODE",
                "CHERRY_PICK_HEAD",
                "REVERT_HEAD",
                "REBASE_HEAD",
                "AUTO_MERGE"
            )
            || IsAny(top, "rebase-merge", "rebase-apply", "sequencer")
            || relative.StartsWith("BISECT_", StringComparison.OrdinalIgnoreCase)
        )
            return RepositoryChangeKind.OperationState;
        if (top.Equals("objects", StringComparison.OrdinalIgnoreCase))
            return RepositoryChangeKind.Objects;
        if (
            top.Equals("modules", StringComparison.OrdinalIgnoreCase)
            || IsAny(relative, "info/exclude", "info/attributes", "info/sparse-checkout")
        )
            return RepositoryChangeKind.WorkingTree;

        // Adding, removing, moving, locking or switching another worktree changes the worktree list and which
        // branches are checked out elsewhere; both are refreshed with the refs.
        if (top.Equals("worktrees", StringComparison.OrdinalIgnoreCase))
        {
            var parts = relative.Split('/');
            return parts.Length == 2 || parts.Length == 3 && IsAny(parts[2], "HEAD", "locked", "gitdir")
                ? RepositoryChangeKind.Refs
                : RepositoryChangeKind.None;
        }
        return RepositoryChangeKind.None;
    }

    // Seen from a linked worktree, the common dir holds shared refs, config and objects; its HEAD, index and
    // operation files belong to the main worktree, whose HEAD only matters as a checked-out-branch marker. The
    // shared reftable holds that HEAD too, so the Head part of a reftable change is dropped here.
    private static RepositoryChangeKind ClassifyCommonDir(string relative, IReadOnlyList<string> privateRefPrefixes)
    {
        if (relative.Equals("HEAD", StringComparison.OrdinalIgnoreCase))
            return RepositoryChangeKind.Refs;
        var kind = ClassifyGitDir(relative, privateRefPrefixes) & ~RepositoryChangeKind.Head;
        return
            kind
                is RepositoryChangeKind.Refs
                    or RepositoryChangeKind.PrivateRefs
                    or RepositoryChangeKind.Config
                    or RepositoryChangeKind.Objects
                    or RepositoryChangeKind.WorkingTree
            ? kind
            : RepositoryChangeKind.None;
    }

    private static RepositoryChangeKind ClassifyWorkTree(string relative)
    {
        if (relative.Length == 0)
            return RepositoryChangeKind.None;
        var segments = relative.Split('/');
        if (segments[0].Equals(".git", StringComparison.OrdinalIgnoreCase))
            return RepositoryChangeKind.None;
        foreach (var segment in segments)
        {
            if (segment.Equals(".vs", StringComparison.OrdinalIgnoreCase))
                return RepositoryChangeKind.None;
        }
        return RepositoryChangeKind.WorkingTree;
    }

    // A ref's reflog sits under logs/ at the ref's own path. Git creates the directories leading to a loose ref
    // and prunes them once empty; those notices change no ref themselves, so they count as private too.
    private static bool IsPrivateRef(string relative, IReadOnlyList<string> prefixes)
    {
        if (relative.StartsWith("logs/", StringComparison.OrdinalIgnoreCase))
            relative = relative["logs/".Length..];
        if (!relative.Contains('/'))
            return false;
        foreach (var prefix in prefixes)
        {
            if (
                relative.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || prefix.StartsWith(relative + "/", StringComparison.OrdinalIgnoreCase)
            )
                return true;
        }
        return false;
    }

    // *.lock files come and go around every git write; the final rename reports the real file.
    private static bool IsIgnoredInGitDir(string relative) =>
        relative.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)
        || relative.StartsWith("fsmonitor--daemon", StringComparison.OrdinalIgnoreCase)
        || relative.Equals("lfs", StringComparison.OrdinalIgnoreCase)
        || relative.StartsWith("lfs/", StringComparison.OrdinalIgnoreCase)
        || relative.StartsWith("objects/pack/tmp_", StringComparison.OrdinalIgnoreCase);

    private static bool IsAny(string value, params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (value.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    internal static bool Contains(string root, string fullPath) => TryRelative(Normalize(fullPath), root, out _);

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(path.Replace('/', '\\'));

    private static bool TryRelative(string path, string root, out string relative)
    {
        root = Normalize(root);
        if (path.Equals(root, StringComparison.OrdinalIgnoreCase))
        {
            relative = "";
            return true;
        }
        // A drive or filesystem root keeps its separator through Normalize, so none follows it in the path.
        var rootEndsInSeparator = root.EndsWith('\\');
        if (
            path.Length > root.Length
            && (rootEndsInSeparator || path[root.Length] == '\\')
            && path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
        )
        {
            relative = path[(rootEndsInSeparator ? root.Length : root.Length + 1)..].Replace('\\', '/');
            return true;
        }
        relative = "";
        return false;
    }
}

internal enum WatchRootKind
{
    WorkTree,
    Git,
}

internal readonly record struct WatchRoot(string Path, WatchRootKind Kind);
