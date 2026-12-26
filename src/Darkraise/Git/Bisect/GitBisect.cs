using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Bisect;

public enum BisectMark
{
    Good,
    Bad,
    Skip,
}

// Each step checks out the next commit to test; OperationStateReader reports Bisect until ResetAsync. git prints
// "<sha> is the first bad commit" on stdout once the answer is known (after 2.52: "is the first 'bad' commit").
// bisect has no --end-of-options, so a revision starting with '-' (which git would read as an option) is refused
// before git runs; the "--" after StartAsync's revisions only ends the revision list.
public static class GitBisect
{
    public static Task<GitOperationResult> StartAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string bad,
        string good,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, StartArguments(bad, good), cancellationToken);

    // The command StartAsync runs; it throws for the same revisions.
    public static IReadOnlyList<string> StartArguments(string bad, string good)
    {
        ThrowIfNotRevision(bad, nameof(bad));
        ThrowIfNotRevision(good, nameof(good));
        return ["bisect", "start", bad, good, "--"];
    }

    // Marks the commit checked out now, or revision when given.
    public static Task<GitOperationResult> MarkAsync(
        GitRunner runner,
        RepositoryLayout layout,
        BisectMark mark,
        string? revision = null,
        CancellationToken cancellationToken = default
    )
    {
        var term = mark switch
        {
            BisectMark.Good => "good",
            BisectMark.Bad => "bad",
            BisectMark.Skip => "skip",
            _ => throw new ArgumentOutOfRangeException(nameof(mark), mark, null),
        };
        if (revision is not null)
        {
            ThrowIfNotRevision(revision, nameof(revision));
        }
        string[] arguments = revision is null ? ["bisect", term] : ["bisect", term, revision];
        return RunAsync(runner, layout, arguments, cancellationToken);
    }

    // Ends the session and checks out the branch or commit bisect started from.
    public static Task<GitOperationResult> ResetAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, ["bisect", "reset"], cancellationToken);

    private static void ThrowIfNotRevision(string revision, string paramName)
    {
        ArgumentException.ThrowIfNullOrEmpty(revision, paramName);
        if (revision[0] == '-')
        {
            throw new ArgumentException("A revision must not start with '-'.", paramName);
        }
    }

    private static async Task<GitOperationResult> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        var run = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false }, cancellationToken)
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }
}
