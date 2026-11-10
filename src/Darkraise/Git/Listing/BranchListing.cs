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

public static partial class GitListing
{
    private const string LocalPrefix = "refs/heads/";
    private const string RemotePrefix = "refs/remotes/";

    // Every field ends with NUL: a worktree path may hold a newline, so the records cannot be split on lines.
    private const string BranchFormat =
        "--format=%(refname)%00%(objectname)%00%(HEAD)%00%(upstream)%00%(upstream:track,nobracket)%00%(worktreepath)%00%(symref)%00";

    private const int BranchFieldCount = 7;

    public static async Task<IReadOnlyList<BranchInfo>> BranchesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var output = await ReadTextAsync(
                runner,
                layout,
                ["for-each-ref", BranchFormat, "refs/heads", "refs/remotes"],
                cancellationToken
            )
            .ConfigureAwait(false);
        return ParseBranches(output);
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

    internal static IReadOnlyList<BranchInfo> ParseBranches(string output)
    {
        var branches = new List<BranchInfo>();
        if (output.Length == 0)
            return branches;

        // The NUL ending the last field is the separator; the newline for-each-ref adds after a record leads the
        // next record's first field, so the output ends with a group that is only that newline.
        var parts = output.Split('\0');
        for (var start = 0; start < parts.Length; start += BranchFieldCount)
        {
            var fields = parts.AsSpan(start);
            if (fields.Length < BranchFieldCount)
            {
                if (fields.Length == 1 && fields[0] == "\n")
                    break;
                throw new FormatException($"Unexpected for-each-ref output: {string.Join('\0', fields.ToArray())}");
            }

            // A symbolic ref such as refs/remotes/origin/HEAD only points at another branch.
            if (fields[6].Length > 0)
                continue;

            var fullName = fields[0].StartsWith('\n') ? fields[0][1..] : fields[0];
            var isRemote = fullName.StartsWith(RemotePrefix, StringComparison.Ordinal);
            var (ahead, behind, gone) = ParseTrack(fields[4]);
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
                    fields[5].Length == 0 ? null : NormalizePath(fields[5])
                )
            );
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
