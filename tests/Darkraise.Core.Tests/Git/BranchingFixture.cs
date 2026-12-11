using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Tests.Git;

// Repositories shared by the branching, stash and reflog tests.
internal static class BranchingFixture
{
    // main: base - main 1 - main 2 (both rewrite f.txt); topic: base - topic 1 (rewrites f.txt) - topic 2 (adds
    // t.txt). HEAD is left on topic. Keys of Commits: "base", "main 1", "main 2", "topic 1", "topic 2".
    internal static async Task<(string Repository, RepositoryLayout Layout, Dictionary<string, string> Commits)> DivergedAsync(
        GitTestEnvironment environment,
        string name = "repo"
    )
    {
        var repository = await environment.InitRepositoryAsync(name);
        var commits = new Dictionary<string, string>
        {
            ["base"] = await environment.CommitFileAsync(repository, "f.txt", "base\n", "base"),
        };
        await environment.GitAsync(repository, "branch", "topic");
        commits["main 1"] = await environment.CommitFileAsync(repository, "f.txt", "main 1\n", "main 1");
        commits["main 2"] = await environment.CommitFileAsync(repository, "f.txt", "main 2\n", "main 2");
        await environment.GitAsync(repository, "checkout", "-q", "topic");
        commits["topic 1"] = await environment.CommitFileAsync(repository, "f.txt", "topic\n", "topic 1");
        commits["topic 2"] = await environment.CommitFileAsync(repository, "t.txt", "t\n", "topic 2");
        return (repository, await LayoutAsync(environment, repository), commits);
    }

    // DivergedAsync's repository with a bare "origin" that holds main and topic, fetched back.
    internal static async Task<(
        string Repository,
        RepositoryLayout Layout,
        string Remote,
        Dictionary<string, string> Commits
    )> WithRemoteAsync(GitTestEnvironment environment)
    {
        var (repository, layout, commits) = await DivergedAsync(environment);
        var remote = await environment.InitRepositoryAsync("origin.git", "--bare");
        await environment.GitAsync(repository, "remote", "add", "origin", remote);
        await environment.GitAsync(repository, "push", "-q", "origin", "main", "topic");
        await environment.GitAsync(repository, "fetch", "-q", "origin");
        return (repository, layout, remote, commits);
    }

    internal static async Task<RepositoryLayout> LayoutAsync(GitTestEnvironment environment, string path)
    {
        var result = await RepositoryLocator.OpenAsync(environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    // A write that may fail, for setting up a stopped operation without GitAsync's exit-code check.
    internal static Task<GitRunResult> RawAsync(GitTestEnvironment environment, string repository, params string[] arguments) =>
        environment.Runner.RunAsync(new GitInvocation(repository, arguments) { IsRead = false });

    internal static Task<string> HeadAsync(GitTestEnvironment environment, string repository) =>
        environment.GitAsync(repository, "rev-parse", "HEAD");

    internal static Task<string> BranchAsync(GitTestEnvironment environment, string repository) =>
        environment.GitAsync(repository, "branch", "--show-current");

    internal static Task<string> StatusAsync(GitTestEnvironment environment, string repository) =>
        environment.GitAsync(repository, "status", "--porcelain");
}
