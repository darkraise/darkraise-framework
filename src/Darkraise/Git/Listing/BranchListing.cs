using System.Globalization;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Listing;

public sealed record BranchInfo(
    string Name,
    string FullName,
    bool IsRemote,
    bool IsHead,
    string Sha,
    string? Upstream,
    int Ahead,
    int Behind,
    bool UpstreamGone,
    string? WorktreePath
);

public sealed record RemoteInfo(string Name, string? FetchUrl, string? PushUrl);

public sealed record BranchListingOptions
{
    // False skips git's ahead and behind counts, which walk history for every branch: Ahead and Behind are then 0 and
    // UpstreamGone is read from the listing itself.
    public bool IncludeTracking { get; init; } = true;
}

public readonly record struct BranchTracking(int Ahead, int Behind, bool Gone);

public static partial class GitListing
{
    private const string LocalPrefix = "refs/heads/";
    private const string RemotePrefix = "refs/remotes/";

    // Every field ends with NUL: a worktree path may hold a newline, so the records cannot be split on lines.
    private const string BranchFormat =
        "--format=%(refname)%00%(objectname)%00%(HEAD)%00%(upstream)%00%(upstream:track,nobracket)%00%(worktreepath)%00%(symref)%00";

    private const string UntrackedBranchFormat =
        "--format=%(refname)%00%(objectname)%00%(HEAD)%00%(upstream)%00%(worktreepath)%00%(symref)%00";

    private const string TrackingFormat = "--format=%(refname)%00%(upstream:track,nobracket)%00";

    private static readonly string[] NoUpstreamErrors =
    [
        "fatal: no upstream configured",
        "fatal: HEAD does not point to a branch",
        "fatal: no such branch:",
    ];

