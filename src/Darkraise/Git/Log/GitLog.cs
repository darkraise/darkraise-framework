using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Log;

public static class GitLog
{
    // One field per line; %s never contains a newline, so the subject is always the ninth line and the body (%b,
    // which may span lines) is everything after it.
    internal const string Format = "%H%n%P%n%aN%n%aE%n%aI%n%cN%n%cE%n%cI%n%s%n%b";

    public static IAsyncEnumerable<CommitInfo> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, query, startObjects: null, cancellationToken);

    // The query's revisions are replaced by object IDs git reads on stdin, so the read lists the caller's ref
    // snapshot rather than the refs on disk when git starts.
    internal static IAsyncEnumerable<CommitInfo> ReadFromAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        IReadOnlyList<string> startObjects,
        CancellationToken cancellationToken
    ) => RunAsync(runner, layout, query, startObjects, cancellationToken);

    private static void Validate(LogQuery query)
    {
        if (query.Follow && query.Paths.Count != 1)
            throw new ArgumentException("Follow needs exactly one path.", nameof(query));
        // A blank pathspec matches everything, so it would silently drop the path filter.
        foreach (var path in query.Paths)
        {
            if (string.IsNullOrEmpty(path) || path.Contains('\0'))
                throw new ArgumentException("Paths must be non-empty and must not contain NUL.", nameof(query));
        }
        // Revisions go before "--", so git would take any other option there, such as --output=<file>.
        foreach (var revision in query.Revisions)
        {
            if (revision.StartsWith('-') && !IsRefSelection(revision))
            {
                throw new ArgumentException(
                    "A revision must not start with '-' unless it is --all, --branches, --tags, --remotes or --glob=<pattern>.",
                    nameof(query)
                );
            }
        }
    }

    private static async IAsyncEnumerable<CommitInfo> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        IReadOnlyList<string>? startObjects,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(query);
        Validate(query);
        if ((startObjects ?? query.Revisions).Count == 0)
            yield break;

        var arguments = new List<string> { "log", "--topo-order", "--no-show-signature", "-z", "--format=" + Format };
        if (query.MaxCount is { } maxCount)
            arguments.Add("--max-count=" + maxCount.ToString(CultureInfo.InvariantCulture));
        AddFilters(arguments, query);
        ReadOnlyMemory<byte>? input = null;
        if (startObjects is null)
        {
            arguments.AddRange(query.Revisions);
        }
        else
        {
            arguments.Add("--stdin");
            var lines = new StringBuilder();
            foreach (var id in startObjects)
                lines.Append(id).Append('\n');
            input = Encoding.ASCII.GetBytes(lines.ToString());
        }
        arguments.Add("--");
        foreach (var path in query.Paths)
            arguments.Add(":(literal)" + path);

        var process = runner.Start(
            new GitInvocation(layout.CommandDirectory, arguments) { StandardInput = input },
            cancellationToken
        );
        await using (process.ConfigureAwait(false))
        {
            await foreach (
                var record in NulRecordReader.ReadAsync(process.StandardOutput, cancellationToken).ConfigureAwait(false)
            )
                yield return CommitParser.Parse(record);

            var result = await process.Completion.ConfigureAwait(false);
            if (!result.Success)
                throw new GitCommandException(result);
        }
    }

    private static bool IsRefSelection(string revision) =>
        revision is "--all" or "--branches" or "--tags" or "--remotes"
        || revision.StartsWith("--glob=", StringComparison.Ordinal);

    // Patterns are git basic regular expressions, matched case-insensitively; both together must match.
    // --no-follow and --basic-regexp keep log.follow and grep.patternType in the user's config from changing that.
    private static void AddFilters(List<string> arguments, LogQuery query)
    {
        if (query.FirstParent)
            arguments.Add("--first-parent");
        arguments.Add(query.Follow ? "--follow" : "--no-follow");
        if (!string.IsNullOrEmpty(query.MessagePattern))
            arguments.Add("--grep=" + query.MessagePattern);
        if (!string.IsNullOrEmpty(query.AuthorPattern))
            arguments.Add("--author=" + query.AuthorPattern);
        if (!string.IsNullOrEmpty(query.MessagePattern) || !string.IsNullOrEmpty(query.AuthorPattern))
        {
            arguments.Add("--basic-regexp");
            arguments.Add("-i");
        }
    }
}

internal static class CommitParser
{
    internal static CommitInfo Parse(byte[] record)
    {
        var text = Encoding.UTF8.GetString(record).TrimStart('\n');
        var fields = text.Split('\n', 10);
        if (fields.Length < 10)
            throw new FormatException($"Unexpected git log record: {text}");

        var parents = fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return new CommitInfo(
            fields[0],
            parents,
            new GitSignature(fields[2], fields[3], ParseDate(fields[4])),
            new GitSignature(fields[5], fields[6], ParseDate(fields[7])),
            fields[8],
            !string.IsNullOrWhiteSpace(fields[9])
        );
    }

    private static DateTimeOffset ParseDate(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.None);
}
