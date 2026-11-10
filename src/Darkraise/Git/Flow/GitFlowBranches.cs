using System.Text;
using Darkraise.Git.Commits;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Listing;
using Darkraise.Git.State;
using Darkraise.Git.Status;

namespace Darkraise.Git.Flow;

// Classic git-flow (nvie): features branch from develop and finish into develop; releases branch from develop,
// hotfixes from main, and both finish with a --no-ff merge into main, a version tag on main and a --no-ff merge into
// develop. Only one release and one hotfix branch may exist at a time.
public static partial class GitFlow
{
    // Creates <prefix><name> from its base and checks it out. Throws InvalidOperationException when git-flow is not
    // initialized.
    public static async Task<GitOperationResult> StartAsync(
        GitRunner runner,
        RepositoryLayout layout,
        FlowBranchKind kind,
        string name,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrEmpty(name);
        var config = await RequireConfigAsync(runner, layout, cancellationToken).ConfigureAwait(false);
        var prefix = Prefix(config, kind);

        if (kind != FlowBranchKind.Feature)
        {
            var existing = await BranchesWithPrefixAsync(runner, layout, prefix, cancellationToken).ConfigureAwait(false);
            if (existing.Count > 0)
                return Refusal($"There is already a {Noun(kind)} branch '{existing[0]}'; finish it first.");
        }

        var source = kind == FlowBranchKind.Hotfix ? config.Main : config.Develop;
        return await WriteAsync(
                runner,
                layout,
                ["switch", "-c", prefix + name, "--end-of-options", "refs/heads/" + source],
                null,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    // Merges <prefix><name> into its targets, tags main for a release or hotfix, deletes the branch unless keepBranch,
    // and leaves develop checked out. tagMessage is the annotated tag's message (the tag name when null) and is
    // ignored for features. A step already done is skipped, so after a conflict the host resolves and commits the
    // merge, then calls FinishAsync again. Refused while the work tree has tracked changes or a conflict. Refused before
    // any change when a target, or the branch unless keepBranch, is checked out in another worktree or is being
    // rebased or bisected there. Branches are named to git as refs/heads/<name>: a tag of the same name (a version
    // tag prefix equal to the release prefix makes one) would win over the short name.
    public static async Task<GitOperationResult> FinishAsync(
        GitRunner runner,
        RepositoryLayout layout,
        FlowBranchKind kind,
        string name,
        bool keepBranch,
        string? tagMessage,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrEmpty(name);
        var config = await RequireConfigAsync(runner, layout, cancellationToken).ConfigureAwait(false);
        var branch = Prefix(config, kind) + name;
        var branchRef = "refs/heads/" + branch;
        var mainRef = "refs/heads/" + config.Main;

        var status = await GitStatus
            .ReadAsync(runner, layout, new StatusOptions { IncludeUntracked = false }, cancellationToken)
            .ConfigureAwait(false);
        if (status.Entries.Count > 0)
            return Refusal($"Commit or stash your changes before finishing '{branch}'.");
        if (!await BranchExistsAsync(runner, layout, branch, cancellationToken).ConfigureAwait(false))
            return Refusal($"The branch '{branch}' does not exist.");

        // A version tag that already exists is reused only by a resumed finish, where it sits on main's merge of this
        // branch; anywhere else it would label the wrong commit, so nothing is changed.
        var versionTag = config.VersionTagPrefix + name;
        if (
            kind != FlowBranchKind.Feature
            && await TagExistsAsync(runner, layout, versionTag, cancellationToken).ConfigureAwait(false)
        )
        {
            var tagged = await ResolveAsync(runner, layout, "refs/tags/" + versionTag + "^{commit}", cancellationToken)
                .ConfigureAwait(false);
            var mainTip = await ResolveAsync(runner, layout, mainRef, cancellationToken).ConfigureAwait(false);
            if (
                tagged != mainTip
                || !await IsAncestorAsync(runner, layout, branchRef, mainRef, cancellationToken).ConfigureAwait(false)
            )
                return Refusal($"The tag '{versionTag}' already exists on another commit.");
        }

        string[] targets = kind == FlowBranchKind.Feature ? [config.Develop] : [config.Main, config.Develop];
        // switch refuses a branch another worktree has checked out, and so does the branch delete; found only then,
        // the finish would stop after its first merge.
        string[] needed = keepBranch ? targets : [.. targets, branch];
        if (await CheckedOutElsewhereAsync(runner, layout, needed, cancellationToken).ConfigureAwait(false) is { } elsewhere)
        {
            return Refusal(
                elsewhere.Operation switch
                {
                    OperationKind.Rebase =>
                        $"The worktree at '{elsewhere.Path}' is in the middle of a rebase of the branch '{elsewhere.Branch}'; finish or abort that rebase first.",
                    OperationKind.Bisect =>
                        $"The worktree at '{elsewhere.Path}' is in the middle of a bisect started from the branch '{elsewhere.Branch}'; finish or abort that bisect first.",
                    _ =>
                        $"The branch '{elsewhere.Branch}' is checked out in the worktree at '{elsewhere.Path}'; switch that worktree to another branch first.",
                }
            );
        }
        GitOperationResult? last = null;
        foreach (var target in targets)
        {
            last = await WriteAsync(runner, layout, ["switch", "--no-guess", "--end-of-options", target], null, cancellationToken)
                .ConfigureAwait(false);
            if (!last.Success)
                return last;

            var targetRef = "refs/heads/" + target;
            var merged = await IsAncestorAsync(runner, layout, branchRef, targetRef, cancellationToken).ConfigureAwait(false);
            if (!merged)
            {
                var fastForward =
                    kind == FlowBranchKind.Feature
                    && await CountAsync(runner, layout, targetRef + ".." + branchRef, cancellationToken).ConfigureAwait(false)
                        == 1;
                var message = await MergeMessageAsync(runner, layout, branch, cancellationToken).ConfigureAwait(false);
                last = await WriteAsync(
                        runner,
                        layout,
                        [
                            "merge",
                            fastForward ? "--ff" : "--no-ff",
                            "--no-edit",
                            "--no-log",
                            "-m",
                            message,
                            "--end-of-options",
                            branchRef,
                        ],
                        null,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                if (!last.Success)
                    return last;
            }

            if (target == config.Main)
            {
                if (!await TagExistsAsync(runner, layout, versionTag, cancellationToken).ConfigureAwait(false))
                {
                    last = await WriteAsync(
                            runner,
                            layout,
                            ["tag", "-a", "-F", "-", "--end-of-options", versionTag, mainRef],
                            GitCommits.EncodeMessage(tagMessage ?? versionTag),
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    if (!last.Success)
                        return last;
                }
            }
        }

        if (!keepBranch)
        {
            // -D: every target holds the branch by now, and -d would still refuse while the branch's upstream is behind.
            last = await WriteAsync(runner, layout, ["branch", "-D", "--end-of-options", branch], null, cancellationToken)
                .ConfigureAwait(false);
        }
        return last!;
    }

    private static async Task<FlowConfig> RequireConfigAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken
    ) =>
        await ReadConfigAsync(runner, layout, cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException("git-flow is not initialized in this repository.");

    private static string Prefix(FlowConfig config, FlowBranchKind kind) =>
        kind switch
        {
            FlowBranchKind.Feature => config.FeaturePrefix,
            FlowBranchKind.Release => config.ReleasePrefix,
            FlowBranchKind.Hotfix => config.HotfixPrefix,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    private static string Noun(FlowBranchKind kind) => kind == FlowBranchKind.Release ? "release" : "hotfix";

    // Filtered here rather than with a for-each-ref pattern, which matches a prefix only up to a slash.
    private static async Task<IReadOnlyList<string>> BranchesWithPrefixAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string prefix,
        CancellationToken cancellationToken
    )
    {
        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["for-each-ref", "--format=%(refname)", "refs/heads/"]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!run.Success)
            throw new GitCommandException(run);
        return run
            .OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(reference => reference.StartsWith("refs/heads/" + prefix, StringComparison.Ordinal))
            .Select(reference => reference["refs/heads/".Length..])
            .ToArray();
    }

    // The first of branches that a worktree other than this one has checked out, or is rebasing or bisecting from,
    // with that worktree's path and the operation (None when the branch is simply checked out).
    private static async Task<(string Branch, string Path, OperationKind Operation)?> CheckedOutElsewhereAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> branches,
        CancellationToken cancellationToken
    )
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(layout.CommandDirectory));
        var worktrees = await GitListing.WorktreesAsync(runner, layout, cancellationToken).ConfigureAwait(false);
        var others = new List<(WorktreeInfo Worktree, (OperationKind Kind, string Branch)? Operation)>();
        foreach (var worktree in worktrees)
        {
            if (!string.Equals(worktree.Path, current, comparison))
                others.Add((worktree, await OperationAsync(runner, worktree.Path, cancellationToken).ConfigureAwait(false)));
        }
        foreach (var branch in branches)
        {
            foreach (var (worktree, operation) in others)
            {
                if (worktree.Branch == branch)
                    return (branch, worktree.Path, OperationKind.None);
                if (operation?.Branch == branch)
                    return (branch, worktree.Path, operation.Value.Kind);
            }
        }
        return null;
    }

