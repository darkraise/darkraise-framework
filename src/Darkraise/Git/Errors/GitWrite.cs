using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Errors;

internal static class GitWrite
{
    internal static async Task<GitOperationResult> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte>? standardInput,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false, StandardInput = standardInput },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }
}
