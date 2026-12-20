using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Flow;

public enum FlowBranchKind
{
    Feature,
    Release,
    Hotfix,
}

// The settings git-flow keeps in gitflow.branch.master, gitflow.branch.develop and gitflow.prefix.feature,
// .release, .hotfix and .versiontag.
public sealed record FlowConfig(
    string Main,
    string Develop,
    string FeaturePrefix,
    string ReleasePrefix,
    string HotfixPrefix,
    string VersionTagPrefix
);

// git-flow's model implemented with plain git commands; the git-flow scripts are not needed.
public static partial class GitFlow
{
    private const string DefaultFeaturePrefix = "feature/";
    private const string DefaultReleasePrefix = "release/";
    private const string DefaultHotfixPrefix = "hotfix/";

    // Null until both branch names are configured in the repository's own config (a global gitflow key would make
    // every repository look initialized); a missing prefix takes git-flow's default. --local reads that one file, so
    // keys reached through include.* or config.worktree are not seen.
    public static async Task<FlowConfig?> ReadConfigAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        var run = await runner
            .RunAsync(
                new GitInvocation(
                    layout.CommandDirectory,
                    ["config", "--local", "-z", "--get-regexp", @"^gitflow\.(branch|prefix)\."]
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        // Exit code 1: no gitflow key at all.
        if (run.ExitCode == 1)
            return null;
        if (!run.Success)
            throw new GitCommandException(run);
        return ParseConfig(run.OutputText);
    }

    // "config -z --get-regexp" prints "<key>\n<value>\0"; git lowercases the key.
    internal static FlowConfig? ParseConfig(string output)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var newline = entry.IndexOf('\n');
            values[newline < 0 ? entry : entry[..newline]] = newline < 0 ? "" : entry[(newline + 1)..];
        }

        if (
            !values.TryGetValue("gitflow.branch.master", out var main)
            || !values.TryGetValue("gitflow.branch.develop", out var develop)
            || main.Length == 0
            || develop.Length == 0
        )
            return null;

        return new FlowConfig(
            main,
            develop,
            values.GetValueOrDefault("gitflow.prefix.feature", DefaultFeaturePrefix),
            values.GetValueOrDefault("gitflow.prefix.release", DefaultReleasePrefix),
            values.GetValueOrDefault("gitflow.prefix.hotfix", DefaultHotfixPrefix),
            values.GetValueOrDefault("gitflow.prefix.versiontag", "")
        );
    }

    // Writes the six keys to the repository's own config and creates the develop branch from main when it is
    // missing (without checking it out). Refused when the main branch does not exist.
    public static async Task<GitOperationResult> InitAsync(
        GitRunner runner,
        RepositoryLayout layout,
        FlowConfig config,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ThrowIfInvalid(config);

        if (!await BranchExistsAsync(runner, layout, config.Main, cancellationToken).ConfigureAwait(false))
            return Refusal($"The main branch '{config.Main}' does not exist.");
        var developExists = await BranchExistsAsync(runner, layout, config.Develop, cancellationToken).ConfigureAwait(false);

        GitOperationResult? last = null;
        foreach (var command in InitCommands(config, developExists))
        {
            last = await WriteAsync(runner, layout, command, null, cancellationToken).ConfigureAwait(false);
            if (!last.Success)
                return last;
        }
        return last!;
    }

    // The writes InitAsync runs, in order: the six keys, then the develop branch from main unless developExists.
    public static IReadOnlyList<IReadOnlyList<string>> InitCommands(FlowConfig config, bool developExists)
    {
        ThrowIfInvalid(config);
        var commands = new List<IReadOnlyList<string>>
        {
            new[] { "config", "--local", "gitflow.branch.master", config.Main },
            new[] { "config", "--local", "gitflow.branch.develop", config.Develop },
            new[] { "config", "--local", "gitflow.prefix.feature", config.FeaturePrefix },
            new[] { "config", "--local", "gitflow.prefix.release", config.ReleasePrefix },
            new[] { "config", "--local", "gitflow.prefix.hotfix", config.HotfixPrefix },
            new[] { "config", "--local", "gitflow.prefix.versiontag", config.VersionTagPrefix },
        };
        if (!developExists)
            commands.Add(["branch", "--end-of-options", config.Develop, config.Main]);
        return commands;
    }

    private static void ThrowIfInvalid(FlowConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrEmpty(config.Main);
        ArgumentException.ThrowIfNullOrEmpty(config.Develop);
        // An empty branch prefix would make every branch look like a release or hotfix to StartAsync's one-at-a-time
        // check; the version tag prefix may be empty.
        ArgumentException.ThrowIfNullOrEmpty(config.FeaturePrefix);
        ArgumentException.ThrowIfNullOrEmpty(config.ReleasePrefix);
        ArgumentException.ThrowIfNullOrEmpty(config.HotfixPrefix);
        ArgumentNullException.ThrowIfNull(config.VersionTagPrefix);
        if (config.Main == config.Develop)
            throw new ArgumentException("The main and develop branches must differ.", nameof(config));
    }

    private static async Task<bool> BranchExistsAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string branch,
        CancellationToken cancellationToken
    )
    {
        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["rev-parse", "-q", "--verify", "refs/heads/" + branch]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (run.ExitCode is not (0 or 1))
            throw new GitCommandException(run);
        return run.Success;
    }

    private static async Task<GitOperationResult> WriteAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte>? input,
        CancellationToken cancellationToken
    )
    {
        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false, StandardInput = input },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }

    // A refusal decided before git runs, in F4's synthetic-result form.
    private static GitOperationResult Refusal(string message) =>
        new(new GitRunResult([], 1, [], message, TimeSpan.Zero), GitErrorKind.Unknown);
}
