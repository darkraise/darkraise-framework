using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitExecutableTests
{
    [Theory]
    [InlineData("git version 2.53.0.windows.2", 2, 53, 0)]
    [InlineData("git version 2.40.1\n", 2, 40, 1)]
    [InlineData("git version 2.45.0.rc1", 2, 45, 0)]
    public void ParseVersion_reads_major_minor_and_build(string output, int major, int minor, int build)
    {
        Assert.Equal(new Version(major, minor, build), GitExecutable.ParseVersion(output));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not git")]
    [InlineData("git version x.y")]
    public void ParseVersion_rejects_unexpected_output(string output)
    {
        Assert.Null(GitExecutable.ParseVersion(output));
    }

    [Theory]
    [InlineData(2, 43, 0, false)]
    [InlineData(2, 43, 1, true)]
    [InlineData(2, 53, 0, true)]
    public void MeetsMinimum_starts_at_git_2_43_1(int major, int minor, int build, bool expected)
    {
        var git = new GitExecutable("git", new Version(major, minor, build));

        Assert.Equal(expected, git.MeetsMinimum);
    }

    [Fact]
    public void FindOnPath_returns_the_first_directory_containing_git()
    {
        var root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));
        var empty = Path.Combine(root, "empty");
        var withGit = Path.Combine(root, "with git");
        Directory.CreateDirectory(empty);
        Directory.CreateDirectory(withGit);
        File.WriteAllText(Path.Combine(withGit, GitExecutable.ExecutableName), string.Empty);
        try
        {
            var pathVariable = string.Join(Path.PathSeparator, empty, $"\"{withGit}\"");

            Assert.Equal(Path.Combine(withGit, GitExecutable.ExecutableName), GitExecutable.FindOnPath(pathVariable));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FindOnPath_returns_null_for_an_empty_path()
    {
        Assert.Null(GitExecutable.FindOnPath(string.Empty));
    }

    [Fact]
    public void Locate_honours_an_existing_override_and_rejects_a_missing_one()
    {
        var root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var custom = Path.Combine(root, "custom-git.exe");
        File.WriteAllText(custom, string.Empty);
        try
        {
            Assert.Equal(Path.GetFullPath(custom), GitExecutable.Locate(custom));
            Assert.Null(GitExecutable.Locate(custom + ".missing"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ResolveAsync_finds_the_installed_git()
    {
        var git = await GitExecutable.ResolveAsync();

        Assert.NotNull(git);
        Assert.True(File.Exists(git.Path));
        Assert.True(git.MeetsMinimum, $"git {git.Version} is below {GitExecutable.MinimumVersion}");
    }

    [Fact]
    public async Task ResolveAsync_returns_null_for_an_override_that_cannot_run()
    {
        var root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var notExecutable = Path.Combine(root, "not-executable-git");
        File.WriteAllText(notExecutable, "not a program");
        try
        {
            Assert.Null(await GitExecutable.ResolveAsync(notExecutable));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ResolveAsync_honours_an_already_cancelled_token()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GitExecutable.ResolveAsync(null, cancellation.Token));
    }

    [Fact]
    public async Task ResolveAsync_kills_a_probe_that_hangs()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the hanging probe is a cmd script");
        var root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var hanging = Path.Combine(root, "hanging-git.cmd");
        var marker = Path.Combine(root, "marker");
        // Writes the marker about 3 seconds in, unless the probe's process tree is killed first.
        File.WriteAllText(hanging, "@ping -n 4 127.0.0.1 >nul & echo done> \"%~dp0marker\"\r\n");
        try
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                GitExecutable.ResolveAsync(hanging, cancellation.Token)
            );
            await Task.Delay(TimeSpan.FromSeconds(6));

            Assert.False(File.Exists(marker), "the cancelled probe kept running and wrote its marker");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ParseVersion_rejects_null()
    {
        Assert.Throws<ArgumentNullException>(() => GitExecutable.ParseVersion(null!));
    }
}
