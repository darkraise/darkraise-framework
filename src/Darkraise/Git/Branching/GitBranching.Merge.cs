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
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrEmpty(request.Source);
        if (request.Squash && request.Message is not null)
            throw new ArgumentException("git ignores a merge message with Squash; commit the squash instead.", nameof(request));

        var arguments = new List<string> { "merge" };
        if (request.FastForward == MergeFastForward.Only)
            arguments.Add("--ff-only");
        else if (request.FastForward == MergeFastForward.Never)
            arguments.Add("--no-ff");
        if (request.Squash)
            arguments.Add("--squash");
        if (request.NoCommit)
            arguments.Add("--no-commit");

        // merge -F does not read stdin ("could not read file '-'"), so the message goes through a temporary file
        // rather than the command line.
        string? messageFile = null;
        try
        {
            if (request.Message is { } message)
            {
                messageFile = Path.Combine(Path.GetTempPath(), $"darkraise-merge-{Guid.NewGuid():N}.txt");
                await File.WriteAllBytesAsync(messageFile, GitCommits.EncodeMessage(message), cancellationToken)
                    .ConfigureAwait(false);
                arguments.Add("-F");
                arguments.Add(messageFile);
            }
            else
            {
                arguments.Add("--no-edit");
            }
            arguments.Add("--end-of-options");
            arguments.Add(request.Source);
            return await WriteAsync(runner, layout, arguments, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (messageFile is not null)
                File.Delete(messageFile);
        }
    }
}
