using Darkraise.Git.Commits;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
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
                ["switch", "-c", prefix + name, "--end-of-options", source],
                null,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    // Merges <prefix><name> into its targets, tags main for a release or hotfix, deletes the branch unless keepBranch,
    // and leaves develop checked out. tagMessage is the annotated tag's message (the tag name when null) and is
    // ignored for features. A step already done is skipped, so after a conflict the host resolves and commits the
    // merge, then calls FinishAsync again. Refused while the work tree has tracked changes or a conflict.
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
        ArgumentException.ThrowIfNullOrEmpty(name);
        var config = await RequireConfigAsync(runner, layout, cancellationToken).ConfigureAwait(false);
        var branch = Prefix(config, kind) + name;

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
            var tagged = await ResolveAsync(runner, layout, versionTag + "^{commit}", cancellationToken).ConfigureAwait(false);
            var mainTip = await ResolveAsync(runner, layout, "refs/heads/" + config.Main, cancellationToken)
                .ConfigureAwait(false);
            if (
                tagged != mainTip
                || !await IsAncestorAsync(runner, layout, branch, config.Main, cancellationToken).ConfigureAwait(false)
            )
                return Refusal($"The tag '{versionTag}' already exists on another commit.");
        }

        string[] targets = kind == FlowBranchKind.Feature ? [config.Develop] : [config.Main, config.Develop];
        GitOperationResult? last = null;
        foreach (var target in targets)
        {
            last = await WriteAsync(runner, layout, ["switch", "--no-guess", target], null, cancellationToken)
                .ConfigureAwait(false);
            if (!last.Success)
                return last;

            var merged = await IsAncestorAsync(runner, layout, branch, target, cancellationToken).ConfigureAwait(false);
            if (!merged)
            {
                var fastForward =
                    kind == FlowBranchKind.Feature
                    && await CountAsync(runner, layout, target + ".." + branch, cancellationToken).ConfigureAwait(false) == 1;
                last = await WriteAsync(
                        runner,
                        layout,
                        ["merge", fastForward ? "--ff" : "--no-ff", "--no-edit", "--end-of-options", branch],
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
                            ["tag", "-a", "-F", "-", "--end-of-options", versionTag, config.Main],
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
            last = await WriteAsync(runner, layout, ["branch", "-d", "--end-of-options", branch], null, cancellationToken)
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
