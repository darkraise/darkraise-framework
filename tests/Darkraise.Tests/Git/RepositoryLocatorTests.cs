using Darkraise.Git.Layout;

namespace Darkraise.Tests.Git;

public sealed class RepositoryLocatorTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // %TEMP% may be reported in 8.3 form while git reports long paths, so compare the part under Root.
    private static void AssertPathEndsWith(string? actual, params string[] segments)
    {
        Assert.NotNull(actual);
        Assert.EndsWith(
            Path.Combine(segments),
            actual,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal
        );
    }

    private async Task<RepositoryLayout> OpenAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, $"{result.Error}: {result.Message}");
        return result.Layout;
    }

    [Fact]
    public async Task A_normal_repository_resolves_from_its_root_and_from_a_subdirectory()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "src/a.txt", "a", "first");

        var fromRoot = await OpenAsync(repository);
        var fromSubdirectory = await OpenAsync(Path.Combine(repository, "src"));

        AssertPathEndsWith(fromRoot.WorkTree, "repo");
        AssertPathEndsWith(fromRoot.GitDir, "repo", ".git");
        Assert.Equal(fromRoot.GitDir, fromRoot.CommonDir);
        Assert.False(fromRoot.IsBare);
        Assert.False(fromRoot.IsLinkedWorktree);
        Assert.False(fromRoot.IsSubmodule);
        Assert.Equal(ObjectFormat.Sha1, fromRoot.ObjectFormat);
        Assert.Equal(RefStorage.Files, fromRoot.RefStorage);
        Assert.Equal(fromRoot.WorkTree, fromRoot.CommandDirectory);
        Assert.Equal(fromRoot, fromSubdirectory);
    }

    [Fact]
    public async Task A_bare_repository_has_no_work_tree()
    {
        var repository = await _environment.InitRepositoryAsync("bare.git", "--bare");

        var layout = await OpenAsync(repository);

        Assert.True(layout.IsBare);
        Assert.Null(layout.WorkTree);
        AssertPathEndsWith(layout.GitDir, "bare.git");
        Assert.Equal(layout.GitDir, layout.CommandDirectory);
    }

    [Fact]
    public async Task A_linked_worktree_points_at_the_main_common_dir()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        await _environment.GitAsync(repository, "worktree", "add", "-q", Path.Combine(_environment.Root, "wt"), "-b", "wt");

        var layout = await OpenAsync(Path.Combine(_environment.Root, "wt"));

        Assert.True(layout.IsLinkedWorktree);
        AssertPathEndsWith(layout.WorkTree, "wt");
        AssertPathEndsWith(layout.GitDir, "repo", ".git", "worktrees", "wt");
        AssertPathEndsWith(layout.CommonDir, "repo", ".git");
    }

    [Fact]
    public async Task A_submodule_reports_its_modules_git_dir()
    {
        var library = await _environment.InitRepositoryAsync("library");
        await _environment.CommitFileAsync(library, "lib.txt", "lib", "library");
        var super = await _environment.InitRepositoryAsync("super");
        await _environment.CommitFileAsync(super, "app.txt", "app", "app");
        await _environment.GitAsync(super, "submodule", "add", "-q", library, "mod");

        var layout = await OpenAsync(Path.Combine(super, "mod"));

        Assert.True(layout.IsSubmodule);
        Assert.False(layout.IsLinkedWorktree);
        AssertPathEndsWith(layout.WorkTree, "super", "mod");
        AssertPathEndsWith(layout.GitDir, "super", ".git", "modules", "mod");
    }

    [Fact]
    public async Task Object_format_and_ref_storage_are_detected()
    {
        var sha256 = await _environment.InitRepositoryAsync("sha256", "--object-format=sha256");
        var reftable = await _environment.InitRepositoryAsync("reftable", "--ref-format=reftable");

        Assert.Equal(ObjectFormat.Sha256, (await OpenAsync(sha256)).ObjectFormat);
        Assert.Equal(RefStorage.Reftable, (await OpenAsync(reftable)).RefStorage);
    }

    [Fact]
    public async Task A_stray_reftable_directory_does_not_change_ref_storage()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        Directory.CreateDirectory(Path.Combine(repository, ".git", "reftable"));

        Assert.Equal(RefStorage.Files, (await OpenAsync(repository)).RefStorage);
    }

    [Fact]
    public async Task Missing_and_plain_directories_are_reported()
    {
        var plain = _environment.CreateDirectory("plain");

        var missing = await RepositoryLocator.OpenAsync(_environment.Runner, Path.Combine(_environment.Root, "nope"));
        var notRepository = await RepositoryLocator.OpenAsync(_environment.Runner, plain);

        Assert.Equal(RepositoryOpenError.NotFound, missing.Error);
        Assert.False(missing.Success);
        Assert.Equal(RepositoryOpenError.NotARepository, notRepository.Error);
        Assert.Contains("not a git repository", notRepository.Message);
    }

    [Theory]
    [InlineData("fatal: detected dubious ownership in repository at 'D:/share/repo'", RepositoryOpenError.DubiousOwnership)]
    [InlineData("fatal: not a git repository (or any of the parent directories): .git", RepositoryOpenError.NotARepository)]
    [InlineData("fatal: something else", RepositoryOpenError.GitFailed)]
    public void Classify_maps_git_errors(string standardError, RepositoryOpenError expected)
    {
        Assert.Equal(expected, RepositoryLocator.Classify(standardError));
    }

    public void Dispose() => _environment.Dispose();
}
