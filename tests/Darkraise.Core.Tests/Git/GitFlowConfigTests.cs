using Darkraise.Git.Errors;
using Darkraise.Git.Flow;
using Darkraise.Git.Layout;

namespace Darkraise.Tests.Git;

public sealed class GitFlowConfigTests : IDisposable
{
    private static readonly FlowConfig Classic = new("main", "develop", "feature/", "release/", "hotfix/", "v");

    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    [Fact]
    public async Task Init_writes_the_keys_and_creates_develop_from_main()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var head = await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var layout = await LayoutAsync(repository);
        Assert.Null(await GitFlow.ReadConfigAsync(_environment.Runner, layout));

        var result = await GitFlow.InitAsync(_environment.Runner, layout, Classic);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(Classic, await GitFlow.ReadConfigAsync(_environment.Runner, layout));
        Assert.Equal(head, await _environment.GitAsync(repository, "rev-parse", "refs/heads/develop"));
        Assert.Equal("main", await _environment.GitAsync(repository, "branch", "--show-current"));
        Assert.Equal("v", await _environment.GitAsync(repository, "config", "--local", "gitflow.prefix.versiontag"));
    }

    [Fact]
    public async Task Init_keeps_an_existing_develop_branch_and_accepts_an_empty_tag_prefix()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        await _environment.GitAsync(repository, "switch", "-q", "-c", "dev");
        var developTip = await _environment.CommitFileAsync(repository, "b.txt", "b\n", "on dev");
        await _environment.GitAsync(repository, "switch", "-q", "main");
        var layout = await LayoutAsync(repository);
        var config = new FlowConfig("main", "dev", "feat/", "rel/", "fix/", "");

        var result = await GitFlow.InitAsync(_environment.Runner, layout, config);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(config, await GitFlow.ReadConfigAsync(_environment.Runner, layout));
        Assert.Equal(developTip, await _environment.GitAsync(repository, "rev-parse", "refs/heads/dev"));
    }

    [Fact]
    public async Task Init_is_refused_without_a_main_branch_and_rejects_impossible_configs()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await LayoutAsync(repository);

        var refused = await GitFlow.InitAsync(_environment.Runner, layout, Classic);

        Assert.Equal(GitErrorKind.Unknown, refused.Error);
        Assert.Equal("The main branch 'main' does not exist.", refused.Run.StandardError);
        Assert.Empty(refused.Run.Arguments);
        Assert.Null(await GitFlow.ReadConfigAsync(_environment.Runner, layout));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitFlow.InitAsync(_environment.Runner, layout, Classic with { Develop = "main" })
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitFlow.InitAsync(_environment.Runner, layout, Classic with { Main = "" })
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitFlow.InitAsync(_environment.Runner, layout, Classic with { ReleasePrefix = "" })
        );
    }

    [Fact]
    public void Missing_prefixes_take_git_flows_defaults_and_missing_branches_mean_no_config()
    {
        var branchesOnly = GitFlow.ParseConfig("gitflow.branch.master\nmaster\0gitflow.branch.develop\ndevelop\0");
        var full = GitFlow.ParseConfig(
            "gitflow.branch.master\nmain\0gitflow.branch.develop\ndev\0gitflow.prefix.feature\nf/\0"
                + "gitflow.prefix.release\nr/\0gitflow.prefix.hotfix\nh/\0gitflow.prefix.versiontag\n\0"
        );

        Assert.Equal(new FlowConfig("master", "develop", "feature/", "release/", "hotfix/", ""), branchesOnly);
        Assert.Equal(new FlowConfig("main", "dev", "f/", "r/", "h/", ""), full);
        Assert.Null(GitFlow.ParseConfig("gitflow.branch.master\nmain\0gitflow.prefix.feature\nf/\0"));
        Assert.Null(GitFlow.ParseConfig(""));
    }

    [Fact]
    public async Task Init_rejects_an_empty_feature_or_hotfix_prefix_and_a_missing_tag_prefix()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var layout = await LayoutAsync(repository);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitFlow.InitAsync(_environment.Runner, layout, Classic with { FeaturePrefix = "" })
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitFlow.InitAsync(_environment.Runner, layout, Classic with { HotfixPrefix = "" })
        );
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            GitFlow.InitAsync(_environment.Runner, layout, Classic with { VersionTagPrefix = null! })
        );
        Assert.Null(await GitFlow.ReadConfigAsync(_environment.Runner, layout));
    }

    public void Dispose() => _environment.Dispose();
}
