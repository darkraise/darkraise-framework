using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Branching;

public enum ResetMode
{
    Soft,
    Mixed,
    Hard,
}

public enum MergeFastForward
{
    Default,
    Only,
    Never,
}

// Target is a branch name, or with Detach any revision. NewBranch creates that branch at Target and switches to it;
// Track then records Target as its upstream. Force discards local changes that would block the switch.
public sealed record CheckoutRequest(string Target)
{
    public bool Detach { get; init; }

    public string? NewBranch { get; init; }

    public bool Track { get; init; }

    public bool Force { get; init; }
}

public sealed record MergeRequest(string Source)
{
    public MergeFastForward FastForward { get; init; }

    public bool Squash { get; init; }

    public bool NoCommit { get; init; }

    public string? Message { get; init; }
}

public sealed record RebaseRequest(string Upstream)
{
    public string? Onto { get; init; }

    public bool AutoStash { get; init; }
}

// Branch, tag, merge, rebase, pick, reset and sequencer commands. Every method runs one git write in the work tree
// and returns the classified result; a refusal (local changes in the way, a missing ref) is a failed result, never
// an exception. Names and revisions follow --end-of-options, so a value starting with '-' is never read as an option.
public static partial class GitBranching
{
    public static Task<GitOperationResult> CheckoutAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CheckoutRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrEmpty(request.Target);
        if (request.NewBranch is not null)
            ArgumentException.ThrowIfNullOrEmpty(request.NewBranch);
        if (request.Detach && request.NewBranch is not null)
            throw new ArgumentException("A detached checkout cannot also create a branch.", nameof(request));
        if (request.Track && request.NewBranch is null)
            throw new ArgumentException("Track needs NewBranch: only a new branch gets an upstream here.", nameof(request));

        // switch, not checkout: it never treats the target as a path, and --no-guess stops it from quietly creating
        // a local branch for a remote one, so the caller says what it wants.
        var arguments = new List<string> { "switch", "--no-guess" };
        if (request.Force)
            arguments.Add("--discard-changes");
        if (request.NewBranch is { } newBranch)
        {
            arguments.Add("-c");
            arguments.Add(newBranch);
            arguments.Add(request.Track ? "--track" : "--no-track");
        }
        else if (request.Detach)
        {
            arguments.Add("--detach");
        }
        arguments.Add("--end-of-options");
        arguments.Add(request.Target);
        return WriteAsync(runner, layout, arguments, cancellationToken);
    }

    private static Task<GitOperationResult> WriteAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    ) => WriteAsync(runner, layout, arguments, null, cancellationToken);

    private static async Task<GitOperationResult> WriteAsync(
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
