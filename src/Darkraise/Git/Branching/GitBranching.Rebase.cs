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
    ) => WriteAsync(runner, layout, Arguments(request), cancellationToken);

    // The command RebaseAsync runs for request.
    public static IReadOnlyList<string> Arguments(RebaseRequest request)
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
        return arguments;
    }

    public static Task<GitOperationResult> ResetAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string target,
        ResetMode mode,
        CancellationToken cancellationToken = default
    ) => WriteAsync(runner, layout, ResetArguments(target, mode), cancellationToken);

    // The command ResetAsync runs.
    public static IReadOnlyList<string> ResetArguments(string target, ResetMode mode)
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
        return ["reset", "-q", flag, "--end-of-options", target, "--"];
    }
}
