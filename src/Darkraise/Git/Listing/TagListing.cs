using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Git.Listing;

public sealed record TagInfo(string Name, string Sha, string CommitSha, string? Message, GitSignature? Tagger);

/// <summary>
/// One entry of the stash list. <see cref="Message"/> is the reflog's text, "On main: " included. <see cref="Commit"/> is
/// the stash's own commit as the history reads it: its parents are the commit it was made on, the index and, when
/// untracked files were stashed, a commit that holds them.
/// </summary>
public sealed record StashInfo(int Index, string Sha, string Message, DateTimeOffset When, CommitInfo Commit);

public static partial class GitListing
{
    private const int TagFieldCount = 10;

    // Every field ends with NUL, so a multi-line tag message cannot be confused with the next record.
    // %(contents) keeps the first paragraph's line breaks (%(contents:subject) joins them) but ends with a signed
    // tag's signature, which %(contents:signature) gives on its own so it can be cut off.
    private const string TagFormat =
        "--format=%(refname)%00%(objectname)%00%(objecttype)%00%(*objectname)%00%(*objecttype)%00"
        + "%(taggername)%00%(taggeremail)%00%(taggerdate:iso-strict)%00%(contents)%00%(contents:signature)%00";

    private const string TagPrefix = "refs/tags/";

    // The selector and the reflog message, which git keeps on one line, ahead of the fields the history reads.
    private const string StashFormat = "--format=%gd%n%gs%n" + GitLog.Format;

    public static async Task<IReadOnlyList<TagInfo>> TagsAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var output = await ReadTextAsync(runner, layout, ["for-each-ref", TagFormat, "refs/tags"], cancellationToken)
            .ConfigureAwait(false);
        var tags = ParseTags(output, out var unpeeled);
        await PeelAsync(runner, layout, tags, unpeeled, cancellationToken).ConfigureAwait(false);
        return tags;
    }

    // Older git peels %(*objectname) only one level, so a tag of a tag still names a tag: peel those fully.
    internal static async Task PeelAsync(
        GitRunner runner,
        RepositoryLayout layout,
        List<TagInfo> tags,
        IReadOnlyList<int> unpeeled,
        CancellationToken cancellationToken
    )
    {
        if (unpeeled.Count == 0)
            return;
        var peeled = await ReadTextAsync(
                runner,
                layout,
                ["rev-parse", .. unpeeled.Select(index => tags[index].Sha + "^{}")],
                cancellationToken
            )
            .ConfigureAwait(false);
        var shas = peeled.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < unpeeled.Count; i++)
            tags[unpeeled[i]] = tags[unpeeled[i]] with { CommitSha = shas[i] };
    }

    public static async Task<IReadOnlyList<StashInfo>> StashesAsync(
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
                ["stash", "list", "-z", "--no-show-signature", StashFormat],
                cancellationToken
            )
            .ConfigureAwait(false);
        return ParseStashes(output);
    }

    internal static List<TagInfo> ParseTags(string output, out List<int> unpeeled)
    {
        var tags = new List<TagInfo>();
        unpeeled = [];
        var fields = output.Split('\0');
        for (var start = 0; start + TagFieldCount <= fields.Length; start += TagFieldCount)
        {
            var refName = fields[start].TrimStart('\n');
            var sha = fields[start + 1];
            if (fields[start + 2] != "tag")
            {
                tags.Add(new TagInfo(ShortTagName(refName), sha, sha, null, null));
                continue;
            }

            var contents = fields[start + 8];
            var signature = fields[start + 9];
            if (signature.Length > 0 && contents.EndsWith(signature, StringComparison.Ordinal))
                contents = contents[..^signature.Length];
            var message = contents.TrimEnd('\n');
            GitSignature? tagger =
                fields[start + 7].Length == 0
                    ? null
                    : new GitSignature(
                        fields[start + 5],
                        fields[start + 6].Trim('<', '>'),
                        DateTimeOffset.Parse(fields[start + 7], CultureInfo.InvariantCulture)
                    );
            if (fields[start + 4] == "tag")
                unpeeled.Add(tags.Count);
            tags.Add(new TagInfo(ShortTagName(refName), sha, fields[start + 3], message, tagger));
        }
        return tags;
    }

    internal static IReadOnlyList<StashInfo> ParseStashes(string output)
    {
        var stashes = new List<StashInfo>();
        var parser = new CommitParser();
        foreach (var record in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.Split('\n', 3);
            var selector = fields[0];
            var open = selector.IndexOf('{');
            var close = selector.IndexOf('}');
            if (
                fields.Length < 3
                || open < 0
                || close < open
                || !int.TryParse(
                    selector.AsSpan(open + 1, close - open - 1),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var index
                )
            )
                throw new FormatException($"Unexpected stash selector: {selector}");
            var commit = parser.Parse(Encoding.UTF8.GetBytes(fields[2]));
            stashes.Add(new StashInfo(index, commit.Sha, fields[1], commit.Committer.When, commit));
        }
        return stashes;
    }

    private static string ShortTagName(string refName) =>
        refName.StartsWith(TagPrefix, StringComparison.Ordinal) ? refName[TagPrefix.Length..] : refName;
}
