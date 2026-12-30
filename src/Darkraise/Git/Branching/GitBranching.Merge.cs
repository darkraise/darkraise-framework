using Darkraise.Git.Commits;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Branching;

public static partial class GitBranching
{
    // FastForward Default follows merge.ff. NoCommit stops a real merge before its commit, but git still
    // fast-forwards when it can: pass FastForward Never to always stop. Squash stages the combined changes and
    // never commits or records a merge in progress; git ignores a message then, so one is refused.
    public static async Task<GitOperationResult> MergeAsync(
        GitRunner runner,
        RepositoryLayout layout,
        MergeRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ThrowIfInvalid(request);

        // merge -F does not read stdin ("could not read file '-'"), so the message goes through a file, in a directory
        // only this user can read (CreateTempSubdirectory creates it with mode 0700 on Unix).
        string? messageDirectory = null;
        try
        {
            string? messageFile = null;
            if (request.Message is { } message)
            {
                messageDirectory = Directory.CreateTempSubdirectory("darkraise-merge-").FullName;
                messageFile = Path.Combine(messageDirectory, "message.txt");
                await File.WriteAllBytesAsync(messageFile, GitCommits.EncodeMessage(message), cancellationToken)
                    .ConfigureAwait(false);
            }
            return await WriteAsync(runner, layout, Arguments(request, messageFile), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (messageDirectory is not null)
            {
                try
                {
                    Directory.Delete(messageDirectory, recursive: true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // A scanner or indexer holding the file must not turn a finished merge into a failure.
                }
            }
        }
    }

    // The command MergeAsync runs for request. A request with a Message is refused: MergeAsync passes the message as
    // "-F <file>" in a temporary file it writes, whose path is known only when it runs.
    public static IReadOnlyList<string> Arguments(MergeRequest request)
    {
        ThrowIfInvalid(request);
        if (request.Message is not null)
            throw new ArgumentException("The message goes through a temporary file MergeAsync writes.", nameof(request));
        return Arguments(request, null);
    }

    private static List<string> Arguments(MergeRequest request, string? messageFile)
    {
        var arguments = new List<string> { "merge" };
        if (request.FastForward == MergeFastForward.Only)
            arguments.Add("--ff-only");
        else if (request.FastForward == MergeFastForward.Never)
            arguments.Add("--no-ff");
        if (request.Squash)
            arguments.Add("--squash");
        if (request.NoCommit)
            arguments.Add("--no-commit");
        if (messageFile is not null)
        {
            arguments.Add("-F");
            arguments.Add(messageFile);
        }
        else
        {
            arguments.Add("--no-edit");
        }
        arguments.Add("--end-of-options");
        arguments.Add(request.Source);
        return arguments;
    }

    private static void ThrowIfInvalid(MergeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrEmpty(request.Source);
        if (request.Squash && request.Message is not null)
            throw new ArgumentException("git ignores a merge message with Squash; commit the squash instead.", nameof(request));
    }
}
