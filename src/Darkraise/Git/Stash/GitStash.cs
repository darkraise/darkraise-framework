using System.Globalization;
using System.Text.RegularExpressions;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Stash;

// Paths limits the stash to those paths. IncludeUntracked also stashes untracked files; KeepIndex leaves the
// staged changes in place after stashing them; Staged stashes only the staged changes (git refuses it together
// with IncludeUntracked).
public sealed record StashRequest
{
    public string? Message { get; init; }

    public IReadOnlyList<string> Paths { get; init; } = [];

    public bool IncludeUntracked { get; init; }

    public bool KeepIndex { get; init; }

    public bool Staged { get; init; }
}

// Stash entries are addressed by their index in `stash list` (0 is the newest), as GitListing.StashesAsync reports
// them. A push with nothing to stash succeeds and stores nothing (git prints "No local changes to save").
public static partial class GitStash
{
    public static Task<GitOperationResult> PushAsync(
        GitRunner runner,
        RepositoryLayout layout,
        StashRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Paths);

        // stash push has no -F, so the message is an argument; stash messages are one line.
        var arguments = new List<string> { "stash", "push" };
        if (request.Message is { } message)
        {
            arguments.Add("-m");
            arguments.Add(message);
        }
        if (request.IncludeUntracked)
            arguments.Add("--include-untracked");
        if (request.KeepIndex)
            arguments.Add("--keep-index");
        if (request.Staged)
            arguments.Add("--staged");

        ReadOnlyMemory<byte>? input = null;
        if (request.Paths.Count > 0)
        {
            var pathspec = PathspecArguments.Build(request.Paths);
            arguments.AddRange(pathspec.Arguments);
            input = pathspec.StandardInput;
        }
        return WriteAsync(runner, layout, arguments, input, cancellationToken);
    }

    // restoreIndex also restores what was staged when the stash was made (--index).
    public static Task<GitOperationResult> ApplyAsync(
        GitRunner runner,
        RepositoryLayout layout,
        int index,
        bool restoreIndex,
        CancellationToken cancellationToken = default
    )
    {
        var selector = Selector(index);
        string[] arguments = restoreIndex ? ["stash", "apply", "--index", selector] : ["stash", "apply", selector];
        return WriteAsync(runner, layout, arguments, null, cancellationToken);
    }

    // Applies then drops the entry; on a conflict git keeps the entry.
    public static Task<GitOperationResult> PopAsync(
        GitRunner runner,
        RepositoryLayout layout,
        int index,
        CancellationToken cancellationToken = default
    ) => WriteAsync(runner, layout, ["stash", "pop", Selector(index)], null, cancellationToken);

    // DroppedSha is the stash commit git reports dropping ("Dropped stash@{0} (<sha>)"), so the host can restore it
    // with `git stash store`; null when git refused.
    public static async Task<(GitOperationResult Result, string? DroppedSha)> DropAsync(
        GitRunner runner,
        RepositoryLayout layout,
        int index,
        CancellationToken cancellationToken = default
    )
    {
        var result = await WriteAsync(runner, layout, ["stash", "drop", Selector(index)], null, cancellationToken)
            .ConfigureAwait(false);
        if (!result.Success)
            return (result, null);
        var match = DroppedLine().Match(result.Run.OutputText);
        return (result, match.Success ? match.Groups[1].Value : null);
    }

    // Creates branchName at the commit the stash was made on, checks it out, applies the stash with its index and
    // drops it.
    public static Task<GitOperationResult> BranchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        int index,
        string branchName,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(branchName);
        return WriteAsync(
            runner,
            layout,
            ["stash", "branch", "--end-of-options", branchName, Selector(index)],
            null,
            cancellationToken
        );
    }

    private static string Selector(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return "stash@{" + index.ToString(CultureInfo.InvariantCulture) + "}";
    }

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

    [GeneratedRegex(@"^Dropped [^\n]* \(([0-9a-f]{40}|[0-9a-f]{64})\)$", RegexOptions.Multiline)]
    private static partial Regex DroppedLine();
}
