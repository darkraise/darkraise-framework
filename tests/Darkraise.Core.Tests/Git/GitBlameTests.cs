using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Darkraise.Git.Blame;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

public sealed class GitBlameTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    [Fact]
    public async Task Each_line_names_the_commit_that_last_changed_it()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(
            repository,
            ".mailmap",
            "New Name <new@example.com> Old Name <old@example.com>\n",
            "add mailmap"
        );
        var first = await _environment.CommitFileAsync(
            repository,
            "f.txt",
            "a\nb\nc\n",
            "first",
            "--author=Old Name <old@example.com>",
            "--date=2026-10-04T20:53:36+07:00"
        );
        var second = await _environment.CommitFileAsync(repository, "f.txt", "a\nB\nc\nd\n", "second subject");
        var layout = await LayoutAsync(repository);

        var lines = await GitBlame.ReadAsync(_environment.Runner, layout, "f.txt");

        Assert.Equal(new[] { 1, 2, 3, 4 }, lines.Select(line => line.LineNumber));
        Assert.Equal(new[] { first, second, first, second }, lines.Select(line => line.Sha));
        Assert.Equal(new[] { "a", "B", "c", "d" }, lines.Select(line => line.Text));
        Assert.Equal(new[] { "first", "second subject", "first", "second subject" }, lines.Select(line => line.Summary));
        Assert.Equal("New Name", lines[0].Author.Name);
        Assert.Equal("new@example.com", lines[2].Author.Email);
        Assert.Equal(new DateTimeOffset(2026, 10, 4, 20, 53, 36, TimeSpan.FromHours(7)), lines[0].Author.When);
        Assert.Equal(TimeSpan.FromHours(7), lines[0].Author.When.Offset);
        Assert.Equal("Darkraise Test", lines[1].Author.Name);
    }

    [Fact]
    public async Task An_older_revision_unicode_and_crlf_content_are_read()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(
            repository,
            "tài liệu/ghi chú.md",
            "xin chào\r\nthế giới\r\n",
            "Thêm ghi chú",
            "--author=Đạt <dat@example.com>"
        );
        await _environment.CommitFileAsync(repository, "tài liệu/ghi chú.md", "replaced\n", "replace");
        var layout = await LayoutAsync(repository);

        var lines = await GitBlame.ReadAsync(_environment.Runner, layout, "tài liệu/ghi chú.md", "HEAD~1");

        Assert.Equal(new[] { "xin chào", "thế giới" }, lines.Select(line => line.Text));
        Assert.All(lines, line => Assert.Equal("Đạt", line.Author.Name));
        Assert.All(lines, line => Assert.Equal("Thêm ghi chú", line.Summary));
    }

    [Fact]
    public async Task A_missing_path_throws()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        var layout = await LayoutAsync(repository);

        await Assert.ThrowsAsync<GitCommandException>(() => GitBlame.ReadAsync(_environment.Runner, layout, "missing.txt"));
    }

    [Theory]
    [InlineData("", new string[0])]
    [InlineData("a\nB\r\nc\n\n", new[] { "a", "B", "c", "" })]
    [InlineData("a\nb", new[] { "a", "b" })]
    [InlineData("\ta\r\r\nthế giới\r", new[] { "\ta\r", "thế giới" })]
    public void A_blob_splits_into_the_lines_git_counts(string blob, string[] expected)
    {
        Assert.Equal(expected, GitBlame.SplitLines(Encoding.UTF8.GetBytes(blob), 1252));
    }

    [Fact]
    public void Content_that_is_not_utf8_uses_the_fallback_code_page()
    {
        var lines = GitBlame.SplitLines([.. "caf"u8, 0xE9, (byte)'\n', .. "a\n"u8], 1252);

        Assert.Equal(new[] { "café", "a" }, lines);
    }

    [Fact]
    public void A_line_no_block_covers_is_an_error_not_a_null()
    {
        var author = new GitSignature("A", "a@example.com", DateTimeOffset.UnixEpoch);
        var first = new BlameLine(1, new string('a', 40), author, "first", "a");
        var third = new BlameLine(3, new string('a', 40), author, "first", "c");

        Assert.Equal(new[] { first }, GitBlame.EveryLine([first], "f.txt"));
        var error = Assert.Throws<InvalidDataException>(() => GitBlame.EveryLine([first, null, third], "f.txt"));
        Assert.Contains("line 2 of f.txt", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_revision_that_looks_like_an_option_is_refused()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "a\nb\nc\n", "first");
        var layout = await LayoutAsync(repository);

        await Assert.ThrowsAsync<ArgumentException>(() => GitBlame.ReadAsync(_environment.Runner, layout, "f.txt", "-L1,1"));
    }

    [Theory]
    [InlineData("+9999", 0)]
    [InlineData("-9999", 0)]
    [InlineData("+0099", 0)]
    [InlineData("-0160", 0)]
    [InlineData("+0700", 420)]
    public void An_out_of_range_author_zone_reads_as_no_offset(string zone, int expectedMinutes)
    {
        var block = Assert.Single(ReadIncremental(OneBlock("1791122016", zone), 81_920));

        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), block.Commit.Author.When.Offset);
    }

    [Theory]
    [InlineData("99999999999999")]
    [InlineData("999999999999999999999999")]
    public void An_unusable_author_time_is_invalid_data(string time)
    {
        Assert.Throws<InvalidDataException>(() => ReadIncremental(OneBlock(time, "+0000"), 81_920));
    }

    private static string OneBlock(string time, string zone) =>
        $"{new string('a', 40)} 1 1 1\nauthor A\nauthor-mail <a@example.com>\nauthor-time {time}\nauthor-tz {zone}\n"
        + "committer A\ncommitter-mail <a@example.com>\ncommitter-time 1791122016\ncommitter-tz +0000\n"
        + "summary s\nfilename f.txt\n";

    [Fact]
    public async Task A_committed_empty_file_has_no_blame_lines()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "empty.txt", "", "add an empty file");
        var layout = await LayoutAsync(repository);

        var lines = await GitBlame.ReadAsync(_environment.Runner, layout, "empty.txt");

        Assert.Empty(lines);
    }

    [Fact]
    public void A_sha256_header_that_repeats_a_commit_gives_each_block_its_lines_and_commit()
    {
        var sha = new string('a', 64);
        var output =
            $"{sha} 1 1 2\nauthor A\nauthor-mail <a@example.com>\nauthor-time 1791122016\nauthor-tz +0000\n"
            + "committer A\ncommitter-mail <a@example.com>\ncommitter-time 1791122016\ncommitter-tz +0000\n"
            + $"summary s\nfilename f.txt\n{sha} 3 5 4\nfilename f.txt\n";

        var blocks = ReadIncremental(output, 81_920);

        Assert.Equal(new[] { (1, 2), (5, 4) }, blocks.Select(block => (block.FinalStart, block.Count)));
        Assert.All(blocks, block => Assert.Equal((sha, "s"), (block.Commit.Sha, block.Commit.Summary)));
    }

    // Commits of one path, each with the whole content given, written by one fast-import.
    private async Task<string> ImportFileHistoryAsync(string name, string path, IEnumerable<IReadOnlyList<string>> versions)
    {
        var repository = await _environment.InitRepositoryAsync(name);
        var script = new StringBuilder();
        var mark = 0;
        foreach (var lines in versions)
        {
            mark++;
            var content = string.Concat(lines.Select(line => line + "\n"));
            script.Append(CultureInfo.InvariantCulture, $"commit refs/heads/main\nmark :{mark}\n");
            script.Append(
                CultureInfo.InvariantCulture,
                $"author Author {mark % 7} <author{mark % 7}@example.invalid> {1_700_000_000 + mark} +0700\n"
            );
            script.Append(CultureInfo.InvariantCulture, $"committer C <c@example.invalid> {1_700_000_000 + mark} +0000\n");
            script.Append(CultureInfo.InvariantCulture, $"data <<EOF\ncommit {mark}\nEOF\n");
            if (mark > 1)
                script.Append(CultureInfo.InvariantCulture, $"from :{mark - 1}\n");
            script.Append(CultureInfo.InvariantCulture, $"M 100644 inline {path}\n");
            script.Append(CultureInfo.InvariantCulture, $"data {Encoding.UTF8.GetByteCount(content)}\n{content}\n");
        }
        await SyntheticHistory.ImportAsync(_environment, repository, Encoding.UTF8.GetBytes(script.ToString()));
        await _environment.GitAsync(repository, "symbolic-ref", "HEAD", "refs/heads/main");
        return repository;
    }

    // Forty versions of one file: each inserts lines, moves a run of lines and changes one.
    private static List<IReadOnlyList<string>> EditedVersions()
    {
        var random = new Random(8);
        var lines = Enumerable.Range(0, 60).Select(i => $"line {i}").ToList();
        var versions = new List<IReadOnlyList<string>> { lines.ToArray() };
        for (var version = 1; version < 40; version++)
        {
            lines.Insert(random.Next(lines.Count + 1), $"added in {version}");
            var start = random.Next(lines.Count - 4);
            var moved = lines.GetRange(start, 3);
            lines.RemoveRange(start, 3);
            lines.InsertRange(random.Next(lines.Count + 1), moved);
            lines[random.Next(lines.Count)] = $"changed in {version}";
            versions.Add(lines.ToArray());
        }
        return versions;
    }

    private async Task<(RepositoryLayout Layout, string Head)> OpenAtHeadAsync(string repository) =>
        (await LayoutAsync(repository), await _environment.GitAsync(repository, "rev-parse", "HEAD"));

    private static async Task<List<BlameBlock>> ListAsync(IAsyncEnumerable<BlameBlock> blocks)
    {
        var list = new List<BlameBlock>();
        await foreach (var block in blocks)
            list.Add(block);
        return list;
    }

    // What git itself says of each line, read from --line-porcelain, which repeats every field on every line.
    private async Task<List<(string Sha, string Author, string Summary)>> LinePorcelainAsync(string repository, string path)
    {
        var output = await _environment.GitAsync(repository, "blame", "--line-porcelain", "--no-textconv", "HEAD", "--", path);
        var lines = new List<(string, string, string)>();
        string sha = "",
            author = "",
            summary = "";
        var atHeader = true;
        foreach (var line in output.Split('\n'))
        {
            if (atHeader)
                sha = line[..line.IndexOf(' ', StringComparison.Ordinal)];
            else if (line.StartsWith("author ", StringComparison.Ordinal))
                author = line["author ".Length..];
            else if (line.StartsWith("summary ", StringComparison.Ordinal))
                summary = line["summary ".Length..];
            atHeader = line.StartsWith('\t');
            if (atHeader)
                lines.Add((sha, author, summary));
        }
        return lines;
    }

    private static void AssertCoversOnce(List<(string Sha, string Author, string Summary)> expected, List<BlameBlock> blocks)
    {
        var actual = new (string Sha, string Author, string Summary)[expected.Count];
        var covered = new int[expected.Count];
        foreach (var block in blocks)
        {
            for (var line = block.FinalStart; line < block.FinalStart + block.Count; line++)
            {
                covered[line - 1]++;
                actual[line - 1] = (block.Commit.Sha, block.Commit.Author.Name, block.Commit.Summary);
            }
        }
        Assert.All(covered, count => Assert.Equal(1, count));
        Assert.Equal(expected.ToArray(), actual);
    }

    [Fact]
    public async Task The_stream_covers_every_line_once()
    {
        var repository = await ImportFileHistoryAsync("repo", "f.txt", EditedVersions());
        var (layout, head) = await OpenAtHeadAsync(repository);
        var expected = await LinePorcelainAsync(repository, "f.txt");
        Assert.Equal(99, expected.Count);

        var blocks = await ListAsync(GitBlame.StreamAsync(_environment.Runner, layout, "f.txt", head));

        AssertCoversOnce(expected, blocks);
        Assert.True(blocks.Select(block => block.Commit.Sha).Distinct().Count() > 10);
    }

    [Fact]
    public async Task The_stream_counts_the_raw_lines_of_a_converted_path()
    {
        var repository = await ImportFileHistoryAsync("repo", "f.docx", EditedVersions());
        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "info", "attributes"), "*.docx diff=oneline\n");
        await _environment.GitAsync(repository, "config", "diff.oneline.textconv", "sed -n 1p");
        var (layout, head) = await OpenAtHeadAsync(repository);
        var converted = await _environment.GitAsync(repository, "blame", "-s", "HEAD", "--", "f.docx");
        Assert.Single(converted.Split('\n'));

        var blocks = await ListAsync(GitBlame.StreamAsync(_environment.Runner, layout, "f.docx", head));

        AssertCoversOnce(await LinePorcelainAsync(repository, "f.docx"), blocks);
        Assert.Equal(99, blocks.Sum(block => block.Count));
    }

    [Fact]
    public async Task Blocks_of_one_commit_share_one_record()
    {
        var repository = await ImportFileHistoryAsync("repo", "f.txt", EditedVersions());
        var (layout, head) = await OpenAtHeadAsync(repository);

        var blocks = await ListAsync(GitBlame.StreamAsync(_environment.Runner, layout, "f.txt", head));

        var bySha = blocks.GroupBy(block => block.Commit.Sha).ToList();
        Assert.Contains(bySha, group => group.Count() > 1);
        Assert.All(bySha, group => Assert.All(group, block => Assert.True(ReferenceEquals(group.First().Commit, block.Commit))));
    }

    private sealed class CompletionObserver : IGitRunObserver
    {
        public ConcurrentQueue<GitRunCompleted> Completed { get; } = new();

        public void OnStarted(GitRunStarted run) { }

        public void OnCompleted(GitRunCompleted run) => Completed.Enqueue(run);
    }

    private const int ManyBlocksLineCount = 20_000;

    // Neighbouring lines belong to different commits, so git prints a block a line: over 1 MB, more than the pipe and
    // one read hold, and git cannot finish while nobody reads.
    private async Task<(RepositoryLayout Layout, string Head)> ImportManyBlocksAsync()
    {
        const int commits = 200;
        var lines = Enumerable.Range(0, ManyBlocksLineCount).Select(i => $"{i}").ToArray();
        return await OpenAtHeadAsync(await ImportFileHistoryAsync("repo", "f.txt", Versions()));

        IEnumerable<IReadOnlyList<string>> Versions()
        {
            for (var commit = 0; commit < commits; commit++)
            {
                for (var line = commit; line < ManyBlocksLineCount; line += commits)
                    lines[line] = $"{line} in {commit}";
                yield return lines;
            }
        }
    }

    private GitRunner RunnerWith(GitProcessScheduler scheduler, IGitRunObserver observer) =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = _environment.Runner.Options.Isolation,
                Observer = observer,
                Scheduler = scheduler,
            }
        );

    [Fact]
    public async Task The_first_block_arrives_before_git_exits()
    {
        var (layout, head) = await ImportManyBlocksAsync();
        var scheduler = new GitProcessScheduler(4, 4);
        var observer = new CompletionObserver();
        var runner = RunnerWith(scheduler, observer);
        using var readOn = new ManualResetEventSlim();

        var blocks = GitBlame
            .StreamBlocksAsync(runner, layout, "f.txt", head, () => readOn.Wait(TimeSpan.FromSeconds(30)), CancellationToken.None)
            .GetAsyncEnumerator();
        var disposal = ValueTask.CompletedTask;
        try
        {
            Assert.True(await blocks.MoveNextAsync());
            Assert.Equal(1, blocks.Current.Count);
            await Task.Delay(TimeSpan.FromSeconds(1));
            Assert.Empty(observer.Completed);
            Assert.Contains("blame", Assert.Single(scheduler.Snapshot().Holders).Arguments);
        }
        finally
        {
            // Cancels the run before the hook lets its reader go on, so git is stopped rather than read to its end.
            disposal = blocks.DisposeAsync();
            readOn.Set();
            await disposal;
        }

        Assert.Equal(GitRunStopReason.Cancelled, Assert.Single(observer.Completed).StopReason);
        Assert.Empty(scheduler.Snapshot().Holders);
    }

    // The holders at the moment each run starts: a run that took no slot is missing from its own entry.
    private sealed class HolderObserver(GitProcessScheduler scheduler) : IGitRunObserver
    {
        public ConcurrentQueue<(GitRunStarted Run, IReadOnlyList<GitSchedulerEntry> Holders)> Started { get; } = new();

        public void OnStarted(GitRunStarted run) => Started.Enqueue((run, scheduler.Snapshot().Holders));

        public void OnCompleted(GitRunCompleted run) { }
    }

    [Fact]
    public async Task Blame_runs_take_a_slot_at_the_callers_priority()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "a\nb\n", "first");
        var head = await _environment.CommitFileAsync(repository, "f.txt", "a\nc\n", "second");
        var layout = await LayoutAsync(repository);
        var scheduler = new GitProcessScheduler(4, 4);

        var streamed = new HolderObserver(scheduler);
        var read = new HolderObserver(scheduler);
        using (GitProcessScheduler.Prioritize(GitPriority.Interactive))
        {
            Assert.Equal(
                2,
                (await ListAsync(GitBlame.StreamAsync(RunnerWith(scheduler, streamed), layout, "f.txt", head))).Count
            );
            Assert.Equal(2, (await GitBlame.ReadAsync(RunnerWith(scheduler, read), layout, "f.txt", head)).Count);
        }

        Assert.Contains("blame", Assert.Single(streamed.Started).Run.Arguments);
        string[] commands = ["rev-parse", "cat-file", "blame"];
        Assert.Equal(commands.Length, read.Started.Count);
        Assert.All(commands.Zip(read.Started), pair => Assert.Contains(pair.First, pair.Second.Run.Arguments));
        Assert.All(
            streamed.Started.Concat(read.Started),
            started =>
                Assert.Equal(
                    GitPriority.Interactive,
                    Assert.Single(started.Holders, holder => holder.OperationId == started.Run.OperationId).Priority
                )
        );
        Assert.Empty(scheduler.Snapshot().Holders);
    }

    [Fact]
    public async Task A_paused_reader_holds_no_slot()
    {
        var (layout, head) = await ImportManyBlocksAsync();
        var scheduler = new GitProcessScheduler(1, 1);
        var observer = new HolderObserver(scheduler);
        var runner = RunnerWith(scheduler, observer);

        var covered = 0;
        await foreach (var block in GitBlame.StreamAsync(runner, layout, "f.txt", head))
        {
            if (covered == 0)
            {
                var result = await runner
                    .RunAsync(new GitInvocation(layout.CommandDirectory, ["rev-parse", "HEAD"]))
                    .WaitAsync(TimeSpan.FromSeconds(60));
                Assert.Equal(head, result.OutputText.TrimEnd('\n'));
            }
            covered += block.Count;
        }

        Assert.Equal(ManyBlocksLineCount, covered);
        Assert.Equal(2, observer.Started.Count);
        Assert.All(
            observer.Started,
            started => Assert.Equal(started.Run.OperationId, Assert.Single(started.Holders).OperationId)
        );
    }

    [Fact]
    public async Task A_stream_of_a_missing_path_throws()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var head = await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        var layout = await LayoutAsync(repository);

        await Assert.ThrowsAsync<GitCommandException>(() =>
            ListAsync(GitBlame.StreamAsync(_environment.Runner, layout, "missing.txt", head))
        );
    }

    [Fact]
    public async Task A_stream_commit_that_looks_like_an_option_is_refused()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "a\n", "first");
        var layout = await LayoutAsync(repository);

        Assert.Throws<ArgumentException>(() => GitBlame.StreamAsync(_environment.Runner, layout, "f.txt", "-L1,1"));
    }

    private const string IncrementalFirst = "973fd9d9da64061217c2c38ce98a93150a82bb9e";
    private const string IncrementalSecond = "7fa6d74a866c12db8f228fde730807a395ece470";

    private const string Incremental =
        IncrementalSecond
        + " 2 2 1\nauthor Đạt\nauthor-mail <dat@example.com>\nauthor-time 1791214806\nauthor-tz -0130\n"
        + "committer Darkraise Test\ncommitter-mail <test@darkraise.invalid>\ncommitter-time 1791214806\ncommitter-tz +0700\n"
        + "summary Thêm ghi chú\nprevious "
        + IncrementalFirst
        + " f.txt\nfilename f.txt\n"
        + IncrementalFirst
        + " 1 1 1\nauthor New Name\nauthor-mail <new@example.com>\nauthor-time 1791122016\nauthor-tz +0700\n"
        + "committer Darkraise Test\ncommitter-mail <test@darkraise.invalid>\ncommitter-time 1791214806\ncommitter-tz +0700\n"
        + "summary first\nboundary\nfilename f.txt\n"
        + IncrementalSecond
        + " 7 9 12\nprevious "
        + IncrementalFirst
        + " f.txt\nfilename f.txt\n"
        + IncrementalFirst
        + " 3 3 6\nfilename f.txt\n";

    private static List<BlameBlock> ReadIncremental(string output, int chunkBytes)
    {
        var parser = new BlameIncrementalParser();
        var blocks = new List<BlameBlock>();
        foreach (var chunk in Encoding.UTF8.GetBytes(output).Chunk(chunkBytes))
            parser.Read(chunk, blocks);
        return blocks;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(81_920)]
    public void The_parser_takes_any_chunking(int chunkBytes)
    {
        var first = new BlameCommit(
            IncrementalFirst,
            new GitSignature("New Name", "new@example.com", new DateTimeOffset(2026, 10, 4, 20, 53, 36, TimeSpan.FromHours(7))),
            "first"
        );
        var second = new BlameCommit(
            IncrementalSecond,
            new GitSignature(
                "Đạt",
                "dat@example.com",
                DateTimeOffset.FromUnixTimeSeconds(1791214806).ToOffset(new TimeSpan(-1, -30, 0))
            ),
            "Thêm ghi chú"
        );

        var blocks = ReadIncremental(Incremental, chunkBytes);

        Assert.Equal(
            new[]
            {
                new BlameBlock(second, 2, 1),
                new BlameBlock(first, 1, 1),
                new BlameBlock(second, 9, 12),
                new BlameBlock(first, 3, 6),
            },
            blocks
        );
        Assert.Equal(second.Author.When.Offset, blocks[0].Commit.Author.When.Offset);
    }

    [Theory]
    [InlineData("973fd9d 1 1 1")]
    [InlineData(IncrementalFirst + " 1 one 1")]
    [InlineData(IncrementalFirst + " 1 1 one")]
    [InlineData(IncrementalFirst + " 1 1")]
    [InlineData("author New Name")]
    public void An_unexpected_incremental_header_throws(string header)
    {
        Assert.Throws<FormatException>(() => ReadIncremental(header + "\n", 81_920));
    }

    // Records each run's git command and calls back before git starts.
    private sealed class StartObserver(Action<string> started) : IGitRunObserver
    {
        public ConcurrentQueue<string> Commands { get; } = new();

        public void OnStarted(GitRunStarted run)
        {
            var command = string.Join(' ', run.Arguments.SkipWhile(a => a is not ("rev-parse" or "cat-file" or "blame")));
            Commands.Enqueue(command);
            started(command);
        }

        public void OnCompleted(GitRunCompleted run) { }
    }

    [Fact]
    public async Task ReadAsync_resolves_its_revision_once()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "f.txt", "a\nb\n", "first");
        var second = await _environment.CommitFileAsync(repository, "f.txt", "a\nB\nc\n", "second");
        var layout = await LayoutAsync(repository);
        var observer = new StartObserver(command =>
        {
            if (command.StartsWith("blame", StringComparison.Ordinal))
                _environment.CommitFileAsync(repository, "f.txt", "x\na\ny\nc\nz\n", "third").GetAwaiter().GetResult();
        });
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = observer }
        );

        var lines = await GitBlame.ReadAsync(runner, layout, "f.txt", "HEAD");

        Assert.NotEqual(second, await _environment.GitAsync(repository, "rev-parse", "HEAD"));
        Assert.Equal(new[] { "a", "B", "c" }, lines.Select(line => line.Text));
        Assert.Equal(new[] { first, second, second }, lines.Select(line => line.Sha));
        Assert.Equal(new[] { 1, 2, 3 }, lines.Select(line => line.LineNumber));
        Assert.True(ReferenceEquals(lines[1].Author, lines[2].Author));
        Assert.Equal(
            new[]
            {
                "rev-parse --verify HEAD^{commit}",
                $"cat-file blob --end-of-options {second}:f.txt",
                $"blame --incremental --no-textconv {second} -- f.txt",
            },
            observer.Commands
        );
    }

    [Fact]
    public async Task ReadAsync_text_is_the_raw_blob()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "info", "attributes"), "*.docx diff=oneline\n");
        await _environment.GitAsync(repository, "config", "diff.oneline.textconv", "sed -n 1p");
        await _environment.CommitFileAsync(repository, "f.docx", "raw one\nraw two\nraw three\n", "first");
        var layout = await LayoutAsync(repository);

        var lines = await GitBlame.ReadAsync(_environment.Runner, layout, "f.docx");

        Assert.Equal(new[] { "raw one", "raw two", "raw three" }, lines.Select(line => line.Text));
    }

    public void Dispose() => _environment.Dispose();
}
