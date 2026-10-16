using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Log;

public static class GitLog
{
    // One field per line; %s never contains a newline, so the subject is always the ninth line.
    internal const string Format = "%H%n%P%n%aN%n%aE%n%aI%n%cN%n%cE%n%cI%n%s";

    public static async IAsyncEnumerable<CommitInfo> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(query);

        if (query.Revisions.Count == 0)
            yield break;

        var arguments = new List<string> { "log", "--topo-order", "--no-show-signature", "-z", "--format=" + Format };
        if (query.MaxCount is { } maxCount)
            arguments.Add("--max-count=" + maxCount.ToString(CultureInfo.InvariantCulture));
        arguments.AddRange(query.Revisions);
        arguments.Add("--");

        var process = runner.Start(new GitInvocation(layout.CommandDirectory, arguments), cancellationToken);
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
}

internal static class CommitParser
{
    internal static CommitInfo Parse(byte[] record)
    {
        var text = Encoding.UTF8.GetString(record).TrimStart('\n');
        var fields = text.Split('\n', 9);
        if (fields.Length < 9)
            throw new FormatException($"Unexpected git log record: {text}");

        var parents = fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return new CommitInfo(
            fields[0],
            parents,
            new GitSignature(fields[2], fields[3], ParseDate(fields[4])),
            new GitSignature(fields[5], fields[6], ParseDate(fields[7])),
            fields[8].TrimEnd('\n')
        );
    }

    private static DateTimeOffset ParseDate(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.None);
}
