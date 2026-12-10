using System.Text;
using Darkraise.Git.Layout;
using Darkraise.Git.Status;

namespace Darkraise.Tests.Git;

public sealed class GitStatusTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private static StatusSnapshot Parse(params string[] records) =>
        GitStatus.Parse(Encoding.UTF8.GetBytes(string.Join('\0', records) + "\0"));

    private static StatusEntry Entry(
        string path,
        FileState index,
        FileState workTree,
        string? originalPath = null,
        SubmoduleChange submodule = SubmoduleChange.None
    ) => new(path, originalPath, index, workTree, false, false, submodule);

    private static StatusEntry Untracked(string path) =>
        new(path, null, FileState.None, FileState.None, true, false, SubmoduleChange.None);

    private static StatusEntry Conflicted(string path, FileState ours, FileState theirs) =>
        new(path, null, FileState.Unmerged | ours, FileState.Unmerged | theirs, false, true, SubmoduleChange.None);

    private const string Sha = "78981922613b2afb6025042ff6bd878ac1994e85";
    private const string Zero = "0000000000000000000000000000000000000000";

    [Fact]
    public void Ordinary_renamed_and_untracked_records_are_parsed()
    {
        var snapshot = Parse(
            $"# branch.oid {Sha}",
            "# branch.head main",
            $"1 .M N... 100644 100644 100644 {Sha} {Sha} a.txt",
            $"1 MM N... 100644 100644 100644 {Sha} {Sha} b.txt",
            $"2 R. N... 100644 100644 100644 {Sha} {Sha} R100 c renamed é.txt",
            "c.txt",
            $"1 D. N... 100644 000000 000000 {Sha} {Zero} d.txt",
            $"1 AM N... 000000 100644 100644 {Zero} {Sha} new.txt",
            $"1 .A N... 000000 000000 100644 {Zero} {Zero} ita.txt",
            "? dir/sub/u1.txt",
            "? dir/u 2.txt"
        );

        Assert.Equal(new BranchStatus("main", null, 0, 0, false), snapshot.Branch);
        Assert.Equal(
            new[]
            {
                Entry("a.txt", FileState.None, FileState.Modified),
                Entry("b.txt", FileState.Modified, FileState.Modified),
                Entry("c renamed é.txt", FileState.Renamed, FileState.None, "c.txt"),
                Entry("d.txt", FileState.Deleted, FileState.None),
                Entry("new.txt", FileState.Added, FileState.Modified),
                Entry("ita.txt", FileState.None, FileState.Added),
                Untracked("dir/sub/u1.txt"),
                Untracked("dir/u 2.txt"),
            },
            snapshot.Entries
        );
    }

    [Theory]
    [InlineData("# branch.head main|# branch.upstream origin/main|# branch.ab +1 -0", "main", "origin/main", 1, 0, false)]
    [InlineData("# branch.head topic|# branch.upstream origin/topic|# branch.ab +2 -3", "topic", "origin/topic", 2, 3, false)]
    [InlineData("# branch.head main|# branch.upstream origin/gone", "main", "origin/gone", 0, 0, false)]
    [InlineData("# branch.oid (initial)|# branch.head main", "main", null, 0, 0, false)]
    [InlineData("# branch.head (detached)", null, null, 0, 0, true)]
    public void Branch_headers_are_parsed(string records, string? head, string? upstream, int ahead, int behind, bool detached)
    {
        var snapshot = Parse(records.Split('|'));

        Assert.Equal(new BranchStatus(head, upstream, ahead, behind, detached), snapshot.Branch);
        Assert.Empty(snapshot.Entries);
    }

    [Fact]
    public void Unmerged_records_keep_both_sides()
    {
        var snapshot = Parse(
            $"u AA N... 000000 100644 100644 100644 {Zero} {Sha} {Sha} both.txt",
            $"u UU N... 100644 100644 100644 100644 {Sha} {Sha} {Sha} f.txt",
            $"u DU N... 100644 000000 100644 100644 {Sha} {Zero} {Sha} g.txt",
            $"u UD N... 100644 100644 000000 100644 {Sha} {Sha} {Zero} h with space.txt"
        );

        Assert.Equal(
            new[]
            {
                Conflicted("both.txt", FileState.Added, FileState.Added),
                Conflicted("f.txt", FileState.None, FileState.None),
                Conflicted("g.txt", FileState.Deleted, FileState.None),
                Conflicted("h with space.txt", FileState.None, FileState.Deleted),
            },
            snapshot.Entries
        );
    }

    [Fact]
    public void The_submodule_field_is_parsed()
    {
        var snapshot = Parse(
            $"1 .M SC.. 160000 160000 160000 {Sha} {Sha} mod",
            $"1 .M S.MU 160000 160000 160000 {Sha} {Sha} mod2",
            $"1 MM SCM. 160000 160000 160000 {Sha} {Sha} mod3"
        );

        Assert.Equal(
            new[]
            {
                SubmoduleChange.CommitChanged,
                SubmoduleChange.ModifiedContent | SubmoduleChange.UntrackedContent,
                SubmoduleChange.CommitChanged | SubmoduleChange.ModifiedContent,
            },
            snapshot.Entries.Select(entry => entry.Submodule)
        );
    }

    [Fact]
    public void Malformed_records_are_rejected()
    {
        Assert.Throws<FormatException>(() => Parse("1 .M N... truncated"));
    }

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private static async Task WriteAsync(string repository, string relativePath, string content)
    {
        var file = Path.Combine(repository, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, content);
    }

    [Fact]
    public async Task A_working_repository_reports_every_kind_of_change()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "a.txt", "a\n");
        await WriteAsync(repository, "b.txt", "b\n");
        await WriteAsync(repository, "c.txt", "c\nc2\nc3\nc4\nc5\n");
        await WriteAsync(repository, "d.txt", "d\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "base");
        await WriteAsync(repository, "a.txt", "a2\n");
        Directory.CreateDirectory(Path.Combine(repository, "tài liệu"));
        await _environment.GitAsync(repository, "mv", "c.txt", "tài liệu/c renamed.txt");
        await _environment.GitAsync(repository, "rm", "-q", "d.txt");
        await WriteAsync(repository, "b.txt", "b2\n");
        await _environment.GitAsync(repository, "add", "b.txt");
        await WriteAsync(repository, "b.txt", "b3\n");
        await WriteAsync(repository, "new.txt", "n\n");
        await _environment.GitAsync(repository, "add", "new.txt");
        await WriteAsync(repository, "ita.txt", "i\n");
        await _environment.GitAsync(repository, "add", "-N", "ita.txt");
        await WriteAsync(repository, "dir/sub/u1.txt", "u");
        await WriteAsync(repository, "dir/u 2.txt", "u");
        var layout = await LayoutAsync(repository);

        var all = await GitStatus.ReadAsync(_environment.Runner, layout);
        var tracked = await GitStatus.ReadAsync(_environment.Runner, layout, new StatusOptions { IncludeUntracked = false });

        Assert.Equal(new BranchStatus("main", null, 0, 0, false), all.Branch);
        var expected = new[]
        {
            Entry("a.txt", FileState.None, FileState.Modified),
            Entry("b.txt", FileState.Modified, FileState.Modified),
            Entry("d.txt", FileState.Deleted, FileState.None),
            Entry("ita.txt", FileState.None, FileState.Added),
            Entry("new.txt", FileState.Added, FileState.None),
            Entry("tài liệu/c renamed.txt", FileState.Renamed, FileState.None, "c.txt"),
            Untracked("dir/sub/u1.txt"),
            Untracked("dir/u 2.txt"),
        };
        Assert.Equal(expected, all.Entries);
        Assert.Equal(expected.Where(entry => !entry.IsUntracked), tracked.Entries);
    }

    [Fact]
    public async Task Renames_are_reported_even_when_the_user_turned_them_off()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "old.txt", "same content\n", "base");
        await _environment.GitAsync(repository, "config", "status.renames", "false");
        await _environment.GitAsync(repository, "mv", "old.txt", "new.txt");

        var snapshot = await GitStatus.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.Equal(new[] { Entry("new.txt", FileState.Renamed, FileState.None, "old.txt") }, snapshot.Entries);
    }

    [Fact]
    public async Task Upstream_distance_detached_and_unborn_heads_are_reported()
    {
        var remote = await _environment.InitRepositoryAsync("remote.git", "--bare");
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.GitAsync(repository, "remote", "add", "origin", remote);
        await _environment.GitAsync(repository, "push", "-q", "-u", "origin", "main");
        await _environment.CommitFileAsync(repository, "a.txt", "2\n", "two");
        await _environment.CommitFileAsync(repository, "a.txt", "3\n", "three");
        var layout = await LayoutAsync(repository);

        var ahead = await GitStatus.ReadAsync(_environment.Runner, layout);
        await _environment.GitAsync(repository, "checkout", "-q", "--detach");
        var detached = await GitStatus.ReadAsync(_environment.Runner, layout);
        var unborn = await GitStatus.ReadAsync(
            _environment.Runner,
            await LayoutAsync(await _environment.InitRepositoryAsync("empty"))
        );

        Assert.Equal(new BranchStatus("main", "origin/main", 2, 0, false), ahead.Branch);
        Assert.Equal(new BranchStatus(null, null, 0, 0, true), detached.Branch);
        Assert.Equal(new BranchStatus("main", null, 0, 0, false), unborn.Branch);
    }

    [Fact]
    public async Task Merge_conflicts_are_reported_with_both_sides()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "f.txt", "base\n");
        await WriteAsync(repository, "g.txt", "base\n");
        await WriteAsync(repository, "h.txt", "base\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "base");
        await _environment.GitAsync(repository, "branch", "topic");
        await WriteAsync(repository, "f.txt", "main\n");
        await _environment.GitAsync(repository, "rm", "-q", "g.txt");
        await WriteAsync(repository, "h.txt", "main\n");
        await WriteAsync(repository, "both.txt", "main\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "main");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await WriteAsync(repository, "f.txt", "topic\n");
        await WriteAsync(repository, "g.txt", "topic\n");
        await _environment.GitAsync(repository, "rm", "-q", "h.txt");
        await WriteAsync(repository, "both.txt", "topic\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        var merge = await _environment.Runner.RunAsync(
            new Darkraise.Git.Execution.GitInvocation(repository, ["merge", "topic"]) { IsRead = false }
        );
        Assert.Equal(1, merge.ExitCode);

        var snapshot = await GitStatus.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.Equal(
            new[]
            {
                Conflicted("both.txt", FileState.Added, FileState.Added),
                Conflicted("f.txt", FileState.None, FileState.None),
                Conflicted("g.txt", FileState.Deleted, FileState.None),
                Conflicted("h.txt", FileState.None, FileState.Deleted),
            },
            snapshot.Entries
        );
    }

    [Fact]
    public async Task Submodule_changes_are_reported_unless_dirt_is_ignored()
    {
        var library = await _environment.InitRepositoryAsync("library");
        await _environment.CommitFileAsync(library, "l.txt", "l\n", "library");
        var repository = await _environment.InitRepositoryAsync("super");
        await _environment.CommitFileAsync(repository, "s.txt", "s\n", "super");
        foreach (var name in new[] { "moved", "dirty", "untracked" })
            await _environment.GitAsync(repository, "submodule", "add", "-q", library, name);
        await _environment.GitAsync(repository, "commit", "-q", "-m", "submodules");
        await _environment.CommitFileAsync(Path.Combine(repository, "moved"), "l.txt", "l2\n", "move on");
        await WriteAsync(Path.Combine(repository, "dirty"), "l.txt", "dirty\n");
        await WriteAsync(Path.Combine(repository, "untracked"), "new.txt", "u\n");
        var layout = await LayoutAsync(repository);

        var full = await GitStatus.ReadAsync(_environment.Runner, layout);
        var fast = await GitStatus.ReadAsync(_environment.Runner, layout, new StatusOptions { IgnoreSubmoduleDirt = true });

        Assert.Equal(
            new[]
            {
                Entry("dirty", FileState.None, FileState.Modified, submodule: SubmoduleChange.ModifiedContent),
                Entry("moved", FileState.None, FileState.Modified, submodule: SubmoduleChange.CommitChanged),
                Entry("untracked", FileState.None, FileState.Modified, submodule: SubmoduleChange.UntrackedContent),
            },
            full.Entries
        );
        Assert.Equal(
            new[] { Entry("moved", FileState.None, FileState.Modified, submodule: SubmoduleChange.CommitChanged) },
            fast.Entries
        );
    }

    private static void CreateFiles(string directory, string prefix, int count, string content)
    {
        Directory.CreateDirectory(directory);
        for (var i = 0; i < count; i++)
            File.WriteAllText(Path.Combine(directory, $"{prefix}{i:D5}.txt"), content);
    }

    private static (int Tracked, int Untracked) Counts(StatusSnapshot snapshot) =>
        (snapshot.Entries.Count(entry => !entry.IsUntracked), snapshot.Entries.Count(entry => entry.IsUntracked));

    [Fact]
    public async Task The_cap_keeps_every_tracked_entry_and_the_first_untracked_ones()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        CreateFiles(repository, "t", 3, "base\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "base");
        CreateFiles(repository, "t", 3, "changed\n");
        CreateFiles(Path.Combine(repository, "u"), "u", 10_050, "u");

        var snapshot = await GitStatus.ReadAsync(
            _environment.Runner,
            await LayoutAsync(repository),
            new StatusOptions { UntrackedLimit = 10_000 }
        );

        Assert.Equal((3, 10_000), Counts(snapshot));
        Assert.True(snapshot.IsUntrackedTruncated);
    }

    [Fact]
    public async Task Exactly_the_cap_is_not_truncated()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        CreateFiles(Path.Combine(repository, "u"), "u", 10_000, "u");

        var snapshot = await GitStatus.ReadAsync(
            _environment.Runner,
            await LayoutAsync(repository),
            new StatusOptions { UntrackedLimit = 10_000 }
        );

        Assert.Equal((0, 10_000), Counts(snapshot));
        Assert.False(snapshot.IsUntrackedTruncated);
    }

    [Fact]
    public async Task Tracked_entries_beyond_the_cap_are_all_kept()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        CreateFiles(Path.Combine(repository, "t"), "t", 12_000, "base\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "base");
        CreateFiles(Path.Combine(repository, "t"), "t", 12_000, "changed\n");
        CreateFiles(Path.Combine(repository, "u"), "u", 20_000, "u");

        var snapshot = await GitStatus.ReadAsync(
            _environment.Runner,
            await LayoutAsync(repository),
            new StatusOptions { UntrackedLimit = 10_000 }
        );

        Assert.Equal((12_000, 10_000), Counts(snapshot));
        Assert.True(snapshot.IsUntrackedTruncated);
    }

    [Fact]
    public async Task A_negative_untracked_limit_is_refused()
    {
        // No repository exists here: git would fail with GitCommandException if it ran.
        var missing = Path.Combine(_environment.Root, "missing", ".git");
        var layout = new RepositoryLayout(
            Path.GetDirectoryName(missing),
            missing,
            missing,
            false,
            false,
            false,
            ObjectFormat.Sha1,
            RefStorage.Files
        );

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            GitStatus.ReadAsync(_environment.Runner, layout, new StatusOptions { UntrackedLimit = -1 })
        );
    }

    private static readonly string Rename = $"2 R. N... 100644 100644 100644 {Sha} {Sha} R100 c renamed é.txt";

    // A header, then one untracked record long enough that the rename's records start beforeBoundary bytes before the
    // streaming chunk size, so a chunk boundary falls that far into them.
    private static string[] Straddling(int beforeBoundary)
    {
        const string Header = "# branch.head main";
        var prefix = GitRunnerChunk - beforeBoundary;
        var filler = prefix - (Header.Length + 1) - ("? ".Length + 1);
        return [Header, "? " + new string('f', filler), Rename, "c.txt", "? after.txt"];
    }

    private const int GitRunnerChunk = 81_920;

    public static TheoryData<int> ChunkSizes => new() { 1, 7, GitRunnerChunk };

    private static IEnumerable<string[]> Fixtures()
    {
        yield return
        [
            $"# branch.oid {Sha}",
            "# branch.head main",
            $"1 .M N... 100644 100644 100644 {Sha} {Sha} a.txt",
            Rename,
            "c.txt",
            $"1 D. N... 100644 000000 000000 {Sha} {Zero} d.txt",
            "? dir/sub/u1.txt",
            "? dir/u 2.txt",
        ];
        yield return ["# branch.head topic", "# branch.upstream origin/topic", "# branch.ab +2 -3"];
        yield return ["# branch.head (detached)"];
        yield return
        [
            $"u AA N... 000000 100644 100644 100644 {Zero} {Sha} {Sha} both.txt",
            $"u UD N... 100644 100644 000000 100644 {Sha} {Sha} {Zero} h with space.txt",
        ];
        yield return [$"1 .M SC.. 160000 160000 160000 {Sha} {Sha} mod", $"1 .M S.MU 160000 160000 160000 {Sha} {Sha} mod2"];
        // Inside the rename record, at its end, and inside its original-path record.
        foreach (var offset in new[] { 10, Encoding.UTF8.GetByteCount(Rename) + 1, Encoding.UTF8.GetByteCount(Rename) + 3 })
            yield return Straddling(offset);
    }

    [Theory]
    [MemberData(nameof(ChunkSizes))]
    public void A_streamed_read_equals_the_buffered_parse(int chunk)
    {
        foreach (var records in Fixtures())
        {
            var output = Encoding.UTF8.GetBytes(string.Join('\0', records) + "\0");
            var reader = new GitStatus.StatusRecordReader(untrackedLimit: null);
            for (var start = 0; start < output.Length; start += chunk)
                Assert.True(reader.Read(output.AsSpan(start, Math.Min(chunk, output.Length - start))));

            var streamed = reader.Finish();
            var buffered = GitStatus.Parse(output);

            Assert.Equal(buffered.Branch, streamed.Branch);
            Assert.Equal(buffered.Entries, streamed.Entries);
            if (records.Contains(Rename))
                Assert.Contains(Entry("c renamed é.txt", FileState.Renamed, FileState.None, "c.txt"), streamed.Entries);
        }
    }

    [Fact]
    public async Task The_first_entry_read_stops_git_after_one_record()
    {
        var busy = await _environment.InitRepositoryAsync("busy");
        await _environment.CommitFileAsync(busy, "a.txt", "a\n", "first");
        CreateFiles(busy, "u", 50_000, "u");
        var clean = await _environment.InitRepositoryAsync("clean");
        await _environment.CommitFileAsync(clean, "a.txt", "a\n", "first");
        var folder = await _environment.InitRepositoryAsync("folder");
        await _environment.CommitFileAsync(folder, "a.txt", "a\n", "first");
        CreateFiles(Path.Combine(folder, "new"), "n", 1, "n");

        var (busyChanges, busyRun) = await GitStatus.ReadFirstEntryAsync(_environment.Runner, await LayoutAsync(busy));
        var (cleanChanges, cleanRun) = await GitStatus.ReadFirstEntryAsync(_environment.Runner, await LayoutAsync(clean));
        var folderChanges = await GitStatus.HasChangesAsync(_environment.Runner, await LayoutAsync(folder));

        Assert.True(busyChanges);
        Assert.True(busyRun.IsTruncated);
        Assert.False(cleanChanges);
        Assert.False(cleanRun.IsTruncated);
        Assert.True(folderChanges);
    }

    public void Dispose() => _environment.Dispose();
}
