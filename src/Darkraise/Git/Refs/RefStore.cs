using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Refs;

public static class RefStore
{
    private const string HeadsPrefix = "refs/heads/";
    private const string RemotesPrefix = "refs/remotes/";
    private const string TagsPrefix = "refs/tags/";

    private static readonly string[] WorktreeRefPrefixes = ["refs/bisect/", "refs/worktree/", "refs/rewritten/"];

    public static Task<RefSnapshot> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        return layout.RefStorage == RefStorage.Reftable
            ? ReadWithGitAsync(runner, layout, cancellationToken)
            : ReadFromFilesAsync(runner, layout, cancellationToken);
    }

    private sealed class RawRef
    {
        public string? Target { get; init; }

        public string? Peeled { get; set; }

        public string? Symbolic { get; init; }

        public bool PeelUnknown { get; init; }
    }

    private static async Task<RefSnapshot> ReadFromFilesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken
    )
    {
        // A repository can hold thousands of loose ref files; keep that IO off the caller's (often UI) thread.
        var (refs, head, needsPeel) = await Task.Run(() => ReadFiles(layout, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        if (needsPeel)
            refs = await PeelTagsAsync(runner, layout, refs, cancellationToken).ConfigureAwait(false);

        return new RefSnapshot(head, refs);
    }

    private static (List<GitRef> Refs, HeadState Head, bool NeedsPeel) ReadFiles(
        RepositoryLayout layout,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Loose refs come first: `git pack-refs` writes packed-refs before it deletes the loose files, so
        // reading packed-refs last never misses a ref that moved from one to the other in between.
        var loose = new Dictionary<string, RawRef>(StringComparer.Ordinal);

        // A linked worktree owns refs/bisect, refs/worktree and refs/rewritten; the common dir's copies
        // belong to the main worktree.
        ReadLooseRefs(layout.CommonDir, loose, name => !layout.IsLinkedWorktree || !IsWorktreeRef(name), cancellationToken);
        if (layout.IsLinkedWorktree)
            ReadLooseRefs(layout.GitDir, loose, IsWorktreeRef, cancellationToken);

        var raw = new Dictionary<string, RawRef>(StringComparer.Ordinal);
        var packedFullyPeeled = ReadPackedRefs(Path.Combine(layout.CommonDir, "packed-refs"), raw);
        MergeLooseRefs(raw, loose);

        var refs = Resolve(raw, packedFullyPeeled, out var needsPeel, cancellationToken);
        return (refs, ReadHead(Path.Combine(layout.GitDir, "HEAD"), refs), needsPeel);
    }

    private static bool ReadPackedRefs(string path, Dictionary<string, RawRef> raw)
    {
        var content = TryReadShared(path);
        if (content is null)
            return true;

        var fullyPeeled = false;
        RawRef? previous = null;
        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0)
                continue;
            if (line[0] == '#')
            {
                fullyPeeled = line.Contains(" fully-peeled", StringComparison.Ordinal);
                continue;
            }
            if (line[0] == '^')
            {
                if (previous is not null)
                    previous.Peeled = line[1..].Trim();
                continue;
            }

            var space = line.IndexOf(' ');
            if (space <= 0)
                continue;
            previous = new RawRef { Target = line[..space] };
            raw[line[(space + 1)..].Trim()] = previous;
        }

        return fullyPeeled;
    }

    private static void ReadLooseRefs(
        string gitDirectory,
        Dictionary<string, RawRef> raw,
        Func<string, bool> include,
        CancellationToken cancellationToken
    )
    {
        var refsRoot = Path.Combine(gitDirectory, "refs");
        if (!Directory.Exists(refsRoot))
            return;

        foreach (var file in Directory.EnumerateFiles(refsRoot, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
                continue;

            var name = "refs/" + Path.GetRelativePath(refsRoot, file).Replace('\\', '/');
            if (!include(name))
                continue;

            var content = TryReadShared(file)?.Trim();
            if (string.IsNullOrEmpty(content))
                continue;

            if (content.StartsWith("ref: ", StringComparison.Ordinal))
            {
                raw[name] = new RawRef { Symbolic = content[5..].Trim() };
            }
            else if (IsObjectId(content))
            {
                raw[name] = new RawRef { Target = content, PeelUnknown = true };
            }
        }
    }

    // A loose ref wins over a packed one; when both hold the same object, the packed peel still applies.
    private static void MergeLooseRefs(Dictionary<string, RawRef> raw, Dictionary<string, RawRef> loose)
    {
        foreach (var (name, entry) in loose)
        {
            raw.TryGetValue(name, out var packed);
            raw[name] =
                entry.Target is not null && packed?.Target == entry.Target
                    ? new RawRef { Target = entry.Target, Peeled = packed.Peeled }
                    : entry;
        }
    }

    private static List<GitRef> Resolve(
        Dictionary<string, RawRef> raw,
        bool packedFullyPeeled,
        out bool needsPeel,
        CancellationToken cancellationToken
    )
    {
        needsPeel = false;
        var refs = new List<GitRef>(raw.Count);
        foreach (var (name, entry) in raw)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A symbolic ref takes both the object id and the peeled commit of the ref it finally points at.
            var final = ResolveFinal(raw, name, depth: 0);
            if (final?.Target is null)
                continue;

            var (kind, shortName) = Classify(name);
            if (kind == RefKind.Tag && final.Peeled is null && (final.PeelUnknown || !packedFullyPeeled))
                needsPeel = true;
            refs.Add(new GitRef(name, kind, shortName, final.Target, final.Peeled, entry.Symbolic));
        }

        refs.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
        return refs;
    }

    private static RawRef? ResolveFinal(Dictionary<string, RawRef> raw, string name, int depth)
    {
        if (depth > 5 || !raw.TryGetValue(name, out var entry))
            return null;
        return entry.Symbolic is { } next ? ResolveFinal(raw, next, depth + 1) : entry;
    }

    private static async Task<List<GitRef>> PeelTagsAsync(
        GitRunner runner,
        RepositoryLayout layout,
        List<GitRef> refs,
        CancellationToken cancellationToken
    )
    {
        var result = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["for-each-ref", "--format=%(refname)%00%(*objectname)", "refs/tags"]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);

        var peeled = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in result.OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\0');
            if (parts.Length >= 2 && parts[1].Length > 0)
                peeled[parts[0]] = parts[1];
        }

        return refs.ConvertAll(r =>
            r.Kind == RefKind.Tag && r.PeeledTarget is null && peeled.TryGetValue(r.Name, out var commit)
                ? r with
                {
                    PeeledTarget = commit,
                }
                : r
        );
    }

    private static HeadState ReadHead(string headPath, List<GitRef> refs)
    {
        var content = TryReadShared(headPath)?.Trim();
        if (content is not null && content.StartsWith("ref: ", StringComparison.Ordinal))
        {
            var target = content[5..].Trim();
            var sha = refs.FirstOrDefault(r => r.Name == target)?.Target;
            return new HeadState(sha, ShortBranchName(target), IsDetached: false);
        }

        if (content is not null && IsObjectId(content))
            return new HeadState(content, null, IsDetached: true);

        throw new InvalidDataException($"HEAD at '{headPath}' is missing or malformed.");
    }

    private static async Task<RefSnapshot> ReadWithGitAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken
    )
    {
        var directory = layout.CommandDirectory;
        var list = await runner
            .RunAsync(
                new GitInvocation(
                    directory,
                    ["for-each-ref", "--format=%(refname)%00%(objectname)%00%(*objectname)%00%(symref)"]
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!list.Success)
            throw new GitCommandException(list);

        var refs = new List<GitRef>();
        foreach (var line in list.OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\0');
            if (parts.Length < 4)
                continue;
            var (kind, shortName) = Classify(parts[0]);
            refs.Add(
                new GitRef(
                    parts[0],
                    kind,
                    shortName,
                    parts[1],
                    parts[2].Length == 0 ? null : parts[2],
                    parts[3].Length == 0 ? null : parts[3]
                )
            );
        }
        refs.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));

        // reftable keeps a placeholder HEAD file ("ref: refs/heads/.invalid"), so HEAD must come from git.
        var symbolic = await runner
            .RunAsync(new GitInvocation(directory, ["symbolic-ref", "-q", "HEAD"]), cancellationToken)
            .ConfigureAwait(false);
        var resolved = await runner
            .RunAsync(new GitInvocation(directory, ["rev-parse", "-q", "--verify", "HEAD"]), cancellationToken)
            .ConfigureAwait(false);

        // Exit 1 means "detached" (symbolic-ref) or "unborn" (rev-parse); anything else is a real failure.
        if (symbolic.ExitCode is not (0 or 1))
            throw new GitCommandException(symbolic);
        if (resolved.ExitCode is not (0 or 1))
            throw new GitCommandException(resolved);

        var sha = resolved.Success ? resolved.OutputText.Trim() : null;
        var head = symbolic.Success
            ? new HeadState(sha, ShortBranchName(symbolic.OutputText.Trim()), IsDetached: false)
            : new HeadState(sha, null, IsDetached: sha is not null);
        return new RefSnapshot(head, refs);
    }

    internal static (RefKind Kind, string ShortName) Classify(string name)
    {
        if (name.StartsWith(HeadsPrefix, StringComparison.Ordinal))
            return (RefKind.LocalBranch, name[HeadsPrefix.Length..]);
        if (name.StartsWith(RemotesPrefix, StringComparison.Ordinal))
            return (RefKind.RemoteBranch, name[RemotesPrefix.Length..]);
        if (name.StartsWith(TagsPrefix, StringComparison.Ordinal))
            return (RefKind.Tag, name[TagsPrefix.Length..]);
        return (RefKind.Other, name);
    }

    private static string ShortBranchName(string target) =>
        target.StartsWith(HeadsPrefix, StringComparison.Ordinal) ? target[HeadsPrefix.Length..] : target;

    private static bool IsWorktreeRef(string name)
    {
        foreach (var prefix in WorktreeRefPrefixes)
        {
            if (name.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static bool IsObjectId(string value) => value.Length is 40 or 64 && value.All(char.IsAsciiHexDigitLower);

    // git replaces ref files by renaming lock files over them; sharing Delete keeps our read from blocking that.
    private static string? TryReadShared(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (FileNotFoundException)
        {
            // Deleted between enumeration and read: the ref no longer exists.
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }
}
