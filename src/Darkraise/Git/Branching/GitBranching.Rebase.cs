using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Branching;

public static partial class GitBranching
{
    // Replays the commits after Upstream onto Onto (Upstream itself when null). AutoStash false refuses a dirty work
    // tree, whatever rebase.autoStash says.
    public static Task<GitOperationResult> RebaseAsync(
        GitRunner runner,
        RepositoryLayout layout,
        RebaseRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrEmpty(request.Upstream);
        if (request.Onto is not null)
            ArgumentException.ThrowIfNullOrEmpty(request.Onto);

        var arguments = new List<string> { "rebase", request.AutoStash ? "--autostash" : "--no-autostash" };
        if (request.Onto is { } onto)
        {
            arguments.Add("--onto");
            arguments.Add(onto);
        }
        arguments.Add("--end-of-options");
        arguments.Add(request.Upstream);
        return WriteAsync(runner, layout, arguments, cancellationToken);
    }

    public static Task<GitOperationResult> ResetAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string target,
        ResetMode mode,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(target);
        var flag = mode switch
        {
            ResetMode.Soft => "--soft",
            ResetMode.Mixed => "--mixed",
            ResetMode.Hard => "--hard",
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
        // The trailing "--" keeps a target that is also a file name from being read as a path.
        return WriteAsync(runner, layout, ["reset", "-q", flag, "--end-of-options", target, "--"], cancellationToken);
    }
}
