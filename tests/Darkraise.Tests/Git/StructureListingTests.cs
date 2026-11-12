using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Listing;

namespace Darkraise.Tests.Git;

public sealed class StructureListingTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private static void AssertSamePath(string expected, string actual) =>
        Assert.Equal(Path.GetFullPath(expected), actual, ignoreCase: true);

    // super records two submodules, one with a space in its path; clone has neither initialized.
    private async Task<(string Library, string Clone)> BuildSubmodulesAsync()
    {
        var library = await _environment.InitRepositoryAsync("library");
        await _environment.CommitFileAsync(library, "lib.txt", "lib", "library");
        var other = await _environment.InitRepositoryAsync("other");
        await _environment.CommitFileAsync(other, "other.txt", "other", "other");
        var super = await _environment.InitRepositoryAsync("super");
        await _environment.CommitFileAsync(super, "app.txt", "app", "app");
        await _environment.GitAsync(super, "submodule", "add", "-q", library, "sub one");
        await _environment.GitAsync(super, "submodule", "add", "-q", "--name", "other.name", other, "libs/other");
        await _environment.GitAsync(super, "commit", "-q", "-m", "submodules");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", super, clone);
        return (library, clone);
    }

    [Fact]
    public async Task Submodules_report_their_initialization_state()
    {
        var (library, clone) = await BuildSubmodulesAsync();
        var recorded = await _environment.GitAsync(clone, "rev-parse", "HEAD:sub one");

        var fresh = await GitListing.SubmodulesAsync(_environment.Runner, await LayoutAsync(clone));
        await _environment.GitAsync(clone, "submodule", "update", "-q", "--init", "--", "sub one");
        var current = await GitListing.SubmodulesAsync(_environment.Runner, await LayoutAsync(clone));
        var moved = await _environment.CommitFileAsync(Path.Combine(clone, "sub one"), "new.txt", "new", "inside");
        var modified = await GitListing.SubmodulesAsync(_environment.Runner, await LayoutAsync(clone));

        Assert.Equal(new[] { "libs/other", "sub one" }, fresh.Select(submodule => submodule.Path));
        Assert.Equal(new[] { "other.name", "sub one" }, fresh.Select(submodule => submodule.Name));
        Assert.Equal(library, fresh[1].Url);
        Assert.All(fresh, submodule => Assert.Equal(SubmoduleState.NotInitialized, submodule.State));
        Assert.Equal(recorded, fresh[1].Sha);
        Assert.Equal((SubmoduleState.Current, recorded), (current[1].State, current[1].Sha));
        Assert.Equal(SubmoduleState.NotInitialized, current[0].State);
        Assert.Equal((SubmoduleState.Modified, moved), (modified[1].State, modified[1].Sha));
    }

    [Fact]
    public async Task A_conflicting_submodule_update_is_reported()
    {
        var library = await _environment.InitRepositoryAsync("library");
        await _environment.CommitFileAsync(library, "lib.txt", "base", "base");
        var super = await _environment.InitRepositoryAsync("super");
        await _environment.CommitFileAsync(super, "app.txt", "app", "app");
        await _environment.GitAsync(super, "submodule", "add", "-q", library, "mod");
        await _environment.GitAsync(super, "commit", "-q", "-m", "submodule");
        await _environment.GitAsync(library, "branch", "y");
        var x = await _environment.CommitFileAsync(library, "lib.txt", "x", "x");
        await _environment.GitAsync(library, "checkout", "-q", "y");
        var y = await _environment.CommitFileAsync(library, "lib.txt", "y", "y");
        await _environment.GitAsync(super, "branch", "other");
        await _environment.GitAsync(super, "update-index", "--cacheinfo", $"160000,{x},mod");
        await _environment.GitAsync(super, "commit", "-q", "-m", "to x");
        await _environment.GitAsync(super, "checkout", "-q", "other");
        await _environment.GitAsync(super, "update-index", "--cacheinfo", $"160000,{y},mod");
        await _environment.GitAsync(super, "commit", "-q", "-m", "to y");
        var merge = await _environment.Runner.RunAsync(new GitInvocation(super, ["merge", "main"]) { IsRead = false });
        Assert.NotEqual(0, merge.ExitCode);

        var submodules = await GitListing.SubmodulesAsync(_environment.Runner, await LayoutAsync(super));

        Assert.Equal(SubmoduleState.Conflicted, Assert.Single(submodules).State);
    }

    [Fact]
    public async Task A_repository_without_submodules_and_a_bare_repository_list_none()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        var bare = await _environment.InitRepositoryAsync("bare.git", "--bare");

        Assert.Empty(await GitListing.SubmodulesAsync(_environment.Runner, await LayoutAsync(repository)));
        Assert.Empty(await GitListing.SubmodulesAsync(_environment.Runner, await LayoutAsync(bare)));
    }

    [Fact]
    public void Status_lines_match_declared_paths_that_contain_spaces()
    {
        var declared = GitListing.ParseGitmodules(
            "submodule.sub one.path\nsub one\0submodule.sub one.url\n../origin\0submodule.a.b.path\nsub\0"
        );

        var submodules = GitListing.ParseSubmoduleStatus(
            "+05f48407af3e35fc2b8921064cb0937d22b6b4bd sub one (heads/main-1-g05f4840)\n"
                + "-0b3429906e6116800da42b28109e9cdce7fbe31d sub\n"
                + "U0000000000000000000000000000000000000000 unknown\n",
            declared
        );

        Assert.Equal(new[] { ("sub one", "sub one", "../origin"), ("a.b", "sub", (string?)null) }, declared);
        Assert.Equal(
            new[]
            {
                new SubmoduleInfo(
                    "sub one",
                    "sub one",
                    "../origin",
                    "05f48407af3e35fc2b8921064cb0937d22b6b4bd",
                    SubmoduleState.Modified
                ),
                new SubmoduleInfo("sub", "a.b", null, "0b3429906e6116800da42b28109e9cdce7fbe31d", SubmoduleState.NotInitialized),
            },
            submodules
        );
    }

    [Fact]
    public async Task Worktrees_report_branches_detached_locked_and_prunable_entries()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var head = await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        // Built from the work tree git resolved, as the worktree paths git reports are: the temporary folder can be an
        // 8.3 short name on Windows or reached through a symlink (/var -> /private/var) on macOS.
        var resolved = (await LayoutAsync(repository)).WorkTree!;
        var root = Path.GetDirectoryName(resolved)!;
        var feature = Path.Combine(root, "wt feature");
        var detached = Path.Combine(root, "wt detached");
        var gone = Path.Combine(root, "wt gone");
        await _environment.GitAsync(repository, "worktree", "add", "-q", "-b", "feature", feature);
        await _environment.GitAsync(repository, "worktree", "add", "-q", "--detach", detached);
        await _environment.GitAsync(repository, "worktree", "lock", "--reason", "on a usb drive", detached);
        await _environment.GitAsync(repository, "worktree", "add", "-q", "--detach", gone);
        GitTestEnvironment.DeleteDirectory(gone);

        var worktrees = await GitListing.WorktreesAsync(_environment.Runner, await LayoutAsync(feature));

        // The main worktree comes first; linked ones follow in the order of their admin directory names.
        Assert.Equal(4, worktrees.Count);
        AssertSamePath(resolved, worktrees[0].Path);
        Assert.Equal(
            (head, "main", true, false, false),
            (worktrees[0].Head, worktrees[0].Branch, worktrees[0].IsMain, worktrees[0].IsDetached, worktrees[0].IsLocked)
        );
        WorktreeInfo At(string path) =>
            Assert.Single(
                worktrees,
                worktree => string.Equals(worktree.Path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)
            );
        Assert.Equal(("feature", false, head), (At(feature).Branch, At(feature).IsMain, At(feature).Head));
        Assert.Equal(
            ((string?)null, true, true, false),
            (At(detached).Branch, At(detached).IsDetached, At(detached).IsLocked, At(detached).IsPrunable)
        );
        Assert.True(At(gone).IsPrunable);
    }

    [Fact]
    public async Task A_bare_main_repository_is_listed_as_bare()
    {
        var bare = await _environment.InitRepositoryAsync("bare.git", "--bare");
        var seed = await _environment.InitRepositoryAsync("seed");
        await _environment.CommitFileAsync(seed, "a.txt", "a", "first");
        await _environment.GitAsync(seed, "push", "-q", bare, "main");
        var linked = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(bare, "worktree", "add", "-q", linked, "main");

        var worktrees = await GitListing.WorktreesAsync(_environment.Runner, await LayoutAsync(bare));

        Assert.Equal(2, worktrees.Count);
        Assert.Equal((true, true, (string?)null), (worktrees[0].IsMain, worktrees[0].IsBare, worktrees[0].Head));
        Assert.Equal(("main", false), (worktrees[1].Branch, worktrees[1].IsBare));
    }

    [Fact]
    public async Task A_gitlink_with_no_gitmodules_entry_does_not_fail_the_listing()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        await _environment.GitAsync(repository, "update-index", "--add", "--cacheinfo", $"160000,{head},declared");
        await _environment.GitAsync(repository, "update-index", "--add", "--cacheinfo", $"160000,{head},stray");
        await _environment.CommitFileAsync(
            repository,
            ".gitmodules",
            "[submodule \"x\"]\n\tpath = declared\n\turl = u\n",
            "modules"
        );
        var layout = await LayoutAsync(repository);

        var submodules = await GitListing.SubmodulesAsync(_environment.Runner, layout);

        Assert.Equal(new[] { "declared" }, submodules.Select(submodule => submodule.Path));
    }

    [Fact]
    public void A_status_fragment_from_a_path_holding_a_newline_is_skipped()
    {
        var sha = new string('a', 40);
        var output = $" {sha} declared (heads/main)\ntail of a path\n";

        var submodules = GitListing.ParseSubmoduleStatus(output, Declared("declared"));

        Assert.Equal(new[] { "declared" }, submodules.Select(submodule => submodule.Path));
    }

    [Fact]
    public void Fragments_after_an_unmatched_status_line_are_skipped_with_it()
    {
        var undeclared = new string('a', 40);
        var current = new string('c', 40);
        var output = $"+{undeclared} undeclared\nfrag one\nfrag two\n {current} other\n";

        var submodules = GitListing.ParseSubmoduleStatus(output, Declared("other"));

        var only = Assert.Single(submodules);
        Assert.Equal("other", only.Path);
        Assert.Equal(SubmoduleState.Current, only.State);
    }

    [Fact]
    public void A_declared_path_holding_a_newline_is_matched_across_its_status_lines()
    {
        var modified = new string('b', 40);
        var current = new string('c', 40);
        var output = $"+{modified} sub\nline (heads/main)\n {current} other\n";
        IReadOnlyList<(string Name, string Path, string? Url)> declared = [("n", "sub\nline", "u"), ("o", "other", null)];

        var submodules = GitListing.ParseSubmoduleStatus(output, declared);

        Assert.Equal(
            new[]
            {
                new SubmoduleInfo("sub\nline", "n", "u", modified, SubmoduleState.Modified),
                new SubmoduleInfo("other", "o", null, current, SubmoduleState.Current),
            },
            submodules
        );
    }

    private static IReadOnlyList<(string Name, string Path, string? Url)> Declared(string path) => [("x", path, "u")];

    [Fact]
    public void A_status_line_with_a_64_character_object_id_is_read()
    {
        var sha = new string('d', 64);

        var submodule = Assert.Single(GitListing.ParseSubmoduleStatus($"-{sha} declared\n", Declared("declared")));

        Assert.Equal((sha, SubmoduleState.NotInitialized), (submodule.Sha, submodule.State));
    }

    [Fact]
    public async Task A_gitlink_nested_under_a_declared_directory_does_not_fail_the_listing()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "dir/a.txt", "a", "first");
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        await _environment.GitAsync(repository, "update-index", "--add", "--cacheinfo", $"160000,{head},dir/inner");
        await _environment.CommitFileAsync(repository, ".gitmodules", "[submodule \"x\"]\n\tpath = dir\n\turl = u\n", "modules");
        var layout = await LayoutAsync(repository);

        Assert.Empty(await GitListing.SubmodulesAsync(_environment.Runner, layout));
    }

    public void Dispose() => _environment.Dispose();
}
