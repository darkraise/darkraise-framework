using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class ObjectDirectoriesTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // git count-objects -v prints one "alternate: <path>" line per alternate it loaded, in its own order.
    private async Task<List<string>> GitAlternatesAsync(string repository)
    {
        var output = await _environment.GitAsync(repository, "count-objects", "-v");
        return output
            .Split('\n')
            .Where(line => line.StartsWith("alternate: ", StringComparison.Ordinal))
            .Select(line => ObjectDirectories.Normalize(line["alternate: ".Length..]))
            .ToList();
    }

    // git reports real paths, while %TEMP% may be in 8.3 form and macOS's temp folder sits behind the /var
    // symbolic link, so paths are compared from the test root's own folder name down.
    private List<string> UnderRoot(IEnumerable<string> paths)
    {
        var marker = Path.DirectorySeparatorChar + Path.GetFileName(_environment.Root) + Path.DirectorySeparatorChar;
        return paths
            .Select(path =>
            {
                var at = path.IndexOf(marker, StringComparison.Ordinal);
                Assert.True(at >= 0, $"'{path}' is not under the test root");
                return path[(at + marker.Length)..];
            })
            .ToList();
    }

    private static void WriteAlternates(string objectsDirectory, string content) =>
        File.WriteAllText(Path.Combine(objectsDirectory, "info", "alternates"), content);

    [Fact]
    public async Task A_repository_without_alternates_resolves_to_its_own_objects_directory()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var objects = Path.Combine(repository, ".git", "objects");

        var directories = ObjectDirectories.Resolve(objects);

        Assert.Equal(new[] { ObjectDirectories.Normalize(objects) }, directories);
        Assert.Empty(await GitAlternatesAsync(repository));
    }

    [Fact]
    public async Task A_shared_clone_lists_its_source_after_itself()
    {
        var source = await _environment.InitRepositoryAsync("source");
        await _environment.CommitFileAsync(source, "a.txt", "a", "first");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--shared", source, clone);

        var directories = ObjectDirectories.Resolve(Path.Combine(clone, ".git", "objects"));

        Assert.Equal(ObjectDirectories.Normalize(Path.Combine(clone, ".git", "objects")), directories[0]);
        Assert.Equal(UnderRoot(await GitAlternatesAsync(clone)), UnderRoot(directories.Skip(1)));
        Assert.Equal(Path.Combine("source", ".git", "objects"), Assert.Single(UnderRoot(directories.Skip(1))));
    }

    [Fact]
    public async Task Nested_alternates_stop_at_the_depth_git_stops_at()
    {
        var stores = new List<string>();
        for (var i = 0; i <= 8; i++)
            stores.Add(await _environment.InitRepositoryAsync($"a{i}.git", "--bare"));
        for (var i = 0; i < 8; i++)
            WriteAlternates(Path.Combine(stores[i], "objects"), $"../../a{i + 1}.git/objects\n");

        var fromFirst = ObjectDirectories.Resolve(Path.Combine(stores[0], "objects"));
        var fromThird = ObjectDirectories.Resolve(Path.Combine(stores[2], "objects"));

        // a0 reaches a1..a6 (six levels); a2 reaches a3..a8.
        Assert.Equal(7, fromFirst.Count);
        Assert.Equal(UnderRoot(await GitAlternatesAsync(stores[0])), UnderRoot(fromFirst.Skip(1)));
        Assert.Equal(7, fromThird.Count);
        Assert.Equal(UnderRoot(await GitAlternatesAsync(stores[2])), UnderRoot(fromThird.Skip(1)));
    }

    [Fact]
    public async Task A_cycle_between_two_stores_terminates()
    {
        var first = await _environment.InitRepositoryAsync("c1.git", "--bare");
        var second = await _environment.InitRepositoryAsync("c2.git", "--bare");
        WriteAlternates(Path.Combine(first, "objects"), "../../c2.git/objects\n");
        WriteAlternates(Path.Combine(second, "objects"), "../../c1.git/objects\n");

        var directories = ObjectDirectories.Resolve(Path.Combine(first, "objects"));

        Assert.Equal(2, directories.Count);
        Assert.Equal(UnderRoot(await GitAlternatesAsync(first)), UnderRoot(directories.Skip(1)));
    }

    [Fact]
    public async Task Alternates_differing_only_in_case_both_resolve_on_a_case_sensitive_volume()
    {
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            Assert.Skip("This volume does not tell paths apart by case.");
        var main = await _environment.InitRepositoryAsync("main");
        var lower = _environment.CreateDirectory("store/objects");
        var upper = _environment.CreateDirectory("STORE/objects");
        await File.WriteAllTextAsync(Path.Combine(main, ".git", "objects", "info", "alternates"), $"{lower}\n{upper}\n");

        var directories = ObjectDirectories.Resolve(Path.Combine(main, ".git", "objects"));

        Assert.Equal(3, directories.Count);
    }

    [Fact]
    public async Task Comments_blank_lines_missing_stores_and_quoted_paths_follow_git()
    {
        var main = await _environment.InitRepositoryAsync("main.git", "--bare");
        await _environment.InitRepositoryAsync("with space.git", "--bare");
        var absolute = await _environment.InitRepositoryAsync("absolute.git", "--bare");
        WriteAlternates(
            Path.Combine(main, "objects"),
            "# a comment\n\n../../missing.git/objects\n\"../../with space.git/objects\"\n"
                + Path.Combine(absolute, "objects").Replace('\\', '/')
                + "\n"
        );

        var directories = ObjectDirectories.Resolve(Path.Combine(main, "objects"));

        Assert.Equal(
            new[] { Path.Combine("with space.git", "objects"), Path.Combine("absolute.git", "objects") },
            UnderRoot(directories.Skip(1))
        );
        Assert.Equal(UnderRoot(await GitAlternatesAsync(main)), UnderRoot(directories.Skip(1)));
    }

    [Fact]
    public async Task An_alternates_line_with_a_nul_character_is_skipped()
    {
        var main = await _environment.InitRepositoryAsync("main.git", "--bare");
        var other = await _environment.InitRepositoryAsync("other.git", "--bare");
        WriteAlternates(Path.Combine(main, "objects"), "bad\0path\n" + Path.Combine(other, "objects").Replace('\\', '/') + "\n");

        var directories = ObjectDirectories.Resolve(Path.Combine(main, "objects"));

        Assert.Equal(new[] { Path.Combine("other.git", "objects") }, UnderRoot(directories.Skip(1)));
    }

    [Fact]
    public async Task An_alternates_file_locked_by_another_process_is_skipped()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses an open that conflicts with FileShare.None.");
        var main = await _environment.InitRepositoryAsync("main.git", "--bare");
        var other = await _environment.InitRepositoryAsync("other.git", "--bare");
        var alternates = Path.Combine(main, "objects", "info", "alternates");
        WriteAlternates(Path.Combine(main, "objects"), Path.Combine(other, "objects").Replace('\\', '/') + "\n");

        using (new FileStream(alternates, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Empty(ObjectDirectories.Resolve(Path.Combine(main, "objects")).Skip(1));

        Assert.Single(ObjectDirectories.Resolve(Path.Combine(main, "objects")).Skip(1));
    }

    [Theory]
    [InlineData("\"plain\"", "plain")]
    [InlineData("\"tab\\there\"", "tab\there")]
    [InlineData("\"quote\\\"and\\\\slash\"", "quote\"and\\slash")]
    [InlineData("\"caf\\303\\251\"", "café")]
    public void TryUnquote_decodes_c_style_escapes(string quoted, string expected)
    {
        Assert.True(ObjectDirectories.TryUnquote(quoted, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("\"unterminated")]
    [InlineData("\"bad \\q escape\"")]
    [InlineData("\"short \\30\"")]
    public void TryUnquote_rejects_malformed_input(string quoted)
    {
        Assert.False(ObjectDirectories.TryUnquote(quoted, out _));
    }

    [Fact]
    public async Task Alternates_differing_only_in_case_resolve_once_on_a_case_insensitive_volume()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
            Assert.Skip("This volume tells paths apart by case.");
        var main = await _environment.InitRepositoryAsync("main");
        var store = _environment.CreateDirectory("store/objects");
        await File.WriteAllTextAsync(
            Path.Combine(main, ".git", "objects", "info", "alternates"),
            $"{store}\n{store.ToUpperInvariant()}\n"
        );

        var directories = ObjectDirectories.Resolve(Path.Combine(main, ".git", "objects"));

        Assert.Equal(2, directories.Count);
    }

    public void Dispose() => _environment.Dispose();
}
