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
        var (arguments, input) = Push(request);
        return GitWrite.RunAsync(runner, layout, arguments, input, cancellationToken);
    }

    // The command PushAsync runs for request. Paths are literal pathspecs; a long list goes to git on stdin
    // (PathspecArguments), and then the arguments name only that input.
    public static IReadOnlyList<string> Arguments(StashRequest request) => Push(request).Arguments;

    private static (List<string> Arguments, ReadOnlyMemory<byte>? Input) Push(StashRequest request)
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
        return (arguments, input);
    }

    // restoreIndex also restores what was staged when the stash was made (--index).
    public static Task<GitOperationResult> ApplyAsync(
        GitRunner runner,
        RepositoryLayout layout,
        int index,
        bool restoreIndex,
        CancellationToken cancellationToken = default
    ) => GitWrite.RunAsync(runner, layout, ApplyArguments(index, restoreIndex), null, cancellationToken);

    // The command ApplyAsync runs.
    public static IReadOnlyList<string> ApplyArguments(int index, bool restoreIndex)
    {
        var selector = Selector(index);
        return restoreIndex ? ["stash", "apply", "--index", selector] : ["stash", "apply", selector];
    }

    // Applies then drops the entry; on a conflict git keeps the entry.
    public static Task<GitOperationResult> PopAsync(
        GitRunner runner,
        RepositoryLayout layout,
        int index,
        CancellationToken cancellationToken = default
    ) => GitWrite.RunAsync(runner, layout, PopArguments(index), null, cancellationToken);

    // The command PopAsync runs.
    public static IReadOnlyList<string> PopArguments(int index) => ["stash", "pop", Selector(index)];

    // DroppedSha is the stash commit git reports dropping ("Dropped stash@{0} (<sha>)"), so the host can restore it
    // with `git stash store`; null when git refused.
    public static async Task<(GitOperationResult Result, string? DroppedSha)> DropAsync(
        GitRunner runner,
        RepositoryLayout layout,
        int index,
        CancellationToken cancellationToken = default
    )
    {
        var result = await GitWrite.RunAsync(runner, layout, DropArguments(index), null, cancellationToken).ConfigureAwait(false);
        if (!result.Success)
            return (result, null);
        var match = DroppedLine().Match(result.Run.OutputText);
        return (result, match.Success ? match.Groups[1].Value : null);
    }

    // The command DropAsync runs.
    public static IReadOnlyList<string> DropArguments(int index) => ["stash", "drop", Selector(index)];

    // Creates branchName at the commit the stash was made on, checks it out, applies the stash with its index and
    // drops it.
    public static Task<GitOperationResult> BranchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        int index,
        string branchName,
        CancellationToken cancellationToken = default
    ) => GitWrite.RunAsync(runner, layout, BranchArguments(index, branchName), null, cancellationToken);

    // The command BranchAsync runs.
    public static IReadOnlyList<string> BranchArguments(int index, string branchName)
    {
        ArgumentException.ThrowIfNullOrEmpty(branchName);
        return ["stash", "branch", "--end-of-options", branchName, Selector(index)];
    }

    private static string Selector(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return "stash@{" + index.ToString(CultureInfo.InvariantCulture) + "}";
    }

    [GeneratedRegex(@"^Dropped [^\n]* \(([0-9a-f]{40}|[0-9a-f]{64})\)$", RegexOptions.Multiline)]
    private static partial Regex DroppedLine();
}
