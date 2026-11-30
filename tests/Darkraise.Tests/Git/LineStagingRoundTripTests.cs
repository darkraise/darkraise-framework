using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Staging;

namespace Darkraise.Tests.Git;

// Each test reads a real diff, applies a selection of its lines, and compares the index and work tree byte for byte.
public sealed class LineStagingRoundTripTests : IDisposable
{
    private const string Base = "1\n2\n3\n4\n5\n6\n7\n8\n9\n10\n";

    private readonly GitTestEnvironment _environment = new();
    private GitRunner _runner;

    public LineStagingRoundTripTests() => _runner = _environment.Runner;

    private void UseAutoCrlf() =>
        _runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = new GitIsolation(_environment.Home) { ExtraConfig = ["core.autocrlf=true"] } }
        );

    private async Task<string> GitAsync(string repository, params string[] arguments)
    {
        var result = await _runner.RunAsync(new GitInvocation(repository, arguments) { IsRead = false });
        Assert.True(result.Success, result.StandardError);
        return result.OutputText;
    }

    private async Task<(string Repository, RepositoryLayout Layout)> RepositoryAsync(string path, string content)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, path, content);
        await GitAsync(repository, "add", "--", path);
        await GitAsync(repository, "commit", "-q", "-m", "base");
        var open = await RepositoryLocator.OpenAsync(_runner, repository);
        Assert.True(open.Success, open.Message);
        return (repository, open.Layout);
    }

    private static async Task WriteAsync(string repository, string path, string content)
    {
        var file = Path.Combine(repository, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, Encoding.UTF8.GetBytes(content));
    }

    private static Task<string> WorkTreeAsync(string repository, string path) =>
        File.ReadAllTextAsync(Path.Combine(repository, path), new UTF8Encoding(false));

    private Task<string> IndexAsync(string repository, string path) => GitAsync(repository, "cat-file", "blob", ":" + path);

    private async Task<FileDiff> DiffAsync(RepositoryLayout layout, string path, bool staged)
    {
        var diff = await GitDiff.ReadWorkTreeAsync(_runner, layout, path, staged, new DiffOptions());
        Assert.NotNull(diff);
        return diff;
    }

    // Selects the changed lines whose marker and text match, e.g. "+three" or "-4".
    private static HashSet<DiffLineRef> Select(FileDiff diff, params string[] lines)
    {
        var selected = new HashSet<DiffLineRef>();
        foreach (var wanted in lines)
        {
            var kind = wanted[0] == '+' ? DiffLineKind.Added : DiffLineKind.Deleted;
            var found = false;
            for (var h = 0; h < diff.Hunks.Count; h++)
            {
                for (var l = 0; l < diff.Hunks[h].Lines.Count; l++)
                {
                    var line = diff.Hunks[h].Lines[l];
                    if (line.Kind == kind && line.Text == wanted[1..])
                    {
                        selected.Add(new DiffLineRef(h, l));
                        found = true;
                    }
                }
            }
            Assert.True(found, $"no line {wanted} in the diff");
        }
        return selected;
    }

    private async Task<Darkraise.Git.Errors.GitOperationResult> ApplyAsync(
        RepositoryLayout layout,
        FileDiff diff,
        ApplyMode mode,
        params string[] lines
    )
    {
        var result = await GitStaging.ApplyPatchAsync(
            _runner,
            layout,
            PartialPatchBuilder.Build(diff, Select(diff, lines), mode),
            mode
        );
        Assert.True(result.Success, result.Run.StandardError);
        return result;
    }

    [Fact]
    public async Task Staging_one_line_of_a_pure_addition()
    {
        var (repository, layout) = await RepositoryAsync("f.txt", Base);
        var changed = Base.Replace("2\n", "2\n2.5\n").Replace("8\n", "8\n8.5\n");
        await WriteAsync(repository, "f.txt", changed);

        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.Stage, "+8.5");

        Assert.Equal(Base.Replace("8\n", "8\n8.5\n"), await IndexAsync(repository, "f.txt"));
        Assert.Equal(changed, await WorkTreeAsync(repository, "f.txt"));
    }

    [Fact]
    public async Task Staging_one_line_of_a_pure_deletion()
    {
        var (repository, layout) = await RepositoryAsync("f.txt", Base);
        await WriteAsync(repository, "f.txt", Base.Replace("4\n5\n", ""));

        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.Stage, "-5");

        Assert.Equal(Base.Replace("5\n", ""), await IndexAsync(repository, "f.txt"));
    }

    // An unselected deletion stays where it was, so an addition staged without its partner lands after it.
    [Fact]
    public async Task Staging_lines_of_a_mixed_hunk_in_two_steps()
    {
        var (repository, layout) = await RepositoryAsync("f.txt", Base);
        var changed = Base.Replace("3\n4\n", "three\nfour\n");
        await WriteAsync(repository, "f.txt", changed);

        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.Stage, "-3", "+three");
        var afterFirst = await IndexAsync(repository, "f.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.Stage, "+four");
        var afterSecond = await IndexAsync(repository, "f.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.Stage, "-4");

        Assert.Equal(Base.Replace("3\n4\n", "4\nthree\n"), afterFirst);
        Assert.Equal(Base.Replace("3\n4\n", "4\nthree\nfour\n"), afterSecond);
        Assert.Equal(changed, await IndexAsync(repository, "f.txt"));
    }

    [Fact]
    public async Task Unstaging_an_added_line_and_a_deleted_line()
    {
        var (repository, layout) = await RepositoryAsync("f.txt", Base);
        await WriteAsync(repository, "f.txt", Base.Replace("3\n4\n", "three\nfour\n"));
        await GitAsync(repository, "add", "f.txt");

        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: true), ApplyMode.Unstage, "+three");
        var afterAddedLine = await IndexAsync(repository, "f.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: true), ApplyMode.Unstage, "-4");

        Assert.Equal(Base.Replace("3\n4\n", "four\n"), afterAddedLine);
        Assert.Equal(Base.Replace("3\n4\n", "4\nfour\n"), await IndexAsync(repository, "f.txt"));
        Assert.Equal(Base.Replace("3\n4\n", "three\nfour\n"), await WorkTreeAsync(repository, "f.txt"));
    }

    [Fact]
    public async Task Discarding_an_added_line_and_restoring_a_deleted_line()
    {
        var (repository, layout) = await RepositoryAsync("f.txt", Base);
        await WriteAsync(repository, "f.txt", Base.Replace("3\n4\n", "three\nfour\n"));

        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.DiscardWorkTree, "+three");
        var afterAddedLine = await WorkTreeAsync(repository, "f.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.DiscardWorkTree, "-3");

        Assert.Equal(Base.Replace("3\n4\n", "four\n"), afterAddedLine);
        Assert.Equal(Base.Replace("3\n4\n", "3\nfour\n"), await WorkTreeAsync(repository, "f.txt"));
        Assert.Equal(Base, await IndexAsync(repository, "f.txt"));
    }

    [Fact]
    public async Task Discarding_a_line_in_a_second_hunk_after_a_first_that_changed_length()
    {
        var (repository, layout) = await RepositoryAsync("f.txt", string.Concat(Enumerable.Range(1, 30).Select(i => $"{i}\n")));
        var changed = string.Concat(
            Enumerable
                .Range(1, 30)
                .Select(i =>
                    i switch
                    {
                        3 => "3\nextra a\nextra b\n",
                        25 => "twenty-five\n",
                        _ => $"{i}\n",
                    }
                )
        );
        await WriteAsync(repository, "f.txt", changed);
        var diff = await DiffAsync(layout, "f.txt", staged: false);
        Assert.Equal(2, diff.Hunks.Count);

        await ApplyAsync(layout, diff, ApplyMode.DiscardWorkTree, "-25", "+twenty-five");
        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.Stage, "+extra b");

        Assert.Equal(changed.Replace("twenty-five\n", "25\n"), await WorkTreeAsync(repository, "f.txt"));
        Assert.Equal(
            string.Concat(Enumerable.Range(1, 30).Select(i => i == 3 ? "3\nextra b\n" : $"{i}\n")),
            await IndexAsync(repository, "f.txt")
        );
    }

    [Fact]
    public async Task A_line_added_after_a_last_line_without_newline()
    {
        var (repository, layout) = await RepositoryAsync("n.txt", "a\nb");
        await WriteAsync(repository, "n.txt", "a\nb\nc\n");

        await ApplyAsync(layout, await DiffAsync(layout, "n.txt", staged: false), ApplyMode.Stage, "+c");
        var staged = await IndexAsync(repository, "n.txt");
        await GitAsync(repository, "reset", "-q", "--", "n.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "n.txt", staged: false), ApplyMode.DiscardWorkTree, "+c");

        Assert.Equal("a\nb\nc\n", staged);
        Assert.Equal("a\nb\n", await WorkTreeAsync(repository, "n.txt"));
    }

    [Fact]
    public async Task Only_the_missing_newline_is_staged()
    {
        var (repository, layout) = await RepositoryAsync("n.txt", "a\nb");
        await WriteAsync(repository, "n.txt", "a\nb\nc\n");

        await ApplyAsync(layout, await DiffAsync(layout, "n.txt", staged: false), ApplyMode.Stage, "-b", "+b");

        Assert.Equal("a\nb\n", await IndexAsync(repository, "n.txt"));
    }

    [Fact]
    public async Task A_new_last_line_without_newline_is_staged_and_unstaged()
    {
        var (repository, layout) = await RepositoryAsync("n.txt", "a\nb\n");
        await WriteAsync(repository, "n.txt", "a\nb\nc");

        await ApplyAsync(layout, await DiffAsync(layout, "n.txt", staged: false), ApplyMode.Stage, "+c");
        var staged = await IndexAsync(repository, "n.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "n.txt", staged: true), ApplyMode.Unstage, "+c");

        Assert.Equal("a\nb\nc", staged);
        Assert.Equal("a\nb\n", await IndexAsync(repository, "n.txt"));
    }

    [Fact]
    public async Task Restoring_a_deleted_last_line_without_newline_before_a_kept_addition()
    {
        var (repository, layout) = await RepositoryAsync("n.txt", "a\nx");
        await WriteAsync(repository, "n.txt", "a\ny\n");

        await ApplyAsync(layout, await DiffAsync(layout, "n.txt", staged: false), ApplyMode.DiscardWorkTree, "-x");

        Assert.Equal("a\nx\ny\n", await WorkTreeAsync(repository, "n.txt"));
    }

    [Fact]
    public async Task Crlf_work_trees_under_autocrlf_keep_their_line_endings()
    {
        UseAutoCrlf();
        var (repository, layout) = await RepositoryAsync("w.txt", "l1\r\nl2\r\nl3\r\nl4\r\n");
        await WriteAsync(repository, "w.txt", "l1\r\nL2\r\nl3\r\nnew\r\nl4\r\n");

        await ApplyAsync(layout, await DiffAsync(layout, "w.txt", staged: false), ApplyMode.Stage, "+new");
        var staged = await IndexAsync(repository, "w.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "w.txt", staged: true), ApplyMode.Unstage, "+new");
        var unstaged = await IndexAsync(repository, "w.txt");
        var discard = await ApplyAsync(
            layout,
            await DiffAsync(layout, "w.txt", staged: false),
            ApplyMode.DiscardWorkTree,
            "+new"
        );

        Assert.Equal("l1\nl2\nl3\nnew\nl4\n", staged);
        Assert.Equal("l1\nl2\nl3\nl4\n", unstaged);
        Assert.Equal("l1\r\nL2\r\nl3\r\nl4\r\n", await WorkTreeAsync(repository, "w.txt"));
        Assert.Contains("--ignore-whitespace", discard.Run.Arguments);
    }

    [Fact]
    public async Task Crlf_content_stored_in_the_index_is_patched_as_is()
    {
        var (repository, layout) = await RepositoryAsync("c.txt", "x\r\ny\r\nz\r\n");
        await WriteAsync(repository, "c.txt", "x\r\nY\r\nz\r\nw\r\n");

        await ApplyAsync(layout, await DiffAsync(layout, "c.txt", staged: false), ApplyMode.Stage, "+w\r");
        var staged = await IndexAsync(repository, "c.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "c.txt", staged: false), ApplyMode.DiscardWorkTree, "-y\r", "+Y\r");

        Assert.Equal("x\r\ny\r\nz\r\nw\r\n", staged);
        Assert.Equal("x\r\ny\r\nz\r\nw\r\n", await WorkTreeAsync(repository, "c.txt"));
    }

    [Fact]
    public async Task Unicode_and_spaced_paths_round_trip()
    {
        var (repository, layout) = await RepositoryAsync("tài liệu/ghi chú mới.md", "một\nhai\nba\n");
        await WriteAsync(repository, "tài liệu/ghi chú mới.md", "một\nHAI\nba\nbốn\n");

        await ApplyAsync(layout, await DiffAsync(layout, "tài liệu/ghi chú mới.md", staged: false), ApplyMode.Stage, "+bốn");

        Assert.Equal("một\nhai\nba\nbốn\n", await IndexAsync(repository, "tài liệu/ghi chú mới.md"));
    }

    [Fact]
    public async Task Lines_of_an_untracked_file_are_staged_directly_or_after_intent_to_add()
    {
        var (repository, layout) = await RepositoryAsync("base.txt", "base\n");
        await WriteAsync(repository, "direct.txt", "one\ntwo\nthree\n");
        await WriteAsync(repository, "marked.txt", "one\ntwo\nthree\n");
        await GitAsync(repository, "add", "-N", "marked.txt");

        var untracked = await GitDiff.ReadUntrackedAsync(_runner, layout, "direct.txt", new DiffOptions());
        await ApplyAsync(layout, untracked!, ApplyMode.Stage, "+one", "+three");
        await ApplyAsync(layout, await DiffAsync(layout, "marked.txt", staged: false), ApplyMode.Stage, "+two");

        Assert.Equal("one\nthree\n", await IndexAsync(repository, "direct.txt"));
        Assert.Equal("two\n", await IndexAsync(repository, "marked.txt"));
        Assert.Equal("one\ntwo\nthree\n", await WorkTreeAsync(repository, "marked.txt"));
    }

    [Fact]
    public async Task Part_of_a_new_file_is_unstaged_and_part_of_an_untracked_file_is_discarded()
    {
        var (repository, layout) = await RepositoryAsync("base.txt", "base\n");
        await WriteAsync(repository, "staged.txt", "one\ntwo\nthree\n");
        await GitAsync(repository, "add", "staged.txt");
        await WriteAsync(repository, "loose.txt", "one\ntwo\nthree\n");

        await ApplyAsync(layout, await DiffAsync(layout, "staged.txt", staged: true), ApplyMode.Unstage, "+two");
        var untracked = await GitDiff.ReadUntrackedAsync(_runner, layout, "loose.txt", new DiffOptions());
        await ApplyAsync(layout, untracked!, ApplyMode.DiscardWorkTree, "+two");

        Assert.Equal("one\nthree\n", await IndexAsync(repository, "staged.txt"));
        Assert.Equal("one\nthree\n", await WorkTreeAsync(repository, "loose.txt"));
    }

    [Fact]
    public async Task All_lines_of_a_staged_new_file_unstage_it_completely()
    {
        var (repository, layout) = await RepositoryAsync("base.txt", "base\n");
        await WriteAsync(repository, "staged.txt", "one\ntwo\n");
        await GitAsync(repository, "add", "staged.txt");

        await ApplyAsync(layout, await DiffAsync(layout, "staged.txt", staged: true), ApplyMode.Unstage, "+one", "+two");

        Assert.Equal("", await GitAsync(repository, "ls-files", "--", "staged.txt"));
        Assert.Equal("one\ntwo\n", await WorkTreeAsync(repository, "staged.txt"));
    }

    [Fact]
    public async Task Lines_of_a_deleted_file_are_staged_unstaged_and_restored()
    {
        var (repository, layout) = await RepositoryAsync("d.txt", "1\n2\n3\n");
        File.Delete(Path.Combine(repository, "d.txt"));

        await ApplyAsync(layout, await DiffAsync(layout, "d.txt", staged: false), ApplyMode.Stage, "-2");
        var partlyStaged = await IndexAsync(repository, "d.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "d.txt", staged: false), ApplyMode.DiscardWorkTree, "-3");
        var restored = await WorkTreeAsync(repository, "d.txt");
        await GitAsync(repository, "rm", "-q", "-f", "--cached", "d.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "d.txt", staged: true), ApplyMode.Unstage, "-1", "-3");

        Assert.Equal("1\n3\n", partlyStaged);
        Assert.Equal("3\n", restored);
        Assert.Equal("1\n3\n", await IndexAsync(repository, "d.txt"));
    }

    // F3 decodes a file that is not UTF-8 with a fallback code page and the patch re-encodes it as UTF-8, so git would
    // store transcoded text wherever the patch adds lines without context to match.
    [Fact]
    public async Task Lines_of_a_file_that_is_not_utf8_are_refused()
    {
        var (repository, layout) = await RepositoryAsync("ascii.txt", "a\nb\nc\n");
        await File.WriteAllBytesAsync(Path.Combine(repository, "latin.txt"), Encoding.Latin1.GetBytes("café\nplain\n"));
        await File.WriteAllBytesAsync(Path.Combine(repository, "ascii.txt"), Encoding.Latin1.GetBytes("a\nb\nnaïve\nc\n"));

        var untracked = await GitDiff.ReadUntrackedAsync(_runner, layout, "latin.txt", new DiffOptions());
        var newFile = await GitStaging.ApplyPatchAsync(
            _runner,
            layout,
            PartialPatchBuilder.BuildHunk(untracked!, 0, ApplyMode.Stage),
            ApplyMode.Stage
        );
        var modified = await GitStaging.ApplyPatchAsync(
            _runner,
            layout,
            PartialPatchBuilder.BuildHunk(await DiffAsync(layout, "ascii.txt", staged: false), 0, ApplyMode.Stage),
            ApplyMode.Stage
        );

        Assert.False(newFile.Success);
        Assert.Contains("'latin.txt' is not UTF-8", newFile.Run.StandardError);
        Assert.False(modified.Success);
        Assert.Contains("'ascii.txt' is not UTF-8", modified.Run.StandardError);
        Assert.Equal("", await GitAsync(repository, "ls-files", "--", "latin.txt"));
        Assert.Equal("a\nb\nc\n", await IndexAsync(repository, "ascii.txt"));
    }

    private static byte[] AsciiLines(int length) =>
        Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat(new string('x', 99) + "\n", length / 100 + 1))[..length]);

    [Theory]
    [InlineData("blob")]
    [InlineData("work tree")]
    public async Task A17_an_invalid_byte_past_the_first_chunk_is_still_refused(string side)
    {
        var prefix = AsciiLines(81920 + 100);
        byte[] changed = [.. prefix, .. Encoding.Latin1.GetBytes("caf\xE9\n")];
        var (repository, layout) = await RepositoryAsync("late.txt", Encoding.ASCII.GetString(prefix));
        await File.WriteAllBytesAsync(Path.Combine(repository, "late.txt"), changed);
        var mode = side == "blob" ? ApplyMode.Unstage : ApplyMode.Stage;
        if (side == "blob")
            await GitAsync(repository, "add", "--", "late.txt");

        var diff = await DiffAsync(layout, "late.txt", staged: side == "blob");
        Assert.Single(diff.Hunks);
        var result = await GitStaging.ApplyPatchAsync(_runner, layout, PartialPatchBuilder.BuildHunk(diff, 0, mode), mode);

        Assert.False(result.Success);
        Assert.Contains("'late.txt' is not UTF-8", result.Run.StandardError);
    }

    [Fact]
    public async Task A17_a_character_straddling_the_chunk_boundary_is_accepted()
    {
        var committed = Encoding.ASCII.GetString(AsciiLines(81919)) + "€\n";
        Assert.Equal(81923, Encoding.UTF8.GetByteCount(committed));
        var (repository, layout) = await RepositoryAsync("edge.txt", committed);
        await WriteAsync(repository, "edge.txt", committed + "tail\n");

        var diff = await DiffAsync(layout, "edge.txt", staged: false);
        var result = await GitStaging.ApplyPatchAsync(
            _runner,
            layout,
            PartialPatchBuilder.BuildHunk(diff, 0, ApplyMode.Stage),
            ApplyMode.Stage
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(committed + "tail\n", await IndexAsync(repository, "edge.txt"));
    }

    // diff --no-index reads the file through git's conversion, so the patch holds LF lines, as git add would store.
    [Fact]
    public async Task Crlf_lines_of_an_untracked_file_are_staged_normalised_under_autocrlf()
    {
        UseAutoCrlf();
        var (repository, layout) = await RepositoryAsync("base.txt", "base\n");
        await WriteAsync(repository, "new.txt", "one\r\ntwo\r\nthree\r\n");

        var untracked = await GitDiff.ReadUntrackedAsync(_runner, layout, "new.txt", new DiffOptions());
        await ApplyAsync(layout, untracked!, ApplyMode.Stage, "+one", "+three");

        Assert.Equal("one\nthree\n", await IndexAsync(repository, "new.txt"));
        Assert.Equal("one\r\ntwo\r\nthree\r\n", await WorkTreeAsync(repository, "new.txt"));
    }

    public void Dispose() => _environment.Dispose();
}
