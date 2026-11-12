using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Listing;
using Darkraise.Git.Submodules;

namespace Darkraise.Tests.Git;

public sealed class GitSubmodulesTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // The isolated runner allows the file transport everywhere; this one has git's real default back, so the tests
    // see what a user's git does with local URLs inside submodule commands.
    private GitRunner DefaultFileTransportRunner() =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = new GitIsolation(_environment.Home) { ExtraConfig = ["protocol.file.allow=user"] },
            }
        );

    private sealed class RecordingProgress : IProgress<GitProgress>
    {
        private readonly List<GitProgress> _items = [];

        public IReadOnlyList<GitProgress> Items
        {
            get
            {
                lock (_items)
                    return [.. _items];
            }
        }

        public void Report(GitProgress value)
        {
            lock (_items)
                _items.Add(value);
        }
    }

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private static string FileUrl(string path) => new Uri(path).AbsoluteUri;

    // super records lib at libs/lib through a file:// URL (so clones report progress), and lib records inner at
    // nested; clone is a fresh clone of super with no submodule initialized.
    private async Task<(string Library, string Super, string Clone)> BuildNestedAsync()
    {
        var inner = await _environment.InitRepositoryAsync("inner");
        await _environment.CommitFileAsync(inner, "inner.txt", "inner\n", "inner");
        var library = await _environment.InitRepositoryAsync("lib");
        await _environment.CommitFileAsync(library, "lib.txt", "lib\n", "lib");
        await _environment.GitAsync(library, "submodule", "add", "-q", "--", inner, "nested");
        await _environment.GitAsync(library, "commit", "-q", "-m", "nested");
        var super = await _environment.InitRepositoryAsync("super");
        await _environment.CommitFileAsync(super, "app.txt", "app\n", "app");
        var added = await GitSubmodules.AddAsync(_environment.Runner, await LayoutAsync(super), FileUrl(library), "libs/lib");
        Assert.True(added.Success, added.Run.StandardError);
        await _environment.GitAsync(super, "commit", "-q", "-m", "submodule");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", super, clone);
        return (library, super, clone);
    }

    [Fact]
    public async Task A_local_path_is_added_where_gits_default_refuses_the_file_transport()
    {
        var library = await _environment.InitRepositoryAsync("lib");
        await _environment.CommitFileAsync(library, "lib.txt", "lib\n", "lib");
        var super = await _environment.InitRepositoryAsync("super");
        await _environment.CommitFileAsync(super, "app.txt", "app\n", "app");
        var runner = DefaultFileTransportRunner();
        var plain = await runner.RunAsync(
            new GitInvocation(super, ["submodule", "add", "--", library, "plain"]) { IsRead = false }
        );
        Assert.Contains("transport 'file' not allowed", plain.StandardError);

        var added = await GitSubmodules.AddAsync(runner, await LayoutAsync(super), library, "libs/my lib");

        Assert.True(added.Success, added.Run.StandardError);
        Assert.True(File.Exists(Path.Combine(super, "libs", "my lib", "lib.txt")));
        var submodule = Assert.Single(await GitListing.SubmodulesAsync(_environment.Runner, await LayoutAsync(super)));
        Assert.Equal(("libs/my lib", library, SubmoduleState.Current), (submodule.Path, submodule.Url, submodule.State));
        Assert.Contains("A  .gitmodules", await _environment.GitAsync(super, "status", "--short"));
    }

    [Fact]
    public async Task Update_initializes_nested_submodules_and_reports_progress()
    {
        var (_, _, clone) = await BuildNestedAsync();
        var progress = new RecordingProgress();

        var updated = await GitSubmodules.UpdateAsync(_environment.Runner, await LayoutAsync(clone), [], true, true, progress);

        Assert.True(updated.Success, updated.Run.StandardError);
        Assert.Equal("lib\n", await File.ReadAllTextAsync(Path.Combine(clone, "libs", "lib", "lib.txt")));
        Assert.Equal("inner\n", await File.ReadAllTextAsync(Path.Combine(clone, "libs", "lib", "nested", "inner.txt")));
        Assert.Contains(progress.Items, item => item.Phase == "Receiving objects");
        Assert.Equal(
            SubmoduleState.Current,
            Assert.Single(await GitListing.SubmodulesAsync(_environment.Runner, await LayoutAsync(clone))).State
        );
    }

    [Fact]
    public async Task Update_touches_only_what_init_paths_and_recursion_ask_for()
    {
        var (_, _, clone) = await BuildNestedAsync();
        var layout = await LayoutAsync(clone);
        var libraryFile = Path.Combine(clone, "libs", "lib", "lib.txt");
        var nestedFile = Path.Combine(clone, "libs", "lib", "nested", "inner.txt");

        var withoutInit = await GitSubmodules.UpdateAsync(_environment.Runner, layout, [], false, true);
        Assert.True(withoutInit.Success, withoutInit.Run.StandardError);
        Assert.False(File.Exists(libraryFile));

        var shallow = await GitSubmodules.UpdateAsync(_environment.Runner, layout, ["libs/lib"], true, false);
        Assert.True(shallow.Success, shallow.Run.StandardError);
        Assert.True(File.Exists(libraryFile));
        Assert.False(File.Exists(nestedFile));

        var deep = await GitSubmodules.UpdateAsync(_environment.Runner, layout, ["libs/lib"], true, true);
        Assert.True(deep.Success, deep.Run.StandardError);
        Assert.True(File.Exists(nestedFile));
    }

    [Fact]
    public async Task Update_keeps_gits_default_for_file_urls_the_repository_brought_in()
    {
        var (_, _, clone) = await BuildNestedAsync();

        var updated = await GitSubmodules.UpdateAsync(DefaultFileTransportRunner(), await LayoutAsync(clone), [], true, true);

        Assert.False(updated.Success);
        Assert.Equal(GitErrorKind.Unknown, updated.Error);
        Assert.Contains("transport 'file' not allowed", updated.Run.StandardError);
    }

    [Fact]
    public async Task Deinit_refuses_local_modifications_unless_forced()
    {
        var (_, _, clone) = await BuildNestedAsync();
        var layout = await LayoutAsync(clone);
        Assert.True((await GitSubmodules.UpdateAsync(_environment.Runner, layout, [], true, false)).Success);
        var libraryFile = Path.Combine(clone, "libs", "lib", "lib.txt");
        var untrackedFile = Path.Combine(clone, "libs", "lib", "notes.txt");
        await File.WriteAllTextAsync(untrackedFile, "notes\n");

        // An untracked file alone is enough for git to refuse.
        var refusedUntracked = await GitSubmodules.DeinitAsync(_environment.Runner, layout, "libs/lib", false);
        Assert.False(refusedUntracked.Success);
        Assert.Contains("contains local modifications", refusedUntracked.Run.StandardError);
        Assert.True(File.Exists(untrackedFile));

        await File.WriteAllTextAsync(libraryFile, "edited\n");
        var refused = await GitSubmodules.DeinitAsync(_environment.Runner, layout, "libs/lib", false);
        Assert.False(refused.Success);
        Assert.Contains("contains local modifications", refused.Run.StandardError);
        Assert.Equal("edited\n", await File.ReadAllTextAsync(libraryFile));

        var forced = await GitSubmodules.DeinitAsync(_environment.Runner, layout, "libs/lib", true);

        Assert.True(forced.Success, forced.Run.StandardError);
        Assert.False(File.Exists(libraryFile));
        Assert.False(File.Exists(untrackedFile));
        Assert.Equal(
            SubmoduleState.NotInitialized,
            Assert.Single(await GitListing.SubmodulesAsync(_environment.Runner, layout)).State
        );
        var url = await _environment.Runner.RunAsync(new GitInvocation(clone, ["config", "--get", "submodule.libs/lib.url"]));
        Assert.Equal(1, url.ExitCode);
    }

    [Fact]
    public async Task Deinit_rejects_a_path_git_would_read_as_every_submodule()
    {
        var (_, _, clone) = await BuildNestedAsync();
        var layout = await LayoutAsync(clone);
        Assert.True((await GitSubmodules.UpdateAsync(_environment.Runner, layout, [], true, false)).Success);

        foreach (var path in new[] { ".", "libs/..", "libs/lib/..", clone })
            await Assert.ThrowsAsync<ArgumentException>(() => GitSubmodules.DeinitAsync(_environment.Runner, layout, path, true));

        Assert.Equal(SubmoduleState.Current, Assert.Single(await GitListing.SubmodulesAsync(_environment.Runner, layout)).State);
    }

    [Fact]
    public async Task Set_url_rewrites_gitmodules_the_config_and_the_submodule_remote()
    {
        var (library, _, clone) = await BuildNestedAsync();
        var layout = await LayoutAsync(clone);
        Assert.True((await GitSubmodules.UpdateAsync(_environment.Runner, layout, [], true, false)).Success);

        var changed = await GitSubmodules.SetUrlAsync(_environment.Runner, layout, "libs/lib", library);

        Assert.True(changed.Success, changed.Run.StandardError);
        Assert.Equal(library, Assert.Single(await GitListing.SubmodulesAsync(_environment.Runner, layout)).Url);
        Assert.Equal(library, await _environment.GitAsync(clone, "config", "--get", "submodule.libs/lib.url"));
        Assert.Equal(
            library,
            await _environment.GitAsync(Path.Combine(clone, "libs", "lib"), "config", "--get", "remote.origin.url")
        );
        Assert.False((await GitSubmodules.SetUrlAsync(_environment.Runner, layout, "nope", library)).Success);
    }

    [Fact]
    public async Task Sync_copies_edited_gitmodules_urls_into_the_config_recursively()
    {
        var (_, _, clone) = await BuildNestedAsync();
        var layout = await LayoutAsync(clone);
        Assert.True((await GitSubmodules.UpdateAsync(_environment.Runner, layout, [], true, true)).Success);
        var moved = Path.Combine(_environment.Root, "moved lib");
        await _environment.GitAsync(clone, "config", "-f", ".gitmodules", "submodule.libs/lib.url", moved);

        var synced = await GitSubmodules.SyncAsync(_environment.Runner, layout);

        Assert.True(synced.Success, synced.Run.StandardError);
        Assert.Equal(moved, await _environment.GitAsync(clone, "config", "--get", "submodule.libs/lib.url"));
        Assert.Equal(
            moved,
            await _environment.GitAsync(Path.Combine(clone, "libs", "lib"), "config", "--get", "remote.origin.url")
        );
        Assert.Contains("Synchronizing submodule url for 'libs/lib/nested'", synced.Run.OutputText);
    }

    [Fact]
    public async Task Add_reports_clone_progress()
    {
        var library = await _environment.InitRepositoryAsync("lib");
        await _environment.CommitFileAsync(library, "lib.txt", "lib\n", "lib");
        var super = await _environment.InitRepositoryAsync("super");
        await _environment.CommitFileAsync(super, "app.txt", "app\n", "app");
        var progress = new RecordingProgress();

        var added = await GitSubmodules.AddAsync(
            _environment.Runner,
            await LayoutAsync(super),
            FileUrl(library),
            "libs/lib",
            progress
        );

        Assert.True(added.Success, added.Run.StandardError);
        Assert.Contains(progress.Items, item => item.Phase == "Receiving objects");
    }

    [Fact]
    public async Task Paths_with_glob_characters_name_only_that_submodule()
    {
        var library = await _environment.InitRepositoryAsync("lib");
        await _environment.CommitFileAsync(library, "lib.txt", "lib\n", "lib");
        var super = await _environment.InitRepositoryAsync("super");
        await _environment.CommitFileAsync(super, "app.txt", "app\n", "app");
        // Literal pathspecs only for this setup: they keep "[a]" from also reading as the glob that matches "a".
        await _environment.GitAsync(super, "--literal-pathspecs", "submodule", "add", "-q", "--", library, "[a]");
        await _environment.GitAsync(super, "--literal-pathspecs", "submodule", "add", "-q", "--", library, "a");
        await _environment.GitAsync(super, "commit", "-q", "-m", "submodules");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", super, clone);
        var layout = await LayoutAsync(clone);
        var bracketed = Path.Combine(clone, "[a]", "lib.txt");
        var plain = Path.Combine(clone, "a", "lib.txt");

        var updated = await GitSubmodules.UpdateAsync(_environment.Runner, layout, ["[a]"], true, false);

        Assert.True(updated.Success, updated.Run.StandardError);
        Assert.True(File.Exists(bracketed));
        Assert.False(File.Exists(plain));
        Assert.True((await GitSubmodules.UpdateAsync(_environment.Runner, layout, ["a"], true, false)).Success);
        var removed = await GitSubmodules.DeinitAsync(_environment.Runner, layout, "[a]", force: true);
        Assert.True(removed.Success, removed.Run.StandardError);
        Assert.False(File.Exists(bracketed));
        Assert.True(File.Exists(plain));
    }

    public void Dispose() => _environment.Dispose();
}
