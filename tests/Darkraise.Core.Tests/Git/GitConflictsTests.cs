using System.Text;
using Darkraise.Git.Conflicts;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Tests.Git;

public sealed class GitConflictsTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private static (ConflictRegionKind, string, string, string)[] Shape(IEnumerable<ConflictRegion> regions) =>
        ConflictDocumentBuilderTests.Shape(regions);

    internal static async Task WriteAsync(string repository, string path, string content) =>
        await File.WriteAllBytesAsync(Path.Combine(repository, path), Encoding.UTF8.GetBytes(content));

    private async Task<RepositoryLayout> LayoutAsync(string repository, GitRunner? runner = null)
    {
        var open = await RepositoryLocator.OpenAsync(runner ?? _environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return open.Layout;
    }

    // Merging topic into main conflicts in every way git 2.53 reported in the 2026-10-06 probe: content (text.txt,
    // bin.dat), add/add, modify/delete both ways, rename/delete and rename/rename.
    internal static async Task<string> ConflictedMergeAsync(GitTestEnvironment environment)
    {
        var repository = await environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "text.txt", "one\ntwo\nthree\n");
        await WriteAsync(repository, "moddel.txt", "keep\n");
        await WriteAsync(repository, "delmod.txt", "keep\n");
        await WriteAsync(repository, "ren.txt", "x\n");
        await WriteAsync(repository, "rr.txt", "r\nr\nr\nr\nr\nr\n");
        await File.WriteAllBytesAsync(Path.Combine(repository, "bin.dat"), [0, 1, (byte)'b']);
        await environment.GitAsync(repository, "add", "-A");
        await environment.GitAsync(repository, "commit", "-q", "-m", "base");
        await environment.GitAsync(repository, "branch", "topic");

        await WriteAsync(repository, "text.txt", "one\nTWO main\nthree\n");
        await WriteAsync(repository, "addadd.txt", "main\n");
        await WriteAsync(repository, "moddel.txt", "changed main\n");
        await environment.GitAsync(repository, "rm", "-q", "delmod.txt", "ren.txt");
        await environment.GitAsync(repository, "mv", "rr.txt", "rr-main.txt");
        await File.WriteAllBytesAsync(Path.Combine(repository, "bin.dat"), [0, 1, (byte)'m']);
        await environment.GitAsync(repository, "add", "-A");
        await environment.GitAsync(repository, "commit", "-q", "-m", "main");

        await environment.GitAsync(repository, "checkout", "-q", "topic");
        await WriteAsync(repository, "text.txt", "one\nTWO topic\nthree\n");
        await WriteAsync(repository, "addadd.txt", "topic\n");
        await environment.GitAsync(repository, "rm", "-q", "moddel.txt");
        await WriteAsync(repository, "delmod.txt", "changed topic\n");
        await environment.GitAsync(repository, "mv", "ren.txt", "ren-topic.txt");
        await environment.GitAsync(repository, "mv", "rr.txt", "rr-topic.txt");
        await File.WriteAllBytesAsync(Path.Combine(repository, "bin.dat"), [0, 1, (byte)'t']);
        await environment.GitAsync(repository, "add", "-A");
        await environment.GitAsync(repository, "commit", "-q", "-m", "topic");

        await environment.GitAsync(repository, "checkout", "-q", "main");
        await MergeExpectingConflictAsync(environment.Runner, repository);
        return repository;
    }

    internal static async Task MergeExpectingConflictAsync(GitRunner runner, string repository)
    {
        var merge = await runner.RunAsync(new GitInvocation(repository, ["merge", "topic"]) { IsRead = false });
        Assert.Equal(1, merge.ExitCode);
    }

    [Fact]
    public async Task Every_kind_of_conflict_is_listed_with_the_stages_it_has()
    {
        var repository = await ConflictedMergeAsync(_environment);

        var files = await GitConflicts.ListAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.Equal(
            new[]
            {
                new ConflictFile("addadd.txt", false, true, true),
                new ConflictFile("bin.dat", true, true, true),
                new ConflictFile("delmod.txt", true, false, true),
                new ConflictFile("moddel.txt", true, true, false),
                new ConflictFile("ren-topic.txt", true, false, true),
                new ConflictFile("rr-main.txt", false, true, false),
                new ConflictFile("rr-topic.txt", false, false, true),
                new ConflictFile("rr.txt", true, false, false),
                new ConflictFile("text.txt", true, true, true),
            },
            files
        );
    }

    [Fact]
    public async Task The_listed_stages_match_the_index()
    {
        var repository = await ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);

        foreach (var file in await GitConflicts.ListAsync(_environment.Runner, layout))
        {
            var stages = await GitConflicts.ReadStagesAsync(_environment.Runner, layout, file.Path);
            Assert.Equal(
                (file.Path, file.HasBase, file.HasOurs, file.HasTheirs),
                (file.Path, stages.Base is not null, stages.Ours is not null, stages.Theirs is not null)
            );
        }
    }

    [Fact]
    public async Task Stages_hold_each_sides_bytes()
    {
        var repository = await ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);

        var text = await GitConflicts.ReadStagesAsync(_environment.Runner, layout, "text.txt");
        var binary = await GitConflicts.ReadStagesAsync(_environment.Runner, layout, "bin.dat");

        Assert.Equal("one\ntwo\nthree\n", Encoding.UTF8.GetString(text.Base!));
        Assert.Equal("one\nTWO main\nthree\n", Encoding.UTF8.GetString(text.Ours!));
        Assert.Equal("one\nTWO topic\nthree\n", Encoding.UTF8.GetString(text.Theirs!));
        Assert.Equal(new byte[] { 0, 1, (byte)'t' }, binary.Theirs);
    }

    [Fact]
    public async Task A_path_without_a_conflict_is_refused()
    {
        var repository = await ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);
        await WriteAsync(repository, "clean.txt", "clean\n");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitConflicts.ReadStagesAsync(_environment.Runner, layout, "clean.txt")
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitConflicts.BuildDocumentAsync(_environment.Runner, layout, "nothing-here.txt")
        );
    }

    [Fact]
    public async Task A_git_failure_while_reading_the_index_is_a_command_exception_from_every_reader()
    {
        var repository = await ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);
        await File.WriteAllTextAsync(Path.Combine(layout.GitDir, "index"), "not an index");

        await Assert.ThrowsAsync<GitCommandException>(() =>
            GitConflicts.ReadStagesAsync(_environment.Runner, layout, "text.txt")
        );
        await Assert.ThrowsAsync<GitCommandException>(() =>
            GitConflicts.BuildDocumentAsync(_environment.Runner, layout, "text.txt")
        );
        await Assert.ThrowsAsync<GitCommandException>(() =>
            GitConflicts.ResolveAsync(_environment.Runner, layout, "text.txt", "x\n"u8.ToArray())
        );
        await Assert.ThrowsAsync<GitCommandException>(() =>
            GitConflicts.TakeSideAsync(_environment.Runner, layout, "text.txt", ours: true)
        );
    }

    [Fact]
    public async Task Resolving_in_a_bare_repository_is_refused_for_having_no_work_tree()
    {
        var layout = await LayoutAsync(await _environment.InitRepositoryAsync("bare", "--bare"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitConflicts.ResolveAsync(_environment.Runner, layout, "f.txt", "x\n"u8.ToArray())
        );

        Assert.Null(layout.WorkTree);
        Assert.Contains("bare", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_work_tree_the_line_ending_comes_from_the_stages()
    {
        var repository = await ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);
        await WriteAsync(repository, "text.txt", "one\r\ntwo\r\nthree\r\n");

        var withWorkTree = await GitConflicts.BuildDocumentAsync(_environment.Runner, layout, "text.txt");
        var withoutWorkTree = await GitConflicts.BuildDocumentAsync(
            _environment.Runner,
            layout with
            {
                WorkTree = null,
            },
            "text.txt"
        );

        Assert.Equal("\r\n", withWorkTree.LineEnding);
        Assert.Equal("\n", withoutWorkTree.LineEnding);
    }

    [Fact]
    public async Task A_text_conflict_becomes_common_and_conflict_regions()
    {
        var repository = await ConflictedMergeAsync(_environment);

        var document = await GitConflicts.BuildDocumentAsync(_environment.Runner, await LayoutAsync(repository), "text.txt");

        Assert.Equal(("text.txt", "\n"), (document.Path, document.LineEnding));
        Assert.Equal(
            new[]
            {
                (ConflictRegionKind.Common, "one", "one", "one"),
                (ConflictRegionKind.Conflict, "TWO main", "two", "TWO topic"),
                (ConflictRegionKind.Common, "three", "three", "three"),
            },
            Shape(document.Regions)
        );
    }

    [Fact]
    public async Task Add_add_and_modify_delete_conflicts_are_one_whole_file_region()
    {
        var repository = await ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);

        var addAdd = await GitConflicts.BuildDocumentAsync(_environment.Runner, layout, "addadd.txt");
        var modifiedHere = await GitConflicts.BuildDocumentAsync(_environment.Runner, layout, "moddel.txt");
        var modifiedThere = await GitConflicts.BuildDocumentAsync(_environment.Runner, layout, "delmod.txt");

        Assert.Equal(new[] { (ConflictRegionKind.Conflict, "main", "", "topic") }, Shape(addAdd.Regions));
        Assert.Equal(new[] { (ConflictRegionKind.Conflict, "changed main", "keep", "") }, Shape(modifiedHere.Regions));
        Assert.Equal(new[] { (ConflictRegionKind.Conflict, "", "keep", "changed topic") }, Shape(modifiedThere.Regions));
    }

    [Fact]
    public async Task A_binary_conflict_has_no_text_document()
    {
        var repository = await ConflictedMergeAsync(_environment);

        var error = await Assert.ThrowsAsync<BinaryConflictException>(async () =>
            await GitConflicts.BuildDocumentAsync(_environment.Runner, await LayoutAsync(repository), "bin.dat")
        );

        Assert.Equal("bin.dat", error.Path);
    }

    [Fact]
    public async Task A_symbolic_link_conflict_has_no_text_document()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        // With core.symlinks off git keeps each link as a plain file holding its target, so this runs on every OS;
        // the index stages are mode 120000 all the same.
        await _environment.GitAsync(repository, "config", "core.symlinks", "false");
        async Task CommitLinkAsync(string target, string message)
        {
            await WriteAsync(repository, "link", target);
            var blob = await _environment.GitAsync(repository, "hash-object", "-w", "--", "link");
            await _environment.GitAsync(repository, "update-index", "--add", "--cacheinfo", $"120000,{blob},link");
            await _environment.GitAsync(repository, "commit", "-q", "-m", message);
        }
        await CommitLinkAsync("a.txt", "base");
        await _environment.GitAsync(repository, "branch", "topic");
        await CommitLinkAsync("b.txt", "main");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await CommitLinkAsync("c.txt", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await MergeExpectingConflictAsync(_environment.Runner, repository);
        Assert.StartsWith("120000 ", await _environment.GitAsync(repository, "ls-files", "-u", "--", "link"));

        var error = await Assert.ThrowsAsync<BinaryConflictException>(async () =>
            await GitConflicts.BuildDocumentAsync(_environment.Runner, await LayoutAsync(repository), "link")
        );

        Assert.Equal("link", error.Path);
        Assert.Contains("symbolic link", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Changes_on_one_side_merge_and_content_that_looks_like_markers_stays_content()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "a\n=======\nc\n<<<<<<< ours\ne\n", "base");
        await _environment.GitAsync(repository, "branch", "topic");
        await _environment.CommitFileAsync(repository, "f.txt", "A\n=======\nc main\n<<<<<<< ours\ne\n", "main");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await _environment.CommitFileAsync(repository, "f.txt", "a\n=======\nc topic\n<<<<<<< ours\nE\n", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await MergeExpectingConflictAsync(_environment.Runner, repository);

        var document = await GitConflicts.BuildDocumentAsync(_environment.Runner, await LayoutAsync(repository), "f.txt");

        Assert.Equal(
            new[]
            {
                (ConflictRegionKind.Common, "A|=======", "A|=======", "A|======="),
                (ConflictRegionKind.Conflict, "c main", "c", "c topic"),
                (ConflictRegionKind.Common, "<<<<<<< ours|E", "<<<<<<< ours|E", "<<<<<<< ours|E"),
            },
            Shape(document.Regions)
        );
    }

    [Fact]
    public async Task A_file_committed_with_crlf_reads_without_carriage_returns()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "one\r\ntwo\r\nthree\r\n", "base");
        await _environment.GitAsync(repository, "branch", "topic");
        await _environment.CommitFileAsync(repository, "f.txt", "one\r\nTWO main\r\nthree\r\n", "main");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await _environment.CommitFileAsync(repository, "f.txt", "one\r\nTWO topic\r\nthree\r\n", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await MergeExpectingConflictAsync(_environment.Runner, repository);

        var document = await GitConflicts.BuildDocumentAsync(_environment.Runner, await LayoutAsync(repository), "f.txt");

        Assert.Equal("\r\n", document.LineEnding);
        Assert.Equal((ConflictRegionKind.Conflict, "TWO main", "two", "TWO topic"), Shape(document.Regions)[1]);
    }

    [Fact]
    public async Task Under_autocrlf_the_line_ending_is_the_work_trees()
    {
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = new GitIsolation(_environment.Home) { ExtraConfig = ["core.autocrlf=true"] } }
        );
        var repository = await _environment.InitRepositoryAsync("repo");
        // Every step runs under core.autocrlf=true: a run without it would see the CRLF work tree as modified.
        async Task GitAsync(params string[] arguments)
        {
            var run = await runner.RunAsync(new GitInvocation(repository, arguments) { IsRead = false });
            Assert.True(run.Success, run.StandardError);
        }
        async Task CommitAsync(string content, string message)
        {
            await WriteAsync(repository, "f.txt", content);
            await GitAsync("add", "f.txt");
            await GitAsync("commit", "-q", "-m", message);
        }
        await CommitAsync("one\r\ntwo\r\n", "base");
        await GitAsync("branch", "topic");
        await CommitAsync("one\r\nTWO main\r\n", "main");
        await GitAsync("checkout", "-q", "topic");
        await CommitAsync("one\r\nTWO topic\r\n", "topic");
        await GitAsync("checkout", "-q", "main");
        await MergeExpectingConflictAsync(runner, repository);
        var layout = await LayoutAsync(repository, runner);

        var stages = await GitConflicts.ReadStagesAsync(runner, layout, "f.txt");
        var document = await GitConflicts.BuildDocumentAsync(runner, layout, "f.txt");

        Assert.Equal("one\nTWO main\n", Encoding.UTF8.GetString(stages.Ours!));
        Assert.Equal("\r\n", document.LineEnding);
        Assert.Equal((ConflictRegionKind.Conflict, "TWO main", "two", "TWO topic"), Shape(document.Regions)[1]);
    }

    public void Dispose() => _environment.Dispose();
}
