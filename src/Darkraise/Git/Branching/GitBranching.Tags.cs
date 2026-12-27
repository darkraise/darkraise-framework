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
        var arguments = CreateTagArguments(name, target, message);
        return message is null
            ? WriteAsync(runner, layout, arguments, cancellationToken)
            : WriteAsync(runner, layout, arguments, GitCommits.EncodeMessage(message), cancellationToken);
    }

    // The command CreateTagAsync runs; an annotated tag's message goes to git on stdin.
    public static IReadOnlyList<string> CreateTagArguments(string name, string target, string? message)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentException.ThrowIfNullOrEmpty(target);
        return message is null
            ? ["tag", "--no-sign", "--end-of-options", name, target]
            : ["tag", "-a", "--cleanup=whitespace", "-F", "-", "--end-of-options", name, target];
    }

    public static Task<GitOperationResult> DeleteTagAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string name,
        CancellationToken cancellationToken = default
    ) => WriteAsync(runner, layout, DeleteTagArguments(name), cancellationToken);

    // The command DeleteTagAsync runs.
    public static IReadOnlyList<string> DeleteTagArguments(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return ["tag", "-d", "--end-of-options", name];
    }

    public static Task<GitOperationResult> PushTagAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string remote,
        string name,
        CancellationToken cancellationToken = default
    ) => WriteAsync(runner, layout, PushTagArguments(remote, name), cancellationToken);

    // The command PushTagAsync runs.
    public static IReadOnlyList<string> PushTagArguments(string remote, string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(remote);
        ArgumentException.ThrowIfNullOrEmpty(name);
        var reference = "refs/tags/" + name;
        return ["push", "--end-of-options", remote, reference + ":" + reference];
    }
}
