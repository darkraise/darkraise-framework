using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Log;

public static class GitCommitDetails
{
    public static async Task<CommitDetails> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CommitInfo commit,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(commit);

        var directory = layout.CommandDirectory;
        var message = await runner
            .RunAsync(
                new GitInvocation(directory, ["show", "-s", "--no-show-signature", "--format=%B", commit.Sha]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!message.Success)
            throw new GitCommandException(message);

        string[] diffArguments =
            commit.Parents.Count == 0
                ? ["diff-tree", "-r", "-z", "--no-commit-id", "--name-status", "-M", "--root", commit.Sha]
                : ["diff-tree", "-r", "-z", "--name-status", "-M", commit.Parents[0], commit.Sha];
        var diff = await runner.RunAsync(new GitInvocation(directory, diffArguments), cancellationToken).ConfigureAwait(false);
        if (!diff.Success)
            throw new GitCommandException(diff);

        return new CommitDetails(commit.Sha, message.OutputText.TrimEnd('\n'), NameStatusParser.Parse(diff.StandardOutput));
    }
}

internal static class NameStatusParser
{
    internal static IReadOnlyList<FileChange> Parse(ReadOnlySpan<byte> output)
    {
        var tokens = Encoding.UTF8.GetString(output).Split('\0');
        var changes = new List<FileChange>();
        var index = 0;
        while (index < tokens.Length)
        {
            var status = tokens[index++];
            if (status.Length == 0)
                continue;

            var kind = ToKind(status[0]);
            int? similarity =
                status.Length > 1
                && int.TryParse(status.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var score)
                    ? score
                    : null;

            if (kind is ChangeKind.Renamed or ChangeKind.Copied)
            {
                if (index + 1 >= tokens.Length)
                    break;
                changes.Add(new FileChange(kind, tokens[index + 1], tokens[index], similarity));
                index += 2;
            }
            else
            {
                if (index >= tokens.Length)
                    break;
                changes.Add(new FileChange(kind, tokens[index], null, similarity));
                index += 1;
            }
        }

        return changes;
    }

    private static ChangeKind ToKind(char status) =>
        status switch
        {
            'A' => ChangeKind.Added,
            'M' => ChangeKind.Modified,
            'D' => ChangeKind.Deleted,
            'R' => ChangeKind.Renamed,
            'C' => ChangeKind.Copied,
            'T' => ChangeKind.TypeChanged,
            'U' => ChangeKind.Unmerged,
            _ => ChangeKind.Unknown,
        };
}
