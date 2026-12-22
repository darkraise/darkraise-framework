using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

public sealed class GitIgnoreCheckTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public async Task Verdicts_follow_gits_rules()
    {
        var check = await CheckAsync(await IgnoreFixtureAsync());

        var verdicts = await check(
            [
                "bin/",
                "bin/a.dll",
                "src/x.log",
                "src/keep.log",
                "src/c.cs",
                "node_modules/",
                "node_modules/y/",
                "node_modules/x/i.js",
            ],
            CancellationToken.None
        );

        Assert.Equal(new[] { true, true, true, false, false, false, true, false }, verdicts);
    }

    [Fact]
    public async Task A_batch_with_nothing_ignored_answers_false_for_each_path()
    {
        var check = await CheckAsync(await IgnoreFixtureAsync());

        Assert.Equal(new[] { false }, await check(["src/c.cs"], CancellationToken.None));
        Assert.Equal(new[] { false, false, false }, await check(["src/", "src/c.cs", "src/keep.log"], CancellationToken.None));
    }

    [Fact]
    public async Task A_deleted_directory_keeps_its_verdict_with_its_slash()
    {
        var repository = await IgnoreFixtureAsync();
        Directory.Delete(Path.Combine(repository, "bin"), recursive: true);
        var check = await CheckAsync(repository);

        var verdicts = await check(["bin/", "bin/new/z.o"], CancellationToken.None);

        Assert.Equal(new[] { true, true }, verdicts);
    }

    [Fact]
    public async Task An_ignored_directory_with_a_tracked_file_is_not_droppable()
    {
        var repository = await _environment.InitRepositoryAsync("vendor-repo");
        await _environment.CommitFileAsync(repository, ".gitignore", "vendor/\n", "ignore");
        await WriteAsync(repository, "vendor/kept.txt");
        await WriteAsync(repository, "vendor/deep/k.txt");
        await WriteAsync(repository, "vendor/other.txt");
        await _environment.GitAsync(repository, "add", "-f", "--", "vendor/kept.txt", "vendor/deep/k.txt");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "vendored");
        var check = await CheckAsync(repository);

        var verdicts = await check(["vendor/", "vendor/deep/", "vendor/other.txt"], CancellationToken.None);

        Assert.Equal(new[] { false, false, true }, verdicts);
    }

    [Fact]
    public async Task A_submodule_path_fails_with_gits_fatal_line()
    {
        var library = await _environment.InitRepositoryAsync("library");
        await _environment.CommitFileAsync(library, "l.txt", "l\n", "library");
        var repository = await IgnoreFixtureAsync();
        await _environment.GitAsync(repository, "-c", "protocol.file.allow=always", "submodule", "add", "-q", library, "sub");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "submodule");
        var check = await CheckAsync(repository);

        var failure = await Assert.ThrowsAsync<GitCommandException>(() =>
            check(["src/c.cs", "sub/file.txt"], CancellationToken.None)
        );

        Assert.Contains("'sub/file.txt'", failure.Result.StandardError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_batch_starts_no_process()
    {
        var observer = new CountingObserver();
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = observer }
        );
        var workTree = _environment.CreateDirectory("unused");
        var layout = new RepositoryLayout(
            workTree,
            Path.Combine(workTree, ".git"),
            Path.Combine(workTree, ".git"),
            false,
            false,
            false,
            ObjectFormat.Sha1,
            RefStorage.Files
        );

        var verdicts = await GitIgnoreCheck.Create(runner, layout)([], CancellationToken.None);

        Assert.Empty(verdicts);
        Assert.Equal(0, observer.Started);
    }

    private async Task<string> IgnoreFixtureAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, ".gitignore", "bin/\n*.log\n!keep.log\nnode_modules\n", "ignore");
        foreach (
            var file in new[]
            {
                "bin/a.dll",
                "src/x.log",
                "src/keep.log",
                "src/c.cs",
                "node_modules/x/i.js",
                "node_modules/y/u.js",
            }
        )
            await WriteAsync(repository, file);
        await _environment.GitAsync(repository, "add", "-f", "--", "node_modules/x/i.js");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "tracked module");
        return repository;
    }

    private async Task<Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<bool>>>> CheckAsync(string repository)
    {
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return GitIgnoreCheck.Create(_environment.Runner, open.Layout);
    }

    private static async Task WriteAsync(string repository, string relativePath)
    {
        var file = Path.Combine(repository, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, relativePath + "\n");
    }

    public void Dispose() => _environment.Dispose();

    private sealed class CountingObserver : IGitRunObserver
    {
        private int _started;

        public int Started => Volatile.Read(ref _started);

        public void OnStarted(GitRunStarted run) => Interlocked.Increment(ref _started);

        public void OnCompleted(GitRunCompleted run) { }
    }
}
