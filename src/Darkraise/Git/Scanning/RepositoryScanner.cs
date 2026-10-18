using System.Runtime.CompilerServices;

namespace Darkraise.Git.Scanning;

public static class RepositoryScanner
{
    private static readonly HashSet<string> SkippedNames = new(StringComparer.OrdinalIgnoreCase) { "node_modules", "bin", "obj" };

    // Breadth-first, so shallower repositories come first. A repository's own folders are not searched, so
    // its submodules and nested clones are not reported separately. Junctions and symbolic links are skipped.
    public static async IAsyncEnumerable<string> ScanAsync(
        string root,
        int maxDepth = 4,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentOutOfRangeException.ThrowIfNegative(maxDepth);

        var start = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Directory.Exists(start))
            yield break;

        var queue = new Queue<(string Path, int Depth)>();
        queue.Enqueue((start, 0));
        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (directory, depth) = queue.Dequeue();
            var (isRepository, children) = await Task.Run(() => Inspect(directory, depth < maxDepth), cancellationToken)
                .ConfigureAwait(false);
            if (isRepository)
            {
                yield return directory;
                continue;
            }
            foreach (var child in children)
                queue.Enqueue((child, depth + 1));
        }
    }

    private static (bool IsRepository, IReadOnlyList<string> Children) Inspect(string directory, bool listChildren)
    {
        if (IsWorkTreeRoot(directory))
            return (true, []);
        if (!listChildren)
            return (false, []);

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System,
        };
        try
        {
            var children = Directory
                .EnumerateDirectories(directory, "*", options)
                .Where(child =>
                {
                    var name = Path.GetFileName(child);
                    return !name.StartsWith('.') && !SkippedNames.Contains(name);
                })
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return (false, children);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (false, []);
        }
    }

    // A work tree has a .git directory with a HEAD file, or a .git file pointing elsewhere (linked worktrees, submodules).
    private static bool IsWorkTreeRoot(string directory)
    {
        var dotGit = Path.Combine(directory, ".git");
        if (Directory.Exists(dotGit))
            return File.Exists(Path.Combine(dotGit, "HEAD"));
        if (!File.Exists(dotGit))
            return false;
        try
        {
            using var reader = new StreamReader(dotGit);
            return reader.ReadLine()?.StartsWith("gitdir:", StringComparison.Ordinal) == true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