    public static Task<IReadOnlyList<BranchInfo>> BranchesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    ) => BranchesAsync(runner, layout, null, cancellationToken);

    public static async Task<IReadOnlyList<BranchInfo>> BranchesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        BranchListingOptions? options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        var includeTracking = (options ?? new BranchListingOptions()).IncludeTracking;

        var output = await ReadTextAsync(
                runner,
                layout,
                ["for-each-ref", includeTracking ? BranchFormat : UntrackedBranchFormat, "refs/heads", "refs/remotes"],
                cancellationToken
            )
            .ConfigureAwait(false);
        return ParseBranches(output, includeTracking);
    }

    // Ahead, behind and gone for the named branches only (full ref names), in one run; a requested name that is no ref
    // is left out of the map.
    public static async Task<IReadOnlyDictionary<string, BranchTracking>> TrackingAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> branchRefs,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(branchRefs);
        var tracking = new Dictionary<string, BranchTracking>(StringComparer.Ordinal);
        if (branchRefs.Count == 0)
            return tracking;

        var output = await ReadTextAsync(runner, layout, ["for-each-ref", TrackingFormat, .. branchRefs], cancellationToken)
            .ConfigureAwait(false);
        // for-each-ref patterns also match refs below a name, so only exact names are kept.
        var requested = new HashSet<string>(branchRefs, StringComparer.Ordinal);
        var parts = output.Split('\0');
        for (var start = 0; start + 1 < parts.Length; start += 2)
        {
            var name = parts[start].StartsWith('\n') ? parts[start][1..] : parts[start];
            if (!requested.Contains(name))
                continue;
            var (ahead, behind, gone) = ParseTrack(parts[start + 1]);
            tracking[name] = new BranchTracking(ahead, behind, gone);
        }
        return tracking;
    }

    // Null when HEAD has nothing to compare with: no upstream, a detached or unborn HEAD, or an upstream that is gone.
    public static async Task<BranchTracking?> HeadTrackingAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        var result = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["rev-list", "--left-right", "--count", "HEAD...@{upstream}"]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!result.Success)
        {
            if (NoUpstreamErrors.Any(error => result.StandardError.Contains(error, StringComparison.Ordinal)))
                return null;
            throw new GitCommandException(result);
        }
        // "<ahead>\t<behind>\n"
        var counts = result.OutputText.Split('\t', StringSplitOptions.TrimEntries);
        if (
            counts.Length != 2
            || !int.TryParse(counts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ahead)
            || !int.TryParse(counts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var behind)
        )
            throw new FormatException($"Unexpected rev-list output: {result.OutputText}");
        return new BranchTracking(ahead, behind, false);
    }

    public static async Task<IReadOnlyList<RemoteInfo>> RemotesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var output = await ReadTextAsync(runner, layout, ["remote", "-v"], cancellationToken).ConfigureAwait(false);
        return ParseRemotes(output);
    }

    internal static IReadOnlyList<BranchInfo> ParseBranches(string output, bool includeTracking = true)
    {
        var branches = new List<BranchInfo>();
        if (output.Length == 0)
            return branches;
        var fieldCount = includeTracking ? 7 : 6;
        var worktreeField = includeTracking ? 5 : 4;
        var symrefField = includeTracking ? 6 : 5;
        var listed = new HashSet<string>(StringComparer.Ordinal);
        var upstreams = new List<string>();

        // The NUL ending the last field is the separator; the newline for-each-ref adds after a record leads the
        // next record's first field, so the output ends with a group that is only that newline.
        var parts = output.Split('\0');
        for (var start = 0; start < parts.Length; start += fieldCount)
        {
            var fields = parts.AsSpan(start);
            if (fields.Length < fieldCount)
            {
                if (fields.Length == 1 && fields[0] == "\n")
                    break;
                throw new FormatException($"Unexpected for-each-ref output: {string.Join('\0', fields.ToArray())}");
            }

            var fullName = fields[0].StartsWith('\n') ? fields[0][1..] : fields[0];
            listed.Add(fullName);
            // A symbolic ref such as refs/remotes/origin/HEAD only points at another branch.
            if (fields[symrefField].Length > 0)
                continue;

            var isRemote = fullName.StartsWith(RemotePrefix, StringComparison.Ordinal);
            var (ahead, behind, gone) = includeTracking ? ParseTrack(fields[4]) : (0, 0, false);
            branches.Add(
                new BranchInfo(
                    ShortName(fullName),
                    fullName,
                    isRemote,
                    fields[2] == "*",
                    fields[1],
                    fields[3].Length == 0 ? null : ShortName(fields[3]),
                    ahead,
                    behind,
                    gone,
                    fields[worktreeField].Length == 0 ? null : NormalizePath(fields[worktreeField])
                )
            );
            upstreams.Add(fields[3]);
        }
        if (includeTracking)
            return branches;

        // Only a branch upstream can be known gone from the listing: another upstream (refs/custom/x, say) was never in
        // it, so it is not called gone.
        for (var i = 0; i < branches.Count; i++)
        {
            var upstream = upstreams[i];
            var isBranch =
                upstream.StartsWith(LocalPrefix, StringComparison.Ordinal)
                || upstream.StartsWith(RemotePrefix, StringComparison.Ordinal);
            if (isBranch && !listed.Contains(upstream))
                branches[i] = branches[i] with { UpstreamGone = true };
        }
        return branches;
    }

    // "ahead 2, behind 1", "ahead 2", "behind 1", "gone", or empty when up to date or without an upstream.
    internal static (int Ahead, int Behind, bool Gone) ParseTrack(string track)
    {
        if (track == "gone")
            return (0, 0, true);
        var ahead = 0;
        var behind = 0;
        foreach (var part in track.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var space = part.IndexOf(' ');
            if (
                space < 0
                || !int.TryParse(part.AsSpan(space + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            )
                continue;
            if (part.StartsWith("ahead", StringComparison.Ordinal))
                ahead = count;
            else if (part.StartsWith("behind", StringComparison.Ordinal))
                behind = count;
        }
        return (ahead, behind, false);
    }

    // "remote -v" prints "<name>\t<url> (fetch)" and "(push)" lines, and "<name>\t" for a remote without a URL.
    internal static IReadOnlyList<RemoteInfo> ParseRemotes(string output)
    {
        var names = new List<string>();
        var fetch = new Dictionary<string, string>(StringComparer.Ordinal);
        var push = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = line.IndexOf('\t');
            var name = tab < 0 ? line : line[..tab];
            if (!names.Contains(name))
                names.Add(name);
            var value = tab < 0 ? "" : line[(tab + 1)..];
            if (value.EndsWith(" (fetch)", StringComparison.Ordinal))
                fetch.TryAdd(name, value[..^" (fetch)".Length]);
            else if (value.EndsWith(" (push)", StringComparison.Ordinal))
                push.TryAdd(name, value[..^" (push)".Length]);
        }
        return names.Select(name => new RemoteInfo(name, fetch.GetValueOrDefault(name), push.GetValueOrDefault(name))).ToArray();
    }

    private static string ShortName(string fullName) =>
        fullName.StartsWith(LocalPrefix, StringComparison.Ordinal) ? fullName[LocalPrefix.Length..]
        : fullName.StartsWith(RemotePrefix, StringComparison.Ordinal) ? fullName[RemotePrefix.Length..]
        : fullName;

    private static string NormalizePath(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static async Task<string> ReadTextAsync(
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
        return result.OutputText;
    }
}
