using Darkraise.Git.Commits;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Branching;

public static partial class GitBranching
{
    // A null message makes a lightweight tag; any other message an annotated one, read from stdin. git's tag
    // cleanup would strip '#' lines from -F input, which commits keep, so the cleanup is set to whitespace.
    // tag.gpgSign=true would turn a lightweight tag into a signed annotated one needing a message, so it is switched off.
    public static Task<GitOperationResult> CreateTagAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string name,
        string target,
        string? message,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentException.ThrowIfNullOrEmpty(target);

        if (message is null)
            return WriteAsync(runner, layout, ["tag", "--no-sign", "--end-of-options", name, target], cancellationToken);
        return WriteAsync(
            runner,
            layout,
            ["tag", "-a", "--cleanup=whitespace", "-F", "-", "--end-of-options", name, target],
            GitCommits.EncodeMessage(message),
            cancellationToken
        );
    }

    public static Task<GitOperationResult> DeleteTagAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string name,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return WriteAsync(runner, layout, ["tag", "-d", "--end-of-options", name], cancellationToken);
    }

    public static Task<GitOperationResult> PushTagAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string remote,
        string name,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(remote);
        ArgumentException.ThrowIfNullOrEmpty(name);
        var reference = "refs/tags/" + name;
        return WriteAsync(runner, layout, ["push", "--end-of-options", remote, reference + ":" + reference], cancellationToken);
    }
}