    // A rebase or a bisect detaches the worktree's HEAD, yet git still refuses to check out or delete the branch it
    // started from. Null when the worktree cannot be opened, as when its directory is gone.
    private static async Task<(OperationKind Kind, string Branch)?> OperationAsync(
        GitRunner runner,
        string path,
        CancellationToken cancellationToken
    )
    {
        var open = await RepositoryLocator.OpenAsync(runner, path, cancellationToken).ConfigureAwait(false);
        if (!open.Success)
            return null;
        var operation = OperationStateReader.Read(open.Layout);
        return operation is { Kind: OperationKind.Rebase or OperationKind.Bisect, HeadName: { } headName }
            ? (operation.Kind, headName)
            : null;
    }

    private static async Task<bool> IsAncestorAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string ancestor,
        string descendant,
        CancellationToken cancellationToken
    )
    {
        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["merge-base", "--is-ancestor", ancestor, descendant]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (run.ExitCode is not (0 or 1))
            throw new GitCommandException(run);
        return run.Success;
    }

    private static async Task<int> CountAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string range,
        CancellationToken cancellationToken
    )
    {
        var run = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, ["rev-list", "--count", range]), cancellationToken)
            .ConfigureAwait(false);
        if (!run.Success)
            throw new GitCommandException(run);
        return int.Parse(run.OutputText.Trim(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<string> ResolveAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string revision,
        CancellationToken cancellationToken
    )
    {
        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["rev-parse", "--verify", "--end-of-options", revision]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!run.Success)
            throw new GitCommandException(run);
        return run.OutputText.Trim();
    }

    // A merge of refs/heads/<name> would be titled "Merge branch 'refs/heads/<name>'", so the message is the one git
    // writes for the short name, from git's own formatter (merge.log and merge.suppressDest apply); the formatter
    // adds "By"/"Via" comment lines that a plain merge leaves out, which stripspace removes. The merge then runs with
    // --no-log so the log is not appended twice.
    private static async Task<string> MergeMessageAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string branch,
        CancellationToken cancellationToken
    )
    {
        var tip = await ResolveAsync(runner, layout, "refs/heads/" + branch, cancellationToken).ConfigureAwait(false);
        var formatted = await FilterAsync(
                runner,
                layout,
                ["fmt-merge-msg"],
                $"{tip}\t\tbranch '{branch}' of .\n",
                cancellationToken
            )
            .ConfigureAwait(false);
        return await FilterAsync(runner, layout, ["stripspace", "--strip-comments"], formatted, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<string> FilterAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        string input,
        CancellationToken cancellationToken
    )
    {
        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, arguments) { StandardInput = Encoding.UTF8.GetBytes(input) },
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!run.Success)
            throw new GitCommandException(run);
        return run.OutputText;
    }

    private static async Task<bool> TagExistsAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string tag,
        CancellationToken cancellationToken
    )
    {
        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["rev-parse", "-q", "--verify", "refs/tags/" + tag]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (run.ExitCode is not (0 or 1))
            throw new GitCommandException(run);
        return run.Success;
    }
}
