using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Lfs;

namespace Darkraise.Tests.Git;

// The suite must pass on a machine without git-lfs, so the tests that run lfs commands skip there.
public sealed class LfsFactAttribute : FactAttribute
{
    private static readonly Lazy<bool> Available = new(() =>
    {
        using var environment = new GitTestEnvironment();
        try
        {
            return environment
                .GitAsync(environment.Root, "lfs", "version")
                .GetAwaiter()
                .GetResult()
                .StartsWith("git-lfs/", StringComparison.Ordinal);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    });

    public LfsFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!Available.Value)
            Skip = "git-lfs is not installed.";
    }
}

public sealed class GitLfsTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    [Fact]
    public async Task Status_reads_the_filter_the_hook_and_the_patterns_from_config_and_files()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await File.WriteAllTextAsync(
            Path.Combine(repository, ".gitattributes"),
            "*.bin filter=lfs diff=lfs merge=lfs -text\r\n*.txt text\r\n"
        );
        var layout = await LayoutAsync(repository);

        var plain = await GitLfs.StatusAsync(_environment.Runner, layout);
        await _environment.GitAsync(repository, "config", "filter.lfs.process", "git-lfs filter-process");
        var filterOnly = await GitLfs.StatusAsync(_environment.Runner, layout);
        var hooks = _environment.CreateDirectory("custom hooks");
        await File.WriteAllTextAsync(Path.Combine(hooks, "pre-push"), "#!/bin/sh\ngit lfs pre-push \"$@\"\n");
        await _environment.GitAsync(repository, "config", "core.hooksPath", hooks);
        var enabled = await GitLfs.StatusAsync(_environment.Runner, layout);

        Assert.False(plain.Enabled);
        Assert.Equal(new[] { "*.bin" }, plain.TrackedPatterns);
        Assert.False(filterOnly.Enabled);
        Assert.True(enabled.Enabled);
        var bare = await LayoutAsync(await _environment.InitRepositoryAsync("bare.git", "--bare"));
        Assert.Empty((await GitLfs.StatusAsync(_environment.Runner, bare)).TrackedPatterns);
    }

    [Fact]
    public async Task A_hook_that_only_mentions_git_lfs_in_a_comment_does_not_enable_lfs()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await LayoutAsync(repository);
        await _environment.GitAsync(repository, "config", "filter.lfs.process", "git-lfs filter-process");
        var hooks = _environment.CreateDirectory("custom hooks");
        await File.WriteAllTextAsync(Path.Combine(hooks, "pre-push"), "#!/bin/sh\n# git-lfs is not used\nexit 0\n");
        await _environment.GitAsync(repository, "config", "core.hooksPath", hooks);

        Assert.False((await GitLfs.StatusAsync(_environment.Runner, layout)).Enabled);
    }

    [Theory]
    [InlineData("#!/bin/sh\ngit lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\ngit-lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\nexec git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\ncommand -v git-lfs >/dev/null 2>&1 && git lfs pre-push \"$@\"\n", true)]
    [InlineData(
        "#!/bin/sh\ncommand -v git-lfs >/dev/null 2>&1 || { printf >&2 \"\\n%s\\n\\n\" \"'git-lfs' was not found on your path.\"; exit 2; }\ngit lfs pre-push \"$@\"\n",
        true
    )]
    [InlineData("#!/bin/sh\necho \"run git lfs pre-push before pushing\"\n", false)]
    [InlineData("#!/bin/sh\nexit 0 # git lfs pre-push is not used here\n", false)]
    [InlineData("#!/bin/sh\n  # git-lfs pre-push\n", false)]
    [InlineData("#!/bin/sh\nif command -v git-lfs >/dev/null; then git lfs pre-push \"$@\"; fi\n", true)]
    [InlineData("#!/bin/sh\nfor i in 1; do git lfs pre-push \"$@\"; done\n", true)]
    [InlineData("#!/bin/sh\nif false; then exit 0; else git-lfs pre-push \"$@\"; fi\n", true)]
    [InlineData("#!/bin/sh\n! git lfs pre-push \"$@\" && exit 1\n", true)]
    [InlineData("#!/bin/sh\ntime git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\nGIT_TRACE=1 git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\n/usr/bin/git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\n/usr/local/bin/git-lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\ngit lfs pre-pushed\n", false)]
    [InlineData("#!/bin/sh\necho \"x; git lfs pre-push $@\"\n", false)]
    [InlineData("#!/bin/sh\necho \" #\"; git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\n\"git\" lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\n'git-lfs' pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\nif true; then GIT_TRACE=1 git lfs pre-push \"$@\"; fi\n", true)]
    [InlineData("#!/bin/sh\n\\git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\necho 'x; git lfs pre-push; y'\n", false)]
    [InlineData("#!/bin/sh\necho \"a\\\"; git lfs pre-push\"\n", false)]
    [InlineData("#!/bin/sh\n\"then\" git lfs pre-push \"$@\"\n", false)]
    [InlineData("#!/bin/sh\n'GIT_TRACE=1' git lfs pre-push \"$@\"\n", false)]
    [InlineData("#!/bin/sh\nGIT_TRACE=\"1\" git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\n\"exec\" git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\nsleep 1 & git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\necho >&git lfs pre-push\n", false)]
    [InlineData("#!/bin/sh\ncat <&git lfs pre-push\n", false)]
    [InlineData("#!/bin/sh\necho a\\>&git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\n&git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\n\\then git lfs pre-push \"$@\"\n", false)]
    [InlineData("#!/bin/sh\n\\GIT_TRACE=1 git lfs pre-push \"$@\"\n", false)]
    [InlineData("#!/bin/sh\necho x >| git lfs pre-push\n", false)]
    [InlineData("#!/bin/sh\necho x >|git lfs pre-push\n", false)]
    [InlineData("#!/bin/sh\necho a\\>| git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\n\"time\" git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\n'time' git-lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\n\\time git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\ntime -p git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\n\"time\" -p git lfs pre-push \"$@\"\n", true)]
    [InlineData("#!/bin/sh\ntime -p echo git lfs pre-push\n", false)]
    public void A_hook_counts_only_when_a_command_runs_the_lfs_pre_push(string hook, bool expected)
    {
        Assert.Equal(expected, GitLfs.IsLfsHook(hook));
    }

    [Fact]
    public void A_pointer_whose_size_overflows_a_64_bit_integer_is_not_a_pointer()
    {
        var text =
            "version https://git-lfs.github.com/spec/v1\noid sha256:" + new string('a', 64) + "\nsize 99999999999999999999\n";

        Assert.False(GitLfs.IsPointer(Encoding.ASCII.GetBytes(text)));
    }

    [LfsFact]
    public async Task Install_track_and_untrack_edit_the_repository_setup()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await LayoutAsync(repository);

        var before = await GitLfs.StatusAsync(_environment.Runner, layout);
        var installed = await GitLfs.InstallAsync(_environment.Runner, layout);
        var bin = await GitLfs.TrackAsync(_environment.Runner, layout, "*.bin");
        var spaced = await GitLfs.TrackAsync(_environment.Runner, layout, "my file.psd");
        var again = await GitLfs.TrackAsync(_environment.Runner, layout, "*.bin");
        var tracked = await GitLfs.StatusAsync(_environment.Runner, layout);
        var untracked = await GitLfs.UntrackAsync(_environment.Runner, layout, "*.bin");
        var unknown = await GitLfs.UntrackAsync(_environment.Runner, layout, "*.none");
        var after = await GitLfs.StatusAsync(_environment.Runner, layout);

        Assert.Equal((true, false), (before.Installed, before.Enabled));
        Assert.All(
            new[] { installed, bin, spaced, again, untracked, unknown },
            result => Assert.True(result.Success, result.Run.StandardError)
        );
        Assert.Equal((true, true), (tracked.Installed, tracked.Enabled));
        Assert.Equal(new[] { "*.bin", "my[[:space:]]file.psd" }, tracked.TrackedPatterns);
        Assert.Equal(new[] { "my[[:space:]]file.psd" }, after.TrackedPatterns);
    }

    [LfsFact]
    public async Task Fetch_and_pull_replace_pointer_files_from_a_local_remote()
    {
        var source = await _environment.InitRepositoryAsync("source");
        var sourceLayout = await LayoutAsync(source);
        Assert.True((await GitLfs.InstallAsync(_environment.Runner, sourceLayout)).Success);
        Assert.True((await GitLfs.TrackAsync(_environment.Runner, sourceLayout, "*.bin")).Success);
        await File.WriteAllTextAsync(Path.Combine(source, "a.bin"), "hello lfs\n");
        await _environment.GitAsync(source, "add", ".gitattributes", "a.bin");
        await _environment.GitAsync(source, "commit", "-q", "-m", "lfs");
        var bare = await _environment.InitRepositoryAsync("remote.git", "--bare");
        // git-lfs finds its endpoint through a named remote; pushing to a bare path fails with "missing protocol".
        await _environment.GitAsync(source, "remote", "add", "origin", bare);
        await _environment.GitAsync(source, "push", "-q", "origin", "main");
        var clone = Path.Combine(_environment.Root, "clone");
        // No lfs filter is configured in the isolated environment, so the clone checks out the pointer files.
        await _environment.GitAsync(_environment.Root, "clone", "-q", bare, clone);
        var file = Path.Combine(clone, "a.bin");
        Assert.True(GitLfs.IsPointer(await File.ReadAllBytesAsync(file)));
        var layout = await LayoutAsync(clone);
        Assert.True((await GitLfs.InstallAsync(_environment.Runner, layout)).Success);
        var fetched = await GitLfs.FetchAsync(_environment.Runner, layout);

        Assert.True(fetched.Success, fetched.Run.StandardError);
        Assert.True(GitLfs.IsPointer(await File.ReadAllBytesAsync(file)));

        var pulled = await GitLfs.PullAsync(_environment.Runner, layout);

        Assert.True(pulled.Success, pulled.Run.StandardError);
        Assert.Equal("hello lfs\n", await File.ReadAllTextAsync(file));
        Assert.Equal("", await _environment.GitAsync(clone, "status", "--porcelain"));
    }

    [Fact]
    public async Task A_config_git_cannot_read_fails_the_lfs_status()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await LayoutAsync(repository);
        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "config"), "[unterminated\n");

        await Assert.ThrowsAsync<GitCommandException>(() => GitLfs.StatusAsync(_environment.Runner, layout));
    }

    [Fact]
    public async Task An_empty_track_or_untrack_pattern_is_refused_before_git_runs()
    {
        var layout = await LayoutAsync(await _environment.InitRepositoryAsync("repo"));

        Assert.Throws<ArgumentException>(() =>
        {
            _ = GitLfs.TrackAsync(_environment.Runner, layout, "");
        });
        Assert.Throws<ArgumentException>(() =>
        {
            _ = GitLfs.UntrackAsync(_environment.Runner, layout, "");
        });
    }

    public void Dispose() => _environment.Dispose();
}
