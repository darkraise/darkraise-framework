using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Rebase;

public static class GitInteractiveRebase
{
    // git hands the to-do list, then every reword or squash message, to the runner's editor bridge; the host edits
    // them with RebaseTodo. A declined or empty to-do list aborts before anything changes; an "edit" or "break" item,
    // or a conflict, leaves the rebase in progress for the host to continue, skip or abort.
    public static Task<GitOperationResult> StartAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string upstream,
        bool autoStash,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, StartArguments(upstream, autoStash), cancellationToken);

    // The command StartAsync runs.
    public static IReadOnlyList<string> StartArguments(string upstream, bool autoStash)
    {
        ArgumentException.ThrowIfNullOrEmpty(upstream);
        return ["rebase", "--interactive", autoStash ? "--autostash" : "--no-autostash", "--end-of-options", upstream];
    }

    // Resumes after a stop (a conflict the host resolved, an "edit" or "break" item). The rest of the to-do list may
    // still reword or squash, so this run opts in to the editor bridge too.
    public static Task<GitOperationResult> ContinueAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, ["rebase", "--continue"], cancellationToken);

    // Drops the commit the rebase stopped on (a conflict, an "edit" item) and goes on with the rest of the to-do list,
    // which may still reword or squash, so this run opts in to the editor bridge too.
    public static Task<GitOperationResult> SkipAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, ["rebase", "--skip"], cancellationToken);

    private static async Task<GitOperationResult> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        if (string.IsNullOrEmpty(runner.Options.EditorExecutable) || string.IsNullOrEmpty(runner.Options.EditorPipeName))
        {
            throw new InvalidOperationException(
                "An interactive rebase needs the runner's editor bridge (GitRunnerOptions.EditorExecutable and EditorPipeName)."
            );
        }

        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false, UseEditor = true },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }
}
