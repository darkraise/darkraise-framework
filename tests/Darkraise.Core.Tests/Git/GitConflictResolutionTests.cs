using System.Text;
using Darkraise.Git.Conflicts;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

public sealed class GitConflictResolutionTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string repository, GitRunner? runner = null)
    {
        var open = await RepositoryLocator.OpenAsync(runner ?? _environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return open.Layout;
    }

    private async Task<string> UnmergedAsync(string repository, string path) =>
        await _environment.GitAsync(repository, "ls-files", "-u", "--", path);

    [Fact]
    public async Task Taking_a_side_keeps_that_version_and_ends_the_conflict()
    {
        var repository = await GitConflictsTests.ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);

        var ours = await GitConflicts.TakeSideAsync(_environment.Runner, layout, "text.txt", ours: true);
        var theirs = await GitConflicts.TakeSideAsync(_environment.Runner, layout, "addadd.txt", ours: false);
        var binary = await GitConflicts.TakeSideAsync(_environment.Runner, layout, "bin.dat", ours: false);

        Assert.True(ours.Success, ours.Run.StandardError);
        Assert.True(theirs.Success, theirs.Run.StandardError);
        Assert.True(binary.Success, binary.Run.StandardError);
        Assert.Equal("one\nTWO main\nthree\n", await File.ReadAllTextAsync(Path.Combine(repository, "text.txt")));
        Assert.Equal("one\nTWO main\nthree", await _environment.GitAsync(repository, "show", ":text.txt"));
        Assert.Equal("topic\n", await File.ReadAllTextAsync(Path.Combine(repository, "addadd.txt")));
        Assert.Equal(new byte[] { 0, 1, (byte)'t' }, await File.ReadAllBytesAsync(Path.Combine(repository, "bin.dat")));
        Assert.Equal("", await UnmergedAsync(repository, "text.txt"));
        Assert.Equal("", await UnmergedAsync(repository, "addadd.txt"));
        Assert.Equal("", await UnmergedAsync(repository, "bin.dat"));
    }

    [Fact]
    public async Task Taking_the_side_that_deleted_the_file_deletes_it()
    {
        var repository = await GitConflictsTests.ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);

        var theirs = await GitConflicts.TakeSideAsync(_environment.Runner, layout, "moddel.txt", ours: false);
        var ours = await GitConflicts.TakeSideAsync(_environment.Runner, layout, "delmod.txt", ours: true);

        Assert.True(theirs.Success, theirs.Run.StandardError);
        Assert.True(ours.Success, ours.Run.StandardError);
        Assert.False(File.Exists(Path.Combine(repository, "moddel.txt")));
        Assert.False(File.Exists(Path.Combine(repository, "delmod.txt")));
        Assert.Equal("", await _environment.GitAsync(repository, "ls-files", "--", "moddel.txt", "delmod.txt"));
    }

    [Fact]
    public async Task A_path_without_a_conflict_is_refused()
    {
        var repository = await GitConflictsTests.ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitConflicts.TakeSideAsync(_environment.Runner, layout, "no-such-file.txt", ours: true)
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitConflicts.ResolveAsync(_environment.Runner, layout, "no-such-file.txt", "x\n"u8.ToArray())
        );
        await Assert.ThrowsAnyAsync<Exception>(() =>
            GitConflicts.ResolveAsync(_environment.Runner, layout, "../outside.txt", "x\n"u8.ToArray())
        );
        Assert.False(File.Exists(Path.Combine(repository, "no-such-file.txt")));
        Assert.False(File.Exists(Path.Combine(repository, "..", "outside.txt")));
    }

    [Fact]
    public async Task A_tracked_file_without_a_conflict_is_refused_and_left_alone()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "clean.txt", "clean\n", "clean");
        await _environment.CommitFileAsync(repository, "f.txt", "base\n", "base");
        await _environment.GitAsync(repository, "branch", "topic");
        await _environment.CommitFileAsync(repository, "f.txt", "main\n", "main");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await _environment.CommitFileAsync(repository, "f.txt", "topic\n", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await GitConflictsTests.MergeExpectingConflictAsync(_environment.Runner, repository);
        var layout = await LayoutAsync(repository);
        var staged = await _environment.GitAsync(repository, "ls-files", "-s", "--", "clean.txt");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitConflicts.TakeSideAsync(_environment.Runner, layout, "clean.txt", ours: true)
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitConflicts.TakeSideAsync(_environment.Runner, layout, "clean.txt", ours: false)
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitConflicts.ResolveAsync(_environment.Runner, layout, "clean.txt", "changed\n"u8.ToArray())
        );

        Assert.Equal("clean\n", await File.ReadAllTextAsync(Path.Combine(repository, "clean.txt")));
        Assert.Equal(staged, await _environment.GitAsync(repository, "ls-files", "-s", "--", "clean.txt"));
        Assert.NotEqual("", await UnmergedAsync(repository, "f.txt"));
    }

    [Fact]
    public async Task Resolved_content_is_written_and_staged()
    {
        var repository = await GitConflictsTests.ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);

        var result = await GitConflicts.ResolveAsync(
            _environment.Runner,
            layout,
            "text.txt",
            Encoding.UTF8.GetBytes("one\nTWO both\nthree\n")
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("one\nTWO both\nthree\n", await File.ReadAllTextAsync(Path.Combine(repository, "text.txt")));
        Assert.Equal("one\nTWO both\nthree", await _environment.GitAsync(repository, "show", ":text.txt"));
        Assert.Equal("", await UnmergedAsync(repository, "text.txt"));
        Assert.NotEqual("", await UnmergedAsync(repository, "moddel.txt"));
    }

    [Fact]
    public async Task Once_every_path_is_resolved_the_merge_can_be_committed()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "base\n", "base");
        await _environment.GitAsync(repository, "branch", "topic");
        await _environment.CommitFileAsync(repository, "f.txt", "main\n", "main");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await _environment.CommitFileAsync(repository, "f.txt", "topic\n", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await GitConflictsTests.MergeExpectingConflictAsync(_environment.Runner, repository);
        var layout = await LayoutAsync(repository);

        var resolved = await GitConflicts.ResolveAsync(_environment.Runner, layout, "f.txt", "main and topic\n"u8.ToArray());
        await _environment.GitAsync(repository, "commit", "-q", "--no-edit");

        Assert.True(resolved.Success, resolved.Run.StandardError);
        Assert.Empty(await GitConflicts.ListAsync(_environment.Runner, layout));
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal("main and topic", await _environment.GitAsync(repository, "show", "HEAD:f.txt"));
    }

    [Fact]
    public async Task Resolving_a_conflicted_symbolic_link_replaces_the_link_instead_of_writing_through_it()
    {
        Assert.SkipUnless(
            CanCreateSymbolicLinks(_environment.Root),
            "Creating a symbolic link on Windows needs developer mode or administrator rights."
        );
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.GitAsync(repository, "config", "core.symlinks", "true");
        var outside = Path.Combine(_environment.Root, "outside.txt");
        await File.WriteAllTextAsync(outside, "outside\n");
        var link = Path.Combine(repository, "link");
        async Task CommitLinkAsync(string target, string message)
        {
            File.Delete(link);
            File.CreateSymbolicLink(link, target);
            await _environment.GitAsync(repository, "add", "-A");
            await _environment.GitAsync(repository, "commit", "-q", "-m", message);
        }
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "a\n");
        await File.WriteAllTextAsync(Path.Combine(repository, "b.txt"), "b\n");
        await CommitLinkAsync("a.txt", "base");
        await _environment.GitAsync(repository, "branch", "topic");
        await CommitLinkAsync(Path.Combine("..", "outside.txt"), "main");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await CommitLinkAsync("b.txt", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await GitConflictsTests.MergeExpectingConflictAsync(_environment.Runner, repository);
        var layout = await LayoutAsync(repository);
        // git leaves our side's link in the work tree, pointing outside it.
        Assert.NotNull(new FileInfo(link).LinkTarget);

        await Assert.ThrowsAsync<BinaryConflictException>(() =>
            GitConflicts.BuildDocumentAsync(_environment.Runner, layout, "link")
        );
        var result = await GitConflicts.ResolveAsync(_environment.Runner, layout, "link", "resolved\n"u8.ToArray());

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("outside\n", await File.ReadAllTextAsync(outside));
        Assert.Null(new FileInfo(link).LinkTarget);
        Assert.Equal("resolved\n", await File.ReadAllTextAsync(link));
        Assert.StartsWith("100644 ", await _environment.GitAsync(repository, "ls-files", "-s", "--", "link"));
        Assert.Equal("", await UnmergedAsync(repository, "link"));
    }

    private static bool CanCreateSymbolicLinks(string directory)
    {
        if (!OperatingSystem.IsWindows())
            return true;
        var probe = Path.Combine(directory, "symlink-probe");
        try
        {
            File.CreateSymbolicLink(probe, "target");
            File.Delete(probe);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [Fact]
    public async Task A_resolution_joined_with_the_documents_line_ending_keeps_the_work_trees_crlf()
    {
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = new GitIsolation(_environment.Home) { ExtraConfig = ["core.autocrlf=true"] } }
        );
        var repository = await _environment.InitRepositoryAsync("repo");
        async Task GitAsync(params string[] arguments)
        {
            var run = await runner.RunAsync(new GitInvocation(repository, arguments) { IsRead = false });
            Assert.True(run.Success, run.StandardError);
        }
        async Task CommitAsync(string content, string message)
        {
            await GitConflictsTests.WriteAsync(repository, "f.txt", content);
            await GitAsync("add", "f.txt");
            await GitAsync("commit", "-q", "-m", message);
        }
        await CommitAsync("one\r\ntwo\r\n", "base");
        await GitAsync("branch", "topic");
        await CommitAsync("one\r\nTWO main\r\n", "main");
        await GitAsync("checkout", "-q", "topic");
        await CommitAsync("one\r\nTWO topic\r\n", "topic");
        await GitAsync("checkout", "-q", "main");
        await GitConflictsTests.MergeExpectingConflictAsync(runner, repository);
        var layout = await LayoutAsync(repository, runner);
        var document = await GitConflicts.BuildDocumentAsync(runner, layout, "f.txt");
        var lines = document.Regions.SelectMany(region => region.Kind == ConflictRegionKind.Common ? region.Ours : region.Theirs);

        var result = await GitConflicts.ResolveAsync(
            runner,
            layout,
            "f.txt",
            Encoding.UTF8.GetBytes(string.Concat(lines.Select(line => line + document.LineEnding)))
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("one\r\nTWO topic\r\n", await File.ReadAllTextAsync(Path.Combine(repository, "f.txt")));
        var staged = await runner.RunAsync(new GitInvocation(repository, ["cat-file", "blob", ":f.txt"]));
        Assert.Equal("one\nTWO topic\n", staged.OutputText);
    }

    public void Dispose() => _environment.Dispose();
}
