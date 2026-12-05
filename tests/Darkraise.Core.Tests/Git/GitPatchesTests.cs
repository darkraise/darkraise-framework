using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Patches;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

public sealed class GitPatchesTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private static string Subject(string patch) =>
        File.ReadLines(patch).First(line => line.StartsWith("Subject: ", StringComparison.Ordinal));

    [Fact]
    public async Task Patches_are_numbered_in_the_order_the_commits_are_given()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var root = await _environment.CommitFileAsync(repository, "f.txt", "a\n", "root");
        var one = await _environment.CommitFileAsync(repository, "f.txt", "a\nb\n", "one");
        var two = await _environment.CommitFileAsync(repository, "g.txt", "g\n", "two");
        var three = await _environment.CommitFileAsync(repository, "f.txt", "a\nb\nc\n", "three");
        var layout = await LayoutAsync(repository);
        // Paths built from the work tree git resolved, as the ones git prints are (8.3 short names on Windows, /var ->
        // /private/var on macOS).
        var workTree = layout.WorkTree!;
        var output = Path.Combine(Path.GetDirectoryName(workTree)!, "patch out");
        var ignoreCase = OperatingSystem.IsWindows();

        var (result, files) = await GitPatches.FormatAsync(_environment.Runner, layout, [three, one, two, one], output);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(3, files.Count);
        Assert.Equal(new[] { "0001-three.patch", "0002-one.patch", "0003-two.patch" }, files.Select(Path.GetFileName));
        Assert.All(files, file => Assert.Equal(Path.GetFullPath(output), Path.GetDirectoryName(file), ignoreCase));
        Assert.Equal("Subject: [PATCH 1/3] three", Subject(files[0]));

        var (single, singleFiles) = await GitPatches.FormatAsync(_environment.Runner, layout, [root], "relative");

        Assert.True(single.Success, single.Run.StandardError);
        var patch = Assert.Single(singleFiles);
        Assert.Equal(Path.Combine(workTree, "relative", "0001-root.patch"), patch, ignoreCase);
        Assert.Equal("Subject: [PATCH] root", Subject(patch));
    }

    [Fact]
    public async Task A_case_variant_of_an_id_does_not_reorder_the_patches()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        var second = await _environment.CommitFileAsync(repository, "b.txt", "b", "second");
        var layout = await LayoutAsync(repository);
        var output = Path.Combine(_environment.Root, "out");

        var (result, files) = await GitPatches.FormatAsync(
            _environment.Runner,
            layout,
            [first, second, first.ToUpperInvariant()],
            output
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(2, files.Count);
        Assert.Contains("Subject: [PATCH 1/2] first", await File.ReadAllTextAsync(files[0]));
    }

    [Fact]
    public async Task Merge_commits_produce_no_patch_and_unknown_commits_fail()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "a\n", "root");
        await _environment.GitAsync(repository, "switch", "-q", "-c", "side");
        var side = await _environment.CommitFileAsync(repository, "s.txt", "s\n", "side");
        await _environment.GitAsync(repository, "switch", "-q", "main");
        await _environment.CommitFileAsync(repository, "m.txt", "m\n", "main work");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge side", "side");
        var merge = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        var layout = await LayoutAsync(repository);
        var output = Path.Combine(_environment.Root, "out");

        var (result, files) = await GitPatches.FormatAsync(_environment.Runner, layout, [side, merge], output);
        var (failed, none) = await GitPatches.FormatAsync(
            _environment.Runner,
            layout,
            ["0123456789012345678901234567890123456789"],
            output
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("0001-side.patch", Path.GetFileName(Assert.Single(files)));
        Assert.False(failed.Success);
        Assert.Empty(none);
        await Assert.ThrowsAsync<ArgumentException>(() => GitPatches.FormatAsync(_environment.Runner, layout, [], output));
        await Assert.ThrowsAsync<ArgumentException>(() => GitPatches.FormatAsync(_environment.Runner, layout, ["--all"], output));
        await Assert.ThrowsAsync<ArgumentException>(() => GitPatches.FormatAsync(_environment.Runner, layout, ["HEAD"], output));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitPatches.FormatAsync(_environment.Runner, layout, [side + ".." + merge], output)
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitPatches.FormatAsync(_environment.Runner, layout, [side[..7]], output)
        );
    }

    [Theory]
    [InlineData(39)]
    [InlineData(41)]
    [InlineData(64)]
    public async Task An_id_that_is_not_the_repositorys_full_length_is_refused(int length)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await LayoutAsync(repository);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitPatches.FormatAsync(_environment.Runner, layout, [new string('a', length)], Path.Combine(_environment.Root, "out"))
        );
    }

    [Fact]
    public async Task A_sha256_repository_takes_full_length_ids_only()
    {
        var repository = await _environment.InitRepositoryAsync("sha256", "--object-format=sha256");
        var sha = await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var layout = await LayoutAsync(repository);
        var output = Path.Combine(_environment.Root, "out");
        Assert.Equal(64, sha.Length);

        var (result, files) = await GitPatches.FormatAsync(_environment.Runner, layout, [sha], output);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Single(files);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitPatches.FormatAsync(_environment.Runner, layout, [sha[..40]], output)
        );
    }

    // main holds f.txt "a b c"; patch changes b to B on a side branch. With conflicting, main changes b to X first.
    private async Task<(string Repository, RepositoryLayout Layout, string Patch)> PatchAsync(bool conflicting)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "a\nb\nc\n", "base");
        await _environment.GitAsync(repository, "switch", "-q", "-c", "topic");
        var topic = await _environment.CommitFileAsync(repository, "f.txt", "a\nB\nc\n", "topic");
        await _environment.GitAsync(repository, "switch", "-q", "main");
        if (conflicting)
            await _environment.CommitFileAsync(repository, "f.txt", "a\nX\nc\n", "conflicting");
        var layout = await LayoutAsync(repository);
        var (result, files) = await GitPatches.FormatAsync(
            _environment.Runner,
            layout,
            [topic],
            Path.Combine(_environment.Root, "p")
        );
        Assert.True(result.Success, result.Run.StandardError);
        return (repository, layout, Assert.Single(files));
    }

    private Task<string> StatusAsync(string repository) => _environment.GitAsync(repository, "status", "--porcelain");

    [Fact]
    public async Task A_clean_patch_is_checked_applied_to_the_work_tree_or_merged_into_the_index()
    {
        var (repository, layout, patch) = await PatchAsync(conflicting: false);

        var checkedOnly = await GitPatches.ApplyAsync(_environment.Runner, layout, patch, true, false);
        Assert.True(checkedOnly.Success, checkedOnly.Run.StandardError);
        Assert.Equal("", await StatusAsync(repository));

        var plain = await GitPatches.ApplyAsync(_environment.Runner, layout, patch, false, false);
        Assert.True(plain.Success, plain.Run.StandardError);
        Assert.Equal(" M f.txt", await StatusAsync(repository));
        Assert.Equal("a\nB\nc\n", await File.ReadAllTextAsync(Path.Combine(repository, "f.txt")));

        await _environment.GitAsync(repository, "checkout", "--", "f.txt");
        var threeWay = await GitPatches.ApplyAsync(_environment.Runner, layout, patch, false, true);
        Assert.True(threeWay.Success, threeWay.Run.StandardError);
        Assert.Equal("M  f.txt", await StatusAsync(repository));
    }

    [Fact]
    public async Task A_conflicting_patch_is_refused_or_left_as_an_unmerged_file()
    {
        var (repository, layout, patch) = await PatchAsync(conflicting: true);

        var plainCheck = await GitPatches.ApplyAsync(_environment.Runner, layout, patch, true, false);
        var threeWayCheck = await GitPatches.ApplyAsync(_environment.Runner, layout, patch, true, true);

        Assert.Equal(GitErrorKind.Unknown, plainCheck.Error);
        Assert.Contains("patch does not apply", plainCheck.Run.StandardError);
        Assert.Equal((GitErrorKind.Conflict, true), (threeWayCheck.Error, threeWayCheck.Run.Success));
        Assert.Equal("", await StatusAsync(repository));

        var threeWay = await GitPatches.ApplyAsync(_environment.Runner, layout, patch, false, true);

        Assert.Equal(GitErrorKind.Conflict, threeWay.Error);
        Assert.Equal("UU f.txt", await StatusAsync(repository));
        Assert.Contains("<<<<<<< ours", await File.ReadAllTextAsync(Path.Combine(repository, "f.txt")));
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.False((await GitPatches.ApplyAsync(_environment.Runner, layout, patch + ".missing", true, false)).Success);
    }

    [Fact]
    public void A_three_way_apply_conflict_is_classified_as_a_conflict()
    {
        // git 2.53's stderr for "git apply --3way" with a conflict (probe, 2026-10-06); it exits 1.
        var run = new GitRunResult(
            ["apply", "--3way", "p.patch"],
            1,
            [],
            "Applied patch to 'f.txt' with conflicts.\nU f.txt\n",
            TimeSpan.Zero
        );

        Assert.Equal(GitErrorKind.Conflict, GitErrorClassifier.Classify(run));
    }

    public void Dispose() => _environment.Dispose();
}
